// VR Table Manager's UEVR plugin: shows Pinball FX / M's cabinet-mode DMD and backglass windows in
// the headset, by copying their picture into the texture UEVR shows the game's menus on. In the menus
// it also lets a VR controller work the mouse, by pointing at that screen.
//
// It uses UEVR's C interface directly and registers only "present", "device reset" and "XInput". The C++
// wrapper (Plugin.hpp) registers every callback, including the camera ones that make UEVR scan the
// game's internals, which Pinball FX can crash on.

#include "panels.h"

#include <cmath>
#include <dxgi.h>
#include <xinput.h>

#include <atomic>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iterator>
#include <mutex>
#include <sstream>

#include "third_party/uevr/API.h"

namespace {

using panels::Image;

const UEVR_PluginInitializeParam* g_param = nullptr;
HMODULE g_module = nullptr;
panels::Settings g_settings;
// Never destroyed at exit: releasing Direct3D objects while the process is being torn down can crash.
panels::Painter* g_painter = nullptr;
bool g_failed = false;
bool g_cursorOnly = false;

// Set by the present callback for the capture thread.
std::atomic<HWND> g_mainWindow{nullptr};
std::atomic<int> g_textureWidth{0};
std::atomic<int> g_textureHeight{0};
// What the table script last said, and when a controller last pointed at the screen.
std::atomic<panels::Scene> g_scene{panels::Scene::Unknown};
std::atomic<ULONGLONG> g_aimedAt{0};
// Set while the cabinet script shows the DMD in the table's backbox: the floating one isn't needed then.
std::atomic<bool> g_dmdInBackbox{false};

// The cabinet script says when the DMD is in the backbox (or the table draws its own); that lasts until the table changes.
void FollowDmd(const std::string& lines) {
    size_t from = 0;
    while (from < lines.size()) {
        auto end = lines.find('\n', from);
        end = end == std::string::npos ? lines.size() : end;
        const auto line = lines.substr(from, end - from);
        if (line.find("VRTM dmd: placed") != std::string::npos ||
            line.find("own DMD is used") != std::string::npos || line.find("VRTM cabinet: placed") != std::string::npos) {
            g_dmdInBackbox = true;
        } else if (line.find("VRTM table: none") != std::string::npos) {
            g_dmdInBackbox = false;
        }
        from = end + 1;
    }
}

// What to draw, already at the size it is drawn.
struct Panel {
    Image image;
    panels::Box box{};
};
std::mutex g_lock;
Panel g_panels[panels::PanelCount];

std::string Narrow(const std::wstring& text) {
    const int length = WideCharToMultiByte(CP_UTF8, 0, text.c_str(), -1, nullptr, 0, nullptr, nullptr);
    std::string out(length > 0 ? length - 1 : 0, '\0');
    if (length > 1) {
        WideCharToMultiByte(CP_UTF8, 0, text.c_str(), -1, out.data(), length, nullptr, nullptr);
    }
    return out;
}

void Log(const std::string& text) {
    g_param->functions->log_info("VRTM panels: %s", text.c_str());
}

Image Block(int width, int height, uint32_t colour) {
    Image image;
    image.width = width;
    image.height = height;
    image.pixels.assign(static_cast<size_t>(width) * height, colour);
    return image;
}

// Reads what has been added to UEVR's log, <profile>\log.txt, since the last look. UEVR writes each line as it goes,
// and it is the one thing the table script can tell this plugin through.
void FollowLog(panels::Scene& scene) {
    static std::wstring path;
    static LONGLONG done = 0;
    if (path.empty()) {
        wchar_t self[MAX_PATH]{};
        GetModuleFileNameW(g_module, self, MAX_PATH);
        path = self;
        for (int i = 0; i < 2; i++) {
            path.erase(path.find_last_of(L'\\'));
        }
        path += L"\\log.txt";
    }
    const auto file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                                  nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        return;
    }
    LARGE_INTEGER size{};
    if (GetFileSizeEx(file, &size)) {
        if (size.QuadPart < done) {
            done = 0; // started again
            g_dmdInBackbox = false;
        }
        LARGE_INTEGER from{};
        from.QuadPart = done;
        std::string text(static_cast<size_t>(size.QuadPart - done), '\0');
        DWORD read = 0;
        if (!text.empty() && SetFilePointerEx(file, from, nullptr, FILE_BEGIN) &&
            ReadFile(file, text.data(), static_cast<DWORD>(text.size()), &read, nullptr)) {
            // Whole lines only; the rest is read next time.
            const auto end = read ? text.rfind('\n', read - 1) : std::string::npos;
            if (end != std::string::npos) {
                scene = panels::SceneFromLog(text.substr(0, end + 1), scene);
                FollowDmd(text.substr(0, end + 1));
                done += static_cast<LONGLONG>(end) + 1;
            }
        }
    }
    CloseHandle(file);
}

