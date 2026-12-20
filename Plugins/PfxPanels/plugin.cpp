// VR Table Manager's UEVR plugin: shows Pinball FX / M's cabinet-mode DMD and backglass windows in
// the headset, by copying their picture into the texture UEVR shows the game's menus on.
//
// It uses UEVR's C interface directly and registers only "present" and "device reset". The C++
// wrapper (Plugin.hpp) registers every callback, including the camera ones that make UEVR scan the
// game's internals, which Pinball FX can crash on.

#include "panels.h"

#include <dxgi.h>

#include <atomic>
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
            } else if (chosen[i] && scene != panels::Scene::Menu) { // the menus have no use for them
                panels::Capture(chosen[i], picture);
            }
            if (!picture.empty()) {
                panels::Rect place = g_settings.place[i];
                if (i == 1 && !chosen[0] && !g_settings.testPattern) {
                    place.y = g_settings.place[0].y; // no backglass: the DMD takes the top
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

    // UEVR leaves its UI texture readable by shaders between frames.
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
        DrawCursor();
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

    const auto texture = g_param->sdk->stereo_hook->get_ui_render_target();
    const auto target =
        texture ? static_cast<ID3D12Resource*>(g_param->sdk->frhitexture2d->get_native_resource(texture)) : nullptr;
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