// Finds the windows, photographs and resizes them, about 30 times a second, away from the game's
// threads.
DWORD WINAPI CaptureLoop(LPVOID) {
    std::string seen;
    auto scene = panels::Scene::Unknown;
    for (;;) {
        FollowLog(scene);
        g_scene = scene;
        const auto main = g_mainWindow.load();
        const int width = g_textureWidth, height = g_textureHeight;
        if (!main || width <= 0) {
            Sleep(100);
            continue;
        }
        HWND chosen[panels::PanelCount]{};
        if (!g_settings.testPattern && !g_cursorOnly) {
            const auto windows = panels::WindowsOfThisProcess();
            panels::ChooseWindows(windows, main, g_settings, chosen);
            // They open over the game's window on the desktop, where they would take the mouse's clicks. They are
            // photographed just as well from behind it.
            for (const auto window : chosen) {
                if (window) {
                    SetWindowPos(window, HWND_BOTTOM, 0, 0, 0, 0,
                                 SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
                }
            }

            // Logged when it changes, so a test run shows what the game opened.
            std::ostringstream now;
            for (const auto& w : windows) {
                now << "["
                    << (w.handle == main        ? "main"
                        : w.handle == chosen[0] ? "backglass"
                        : w.handle == chosen[1] ? "dmd"
                                                : "other")
                    << " \"" << Narrow(w.title) << "\" " << Narrow(w.className) << " " << w.width << "x" << w.height
                    << "] ";
            }
            if (now.str() != seen) {
                seen = now.str();
                Log("windows: " + seen);
            }
        }

        for (int i = 0; i < panels::PanelCount; i++) {
            Panel panel;
            Image picture;
            if (g_settings.testPattern) {
                picture = Block(g_settings.windowWidth[i], g_settings.windowHeight[i],
                                i == 0 ? 0xFF2060C0 : 0xFF20C060);
            } else if (chosen[i] && scene != panels::Scene::Menu && !(i == 1 && g_dmdInBackbox)) { // no use in the menus
                panels::Capture(chosen[i], picture);
            }
            if (!picture.empty()) {
                panels::Rect place = g_settings.place[i];
                if (i == 1 && !chosen[0] && !g_settings.testPattern) {
                    place = g_settings.dmdAlone;
                }
                panel.box = panels::Fit(place, width, height, picture.width, picture.height);
                panel.image = panels::Scale(picture, panel.box.w, panel.box.h);
            }
            std::lock_guard<std::mutex> hold(g_lock);
            g_panels[i] = std::move(panel);
        }
        Sleep(chosen[0] || chosen[1] ? 33 : 500);
    }
}

// The game's mouse pointer is Windows' own, which never reaches the headset: draw one where it is while it is being
// moved, and for a few seconds after.
std::vector<panels::CursorRow> Cursor(int textureWidth, int textureHeight) {
    static POINT last{};
    static ULONGLONG movedAt = 0;
    static bool seen = false;
    POINT at{};
    RECT client{};
    const auto window = g_mainWindow.load();
    if (!window || !GetCursorPos(&at)) {
        return {};
    }
    const auto now = GetTickCount64();
    if (seen && (at.x != last.x || at.y != last.y)) {
        movedAt = now;
    }
    seen = true;
    last = at;
    if (g_aimedAt && now - g_aimedAt < 200) {
        movedAt = now; // shown for as long as a controller points at the screen
    }
    if (!movedAt || now - movedAt > 3000 || !ScreenToClient(window, &at) || !GetClientRect(window, &client) ||
        client.right <= 0 || client.bottom <= 0 || at.x >= client.right || at.y >= client.bottom || at.x < 0 ||
        at.y < 0) {
        return {};
    }
    return panels::CursorArrow(MulDiv(at.x, textureWidth, client.right), MulDiv(at.y, textureHeight, client.bottom),
                               textureWidth, textureHeight);
}

// What the last "present" from UEVR said to draw with. The target is held so that it can't go away between then and
// the next frame, when it is drawn into.
Microsoft::WRL::ComPtr<ID3D12Resource> g_target;
ID3D12Device* g_device = nullptr;
ID3D12CommandQueue* g_queue = nullptr;

using Items = std::vector<panels::Painter::Item>;

// The UI texture UEVR has now, or null.
ID3D12Resource* CurrentTarget() {
    const auto texture = g_param->sdk->stereo_hook->get_ui_render_target();
    return texture ? static_cast<ID3D12Resource*>(g_param->sdk->frhitexture2d->get_native_resource(texture)) : nullptr;
}

// Copies the pictures into the UI texture, on top of whatever it holds by now.
void Draw(const Items& items) {
    if (g_failed || !g_target || items.empty()) {
        return;
    }
    const auto desc = g_target->GetDesc();
    std::string error;
    if (!g_painter) {
        auto painter = new panels::Painter();
        if (!painter->Init(g_device, g_queue, error)) {
            delete painter;
            Log("off: " + error);
            g_failed = true;
            return;
        }
        g_painter = painter;
        Log("drawing into the UI texture, " + std::to_string(desc.Width) + "x" + std::to_string(desc.Height) +
            ", format " + std::to_string(desc.Format));
    }

    // UEVR expects the UI texture in this state when its Present hook copies and clears it, and leaves it there
    // (D3D12Component::on_frame, ENGINE_SRC_COLOR). Both call sites draw just before or just after that hook.
    constexpr auto state = static_cast<D3D12_RESOURCE_STATES>(D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE |
                                                              D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
    if (!g_painter->Draw(g_target.Get(), state, items, error)) {
        Log("off: " + error);
        g_failed = true;
    }
}

// Drawn before the game draws its menus into the texture, so a menu opened on a table stays on top of them.
void DrawPanels() {
    std::lock_guard<std::mutex> hold(g_lock);
    Items items;
    for (const auto& panel : g_panels) {
        if (!panel.image.empty()) {
            items.push_back({&panel.image, panel.box});
        }
    }
    Draw(items);
}

// The cursor has to be over the menus.
void DrawCursor() {
    if (!g_target) {
        return;
    }
    const auto desc = g_target->GetDesc();
    const auto cursor = Cursor(static_cast<int>(desc.Width), static_cast<int>(desc.Height));
    Items items;
    for (const auto& row : cursor) {
        items.push_back({&row.image, row.box});
    }
    Draw(items);
}

// UEVR hands the UI texture to the headset and clears it before plugins hear of the frame, so anything drawn then
// ends up underneath the game's menus, which are drawn after. So the cursor is drawn in front of UEVR's own hook on the
// swap chain's Present: by then the menus are in the texture, and UEVR hasn't taken it yet.
using PresentFn = HRESULT(WINAPI*)(IDXGISwapChain*, UINT, UINT);
PresentFn g_next = nullptr;  // whatever had the slot when this last took it
PresentFn g_first = nullptr; // and the first time
IDXGISwapChain* g_swapchain = nullptr;
bool g_painted = false; // since UEVR last called

HRESULT WINAPI BeforePresent(IDXGISwapChain* swapchain, UINT interval, UINT flags) {
    static thread_local bool inside = false;
    if (inside) {
        return g_first(swapchain, interval, flags);
    }
    inside = true;
    if (swapchain == g_swapchain && !(flags & DXGI_PRESENT_TEST)) {
        // The game can replace the UI texture during a frame. Only draw into the one UEVR is about to copy.
        if (CurrentTarget() == g_target.Get()) {
            DrawCursor();
        }
        g_painted = true;
    }
    const auto result = g_next(swapchain, interval, flags);
    inside = false;
    return result;
}

// Takes the slot, and takes it again if UEVR re-hooks over it.
void HookPresent(IDXGISwapChain* swapchain) {
    constexpr int PresentSlot = 8;
    auto slot = &(*reinterpret_cast<void***>(swapchain))[PresentSlot];
    g_swapchain = swapchain;
    DWORD old = 0;
    if (*slot == reinterpret_cast<void*>(&BeforePresent) ||
        !VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &old)) {
        return;
    }
    g_next = reinterpret_cast<PresentFn>(*slot);
    if (!g_first) {
        g_first = g_next;
    }
    InterlockedExchangePointer(slot, reinterpret_cast<void*>(&BeforePresent));
    VirtualProtect(slot, sizeof(*slot), old, &old);
}

void OnDeviceReset() {
    g_target.Reset();
    delete g_painter;
    g_painter = nullptr;
    g_failed = false;
    g_mainWindow = nullptr;
}

void OnPresent() {
    const auto renderer = g_param->renderer;
    if (g_failed || renderer->renderer_type != UEVR_RENDERER_D3D12 || !renderer->swapchain) {
        return;
    }
    const auto swapchain = static_cast<IDXGISwapChain*>(renderer->swapchain);
    if (!g_mainWindow.load()) {
        DXGI_SWAP_CHAIN_DESC chain{};
        if (SUCCEEDED(swapchain->GetDesc(&chain))) {
            g_mainWindow = chain.OutputWindow;
        }
    }
    HookPresent(swapchain);

    const auto target = CurrentTarget();
    g_target = target;
    if (!target) {
        return;
    }
    g_device = static_cast<ID3D12Device*>(renderer->device);
    g_queue = static_cast<ID3D12CommandQueue*>(renderer->command_queue);
    const auto desc = target->GetDesc();
    g_textureWidth = static_cast<int>(desc.Width);
    g_textureHeight = static_cast<int>(desc.Height);

    DrawPanels();

    // A game that presents some other way never reaches the hook: draw the cursor here, under the menus, rather than
    // not at all.
    static int unpainted = 0;
    unpainted = g_painted ? 0 : unpainted + 1;
    g_painted = false;
    if (unpainted > 60) {
        DrawCursor();
    }
}

// One of UEVR's own settings, as config.txt would have it.
std::string Setting(const char* key, const char* fallback) {
    char value[64]{};
    g_param->vr->get_mod_value(key, value, sizeof(value));
    return value[0] ? value : fallback;
}

float Number(const char* key, const char* fallback) {
    return static_cast<float>(std::atof(Setting(key, fallback).c_str()));
}

bool Down(const char* action, UEVR_InputSourceHandle source) {
    const auto vr = g_param->vr;
    const auto handle = vr->get_action_handle((std::string("/actions/default/in/") + action).c_str());
    return vr->is_action_active(handle, source);
}

// Only in the menus (on a table the triggers are flippers), with the controllers on and in use, the game in front, and
// UEVR's screen the flat one this can work out. Not while Menu or the left stick is held: those move the camera.
bool CanAim(HWND window) {
    const auto vr = g_param->vr;
    return window && g_scene.load() == panels::Scene::Menu && vr->is_using_controllers() &&
           !g_param->functions->is_drawing_ui() && GetForegroundWindow() == window &&
           Setting("UI_OverlayType", "0") == "0" && Setting("VR_DecoupledPitchUIAdjust", "false") == "false" &&
           !Down("SystemButton", vr->get_left_joystick_source()) &&
           !Down("SystemButton", vr->get_right_joystick_source()) &&
           !Down("JoystickClick", vr->get_left_joystick_source());
}

panels::Screen MenuScreen() {
    const auto vr = g_param->vr;
    panels::Screen screen{};
    screen.distance = Number("UI_Distance", "2");
    screen.size = Number("UI_Size", "2");
    screen.xOffset = Number("UI_X_Offset", "0");
    screen.yOffset = Number("UI_Y_Offset", "0");
    const auto height = vr->get_ui_height();
    screen.aspect = height ? static_cast<float>(vr->get_ui_width()) / height : 0;
    UEVR_Vector3f origin{};
    UEVR_Quaternionf turn{};
    turn.w = 1;
    if (Setting("UI_FollowView", "false") == "true") {
        vr->get_pose(vr->get_hmd_index(), &origin, &turn);
        screen.facing = {turn.x, turn.y, turn.z, turn.w};
    } else {
        vr->get_standing_origin(&origin);
        vr->get_rotation_offset(&turn);
        screen.facing = {-turn.x, -turn.y, -turn.z, turn.w}; // the offset's inverse
    }
    screen.origin = {origin.x, origin.y, origin.z};
    return screen;
}

// The right stick scrolls what the pointer is over: a mouse wheel turn per tilt, a little each time it is read.
void MouseWheel(float tilt) {
    static float carried = 0;
    carried += tilt * (WHEEL_DELTA / 8.0f);
    if (std::fabs(carried) < 30.0f) {
        return;
    }
    INPUT input{};
    input.type = INPUT_MOUSE;
    input.mi.dwFlags = MOUSEEVENTF_WHEEL;
    input.mi.mouseData = static_cast<DWORD>(static_cast<int>(carried));
    SendInput(1, &input, sizeof(input));
    carried = 0;
}

void MouseButton(bool press) {
    INPUT input{};
    input.type = INPUT_MOUSE;
    const bool swapped = GetSystemMetrics(SM_SWAPBUTTON) != 0;
    input.mi.dwFlags = press ? (swapped ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN)
                             : (swapped ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP);
    SendInput(1, &input, sizeof(input));
}

// Called as the game reads its gamepad, after UEVR has put the controllers into it and before the Lua scripts see it.
void OnXInput(unsigned int*, unsigned int user, void* data) {
    const auto vr = g_param->vr;
    if (!data || user != vr->get_lowest_xinput_index()) {
        return;
    }
    static panels::Pointer pointer;
    static int hand = 1; // the right, until the other trigger is pulled
    static bool before[2]{};
    const auto window = g_mainWindow.load();
    RECT client{};
    if (!CanAim(window) || !GetClientRect(window, &client) || client.right <= 0 || client.bottom <= 0) {
        if (pointer.Stop().release) {
            MouseButton(false);
        }
        return;
    }

    const UEVR_InputSourceHandle source[2] = {vr->get_left_joystick_source(), vr->get_right_joystick_source()};
    bool trigger[2]{};
    for (int i = 0; i < 2; i++) {
        trigger[i] = Down("Trigger", source[i]);
        if (trigger[i] && !before[i] && !before[1 - i]) {
            hand = i;
        }
        before[i] = trigger[i];
    }

    UEVR_Vector3f at{};
    UEVR_Quaternionf turn{};
    vr->get_aim_pose(hand ? vr->get_right_controller_index() : vr->get_left_controller_index(), &at, &turn);
    float u = 0, v = 0;
    bool hit = panels::AimAt(MenuScreen(), {at.x, at.y, at.z}, {turn.x, turn.y, turn.z, turn.w}, u, v);
    POINT point{static_cast<LONG>(u * (client.right - 1)), static_cast<LONG>(v * (client.bottom - 1))};
    if (hit) {
        // Never click on anything but the game: another window may lie over it.
        POINT screen = point;
        ClientToScreen(window, &screen);
        const auto under = WindowFromPoint(screen);
        hit = under == window || IsChild(window, under);
    }

    const auto step = pointer.Step(hit, point.x, point.y, trigger[hand], client.right);
    if (hit) {
        g_aimedAt = GetTickCount64();
    }
    if (step.move) {
        POINT to{step.x, step.y};
        ClientToScreen(window, &to);
        SetCursorPos(to.x, to.y);
    }
    if (step.press || step.release) {
        MouseButton(step.press);
    }
    {
        // The sticks scroll here and don't move through the game's menus: a light touch does nothing at all (it would switch
        // tabs), and the right stick's up and down is the scroll only.
        auto& pad = static_cast<XINPUT_STATE*>(data)->Gamepad;
        const float tilt = pad.sThumbRY / 32767.0f;
        if (hit && std::fabs(tilt) > 0.4f) {
            MouseWheel(tilt > 0 ? (tilt - 0.4f) / 0.6f : (tilt + 0.4f) / 0.6f);
        }
        pad.sThumbRY = 0;
        for (SHORT* axis : {&pad.sThumbRX, &pad.sThumbLX, &pad.sThumbLY}) {
            if (std::abs(static_cast<int>(*axis)) < 22000) {
                *axis = 0;
            }
        }
    }
    if (step.takeTrigger) {
        auto& pad = static_cast<XINPUT_STATE*>(data)->Gamepad;
        (hand ? pad.bRightTrigger : pad.bLeftTrigger) = 0;
    }
}

// pfx_panels.ini sits beside the DLL; the app writes it.
void LoadSettings() {
    wchar_t path[MAX_PATH]{};
    GetModuleFileNameW(g_module, path, MAX_PATH);
    std::wstring ini = path;
    ini.replace(ini.find_last_of(L'.'), std::wstring::npos, L".ini");
    std::ifstream file(ini.c_str());
    g_settings = panels::ParseSettings(std::string(std::istreambuf_iterator<char>(file), {}));
}

} // namespace

extern "C" __declspec(dllexport) void uevr_plugin_required_version(UEVR_PluginVersion* version) {
    version->major = UEVR_PLUGIN_VERSION_MAJOR;
    version->minor = UEVR_PLUGIN_VERSION_MINOR;
    version->patch = UEVR_PLUGIN_VERSION_PATCH;
}

extern "C" __declspec(dllexport) bool uevr_plugin_initialize(const UEVR_PluginInitializeParam* param) {
    g_param = param;
    LoadSettings();
    wchar_t self[MAX_PATH]{};
    GetModuleFileNameW(g_module, self, MAX_PATH);
    std::wstring off = self;
    off.replace(off.find_last_of(L'.'), std::wstring::npos, L".off");
    g_cursorOnly = GetFileAttributesW(off.c_str()) != INVALID_FILE_ATTRIBUTES;
    param->callbacks->on_present(OnPresent);
    param->callbacks->on_device_reset(OnDeviceReset);
    if (param->callbacks->on_xinput_get_state && param->vr) {
        param->callbacks->on_xinput_get_state(OnXInput);
    }

    // The capture thread runs for the life of the game, so the DLL mustn't be unloaded from under it.
    HMODULE pinned = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                       reinterpret_cast<LPCWSTR>(&CaptureLoop), &pinned);
    static std::atomic<bool> started{false};
    if (!started.exchange(true)) {
        if (HANDLE thread = CreateThread(nullptr, 0, CaptureLoop, nullptr, 0, nullptr)) {
            CloseHandle(thread);
        }
    }
    Log(g_settings.testPattern ? "loaded, drawing test blocks" : "loaded");
    return true;
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_module = module;
    }
    return TRUE;
}
