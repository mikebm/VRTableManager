// Tests the plugin without a game: layout and settings, a real window capture, drawing into a
// texture on Direct3D's software renderer, and the built DLL driven by a stand-in for UEVR.
#include "panels.h"

#include <dxgi1_4.h>

#include <cstdarg>
#include <cstdio>

#include "third_party/uevr/API.h"

using Microsoft::WRL::ComPtr;
using namespace panels;

static int failures = 0;

static void Check(bool ok, const char* what) {
    printf("%s  %s\n", ok ? "PASS" : "FAIL", what);
    failures += ok ? 0 : 1;
}

static Image Solid(int w, int h, uint32_t colour) {
    Image image;
    image.width = w;
    image.height = h;
    image.pixels.assign(static_cast<size_t>(w) * h, colour);
    return image;
}

static void Pump(int milliseconds) {
    MSG msg;
    for (const auto end = GetTickCount64() + milliseconds; GetTickCount64() < end; Sleep(5)) {
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            DispatchMessageW(&msg);
        }
    }
}

static HWND Window(const wchar_t* title, COLORREF colour, int width, int height) {
    static int made = 0;
    const std::wstring name = L"vrtm-test-" + std::to_wstring(made++);
    WNDCLASSW wc{};
    wc.lpfnWndProc = DefWindowProcW;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = name.c_str();
    wc.hbrBackground = CreateSolidBrush(colour);
    RegisterClassW(&wc);
    HWND window = CreateWindowExW(WS_EX_TOOLWINDOW, name.c_str(), title, WS_POPUP | WS_VISIBLE, 0, 0, width, height,
                                  nullptr, nullptr, wc.hInstance, nullptr);
    Pump(200);
    return window;
}

// A software Direct3D 12 device with a UI-like texture to draw into and read back.
struct Gpu {
    static constexpr int Width = 320, Height = 180;
    static constexpr auto State = static_cast<D3D12_RESOURCE_STATES>(D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE |
                                                                     D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
    ComPtr<IDXGIFactory4> factory;
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> queue;

    bool Open() {
        ComPtr<IDXGIAdapter> warp;
        D3D12_COMMAND_QUEUE_DESC desc{};
        return SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))) &&
               SUCCEEDED(factory->EnumWarpAdapter(IID_PPV_ARGS(&warp))) &&
               SUCCEEDED(D3D12CreateDevice(warp.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device))) &&
               SUCCEEDED(device->CreateCommandQueue(&desc, IID_PPV_ARGS(&queue)));
    }

    ComPtr<ID3D12Resource> Texture(DXGI_FORMAT format) {
        D3D12_HEAP_PROPERTIES heap{};
        heap.Type = D3D12_HEAP_TYPE_DEFAULT;
        D3D12_RESOURCE_DESC desc{};
        desc.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
        desc.Width = Width;
        desc.Height = Height;
        desc.DepthOrArraySize = 1;
        desc.MipLevels = 1;
        desc.Format = format;
        desc.SampleDesc.Count = 1;
        ComPtr<ID3D12Resource> texture;
        device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, State, nullptr, IID_PPV_ARGS(&texture));
        return texture;
    }

    std::vector<uint32_t> Read(ID3D12Resource* texture) {
        const auto desc = texture->GetDesc();
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{};
        UINT64 total = 0;
        device->GetCopyableFootprints(&desc, 0, 1, 0, &footprint, nullptr, nullptr, &total);
        D3D12_HEAP_PROPERTIES heap{};
        heap.Type = D3D12_HEAP_TYPE_READBACK;
        D3D12_RESOURCE_DESC buffer{};
        buffer.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
        buffer.Width = total;
        buffer.Height = buffer.DepthOrArraySize = buffer.MipLevels = 1;
        buffer.SampleDesc.Count = 1;
        buffer.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        ComPtr<ID3D12Resource> read;
        ComPtr<ID3D12CommandAllocator> allocator;
        ComPtr<ID3D12GraphicsCommandList> list;
        ComPtr<ID3D12Fence> fence;
        device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &buffer, D3D12_RESOURCE_STATE_COPY_DEST, nullptr,
                                        IID_PPV_ARGS(&read));
        device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&allocator));
        device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator.Get(), nullptr, IID_PPV_ARGS(&list));
        device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&fence));
        D3D12_RESOURCE_BARRIER barrier{};
        barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barrier.Transition = {texture, D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, State,
                              D3D12_RESOURCE_STATE_COPY_SOURCE};
        list->ResourceBarrier(1, &barrier);
        D3D12_TEXTURE_COPY_LOCATION to{}, from{};
        to.pResource = read.Get();
        to.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
        to.PlacedFootprint = footprint;
        from.pResource = texture;
        from.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
        list->CopyTextureRegion(&to, 0, 0, 0, &from, nullptr);
        std::swap(barrier.Transition.StateBefore, barrier.Transition.StateAfter);
        list->ResourceBarrier(1, &barrier);
        list->Close();
        ID3D12CommandList* lists[] = {list.Get()};
        queue->ExecuteCommandLists(1, lists);
        queue->Signal(fence.Get(), 1);
        while (fence->GetCompletedValue() < 1) {
            Sleep(1);
        }
        std::vector<uint32_t> pixels;
        uint8_t* memory = nullptr;
        read->Map(0, nullptr, reinterpret_cast<void**>(&memory));
        for (int y = 0; y < Height; y++) {
            const auto row = reinterpret_cast<const uint32_t*>(memory + y * footprint.Footprint.RowPitch);
            pixels.insert(pixels.end(), row, row + Width);
        }
        read->Unmap(0, nullptr);
        return pixels;
    }
};

static void Layout() {
    const auto s = ParseSettings("backglass=0.1,0.2,0.3,0.4\ndmd=2,0,1,1\ndmd_window=800x200\ntest=1\njunk\n");
    Check(s.place[0].x == 0.1f && s.place[0].h == 0.4f, "a panel's place is read");
    Check(s.place[1].x == Settings{}.place[1].x, "a place off the texture keeps the default");
    Check(s.windowWidth[1] == 800 && s.windowHeight[1] == 200 && s.testPattern, "window size and test flag are read");

    const auto box = Fit({0, 0, 1, 0.5f}, 1000, 800, 200, 100);
    Check(box.w == 800 && box.h == 400 && box.x == 100 && box.y == 0, "a picture keeps its shape and is centred");

    const auto scaled = Scale(Solid(7, 5, 0x00336699), 20, 11);
    bool same = scaled.width == 20 && scaled.height == 11;
    for (auto p : scaled.pixels) {
        same = same && p == 0xFF336699;
    }
    Check(same, "scaling keeps colours and makes them opaque");
}

static void Choosing() {
    const auto h = [](int n) { return reinterpret_cast<HWND>(static_cast<intptr_t>(n)); };
    Settings s;
    HWND chosen[PanelCount]{};
    ChooseWindows({{h(1), L"Pinball", L"UnrealWindow", 1280, 720},
                   {h(2), L"DMD", L"UnrealWindow", 300, 80},
                   {h(3), L"", L"UnrealWindow", 960, 540}},
                  h(1), s, chosen);
    Check(chosen[0] == h(3) && chosen[1] == h(2), "windows are chosen by name, then by the size they were given");
    ChooseWindows({{h(1), L"Backglass", L"x", 960, 540}}, h(1), s, chosen);
    Check(!chosen[0] && !chosen[1], "the game's own window is never a panel");
}

static void CaptureWindow() {
    HWND window = Window(L"backglass test", RGB(200, 40, 10), 200, 100);
    Image image;
    const bool got = Capture(window, image);
    const uint32_t middle = got && !image.empty() ? image.pixels[image.pixels.size() / 2 + 100] & 0xFFFFFF : 0;
    Check(got && image.width == 200 && image.height == 100 && middle == 0xC8280A, "a window's picture is captured");
    bool listed = false;
    for (const auto& w : WindowsOfThisProcess()) {
        listed = listed || (w.handle == window && w.title == L"backglass test" && w.width == 200);
    }
    Check(listed, "this process's windows are listed with title and size");
    DestroyWindow(window);
}

static void Draw(Gpu& gpu) {
    for (const auto format : {DXGI_FORMAT_B8G8R8A8_UNORM, DXGI_FORMAT_R8G8B8A8_UNORM, DXGI_FORMAT_R10G10B10A2_UNORM}) {
        const auto target = gpu.Texture(format);
        Painter painter;
        std::string error;
        // An odd width, so the rows need padding.
        const Image picture = Solid(33, 10, 0xFFFF0000); // red
        bool ok = painter.Init(gpu.device.Get(), gpu.queue.Get(), error);
        for (int i = 0; ok && i < 5; i++) { // more draws than it keeps frames
            ok = painter.Draw(target.Get(), Gpu::State, {{&picture, {7, 9, 33, 10}}}, error);
        }
        painter.WaitIdle();
        const auto pixels = gpu.Read(target.Get());
        const auto at = [&](int x, int y) { return pixels[y * Gpu::Width + x]; };
        const uint32_t red = format == DXGI_FORMAT_B8G8R8A8_UNORM   ? 0xFFFF0000u
                             : format == DXGI_FORMAT_R8G8B8A8_UNORM ? 0xFF0000FFu
                                                                    : 0xC00003FFu;
        ok = ok && at(7, 9) == red && at(39, 18) == red && at(6, 9) != red && at(40, 18) != red && at(7, 19) != red;
        printf("      format %d %s\n", static_cast<int>(format), error.c_str());
        Check(ok, "a picture lands where asked, in the texture's own colour order, and nowhere else");
    }
}

// A stand-in for the parts of UEVR the plugin touches.
namespace host {
UEVR_OnPresentCb present;
UEVR_OnDeviceResetCb reset;
ID3D12Resource* texture;
std::string log;

void Log(const char* format, ...) {
    char line[2048];
    va_list args;
    va_start(args, format);
    vsnprintf(line, sizeof(line), format, args);
    va_end(args);
    log += line;
    log += '\n';
}
} // namespace host

static void Plugin(Gpu& gpu) {
    const auto dll = LoadLibraryW(L"bin\\pfx_panels.dll");
    const auto version = dll ? reinterpret_cast<UEVR_PluginRequiredVersionFn>(
                                   GetProcAddress(dll, "uevr_plugin_required_version"))
                             : nullptr;
    const auto initialize =
        dll ? reinterpret_cast<UEVR_PluginInitializeFn>(GetProcAddress(dll, "uevr_plugin_initialize")) : nullptr;
    Check(version && initialize, "the DLL has what UEVR looks for");
    if (!version || !initialize) {
        return;
    }

    HWND game = Window(L"Pinball FX", RGB(0, 0, 0), 320, 180);
    ComPtr<IDXGISwapChain1> swapchain;
    DXGI_SWAP_CHAIN_DESC1 desc{};
    desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
    desc.SampleDesc.Count = 1;
    desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    desc.BufferCount = 2;
    desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    gpu.factory->CreateSwapChainForHwnd(gpu.queue.Get(), game, &desc, nullptr, nullptr, &swapchain);
    HWND backglass = Window(L"Backglass", RGB(255, 0, 0), 960, 540);
    HWND dmd = Window(L"DMD", RGB(0, 255, 0), 640, 160);
    const auto ui = gpu.Texture(DXGI_FORMAT_B8G8R8A8_UNORM);
    host::texture = ui.Get();

    static UEVR_PluginFunctions functions{};
    functions.log_info = host::Log;
    static UEVR_PluginCallbacks callbacks{};
    callbacks.on_present = [](UEVR_OnPresentCb cb) { return (host::present = cb) != nullptr; };
    callbacks.on_device_reset = [](UEVR_OnDeviceResetCb cb) { return (host::reset = cb) != nullptr; };
    static UEVR_RendererData renderer{};
    renderer.renderer_type = UEVR_RENDERER_D3D12;
    renderer.device = gpu.device.Get();
    renderer.swapchain = swapchain.Get();
    renderer.command_queue = gpu.queue.Get();
    static UEVR_FFakeStereoRenderingHookFunctions stereo{};
    stereo.get_ui_render_target = [] { return reinterpret_cast<UEVR_FRHITexture2DHandle>(host::texture); };
    static UEVR_FRHITexture2DFunctions textures{};
    textures.get_native_resource = [](UEVR_FRHITexture2DHandle h) { return reinterpret_cast<void*>(h); };
    static UEVR_SDKData sdk{};
    sdk.stereo_hook = &stereo;
    sdk.frhitexture2d = &textures;
    static UEVR_PluginInitializeParam param{};
    param.functions = &functions;
    param.callbacks = &callbacks;
    param.renderer = &renderer;
    param.sdk = &sdk;
    Check(initialize(&param) && host::present && host::reset, "the plugin starts and asks for its two callbacks");

    const auto run = [&] {
        for (int i = 0; i < 100; i++) {
            swapchain->Present(0, 0);
            host::present();
            Pump(20);
        }
    };
    const auto shown = [&] {
        const auto pixels = gpu.Read(ui.Get());
        const auto at = [&](float x, float y) {
            return pixels[static_cast<int>(y * Gpu::Height) * Gpu::Width + static_cast<int>(x * Gpu::Width)];
        };
        return at(0.5f, 0.19f) == 0xFFFF0000 && at(0.5f, 0.43f) == 0xFF00FF00 && at(0.1f, 0.5f) != 0xFFFF0000;
    };
    run();
    Check(shown(), "the backglass and DMD windows appear in the UI texture, one above the other");
    HMODULE atPresent = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                       reinterpret_cast<LPCWSTR>((*reinterpret_cast<void***>(swapchain.Get()))[8]), &atPresent);
    Check(atPresent == dll, "the cursor's step is in front of the frame being presented");
    Check(host::log.find("[backglass \"Backglass\"") != std::string::npos &&
              host::log.find("[dmd \"DMD\"") != std::string::npos,
          "the windows the game opened are logged");
    // The table script's lines, where UEVR would write them: beside the plugins folder.
    const auto say = [](const char* line) {
        FILE* file = nullptr;
        if (_wfopen_s(&file, L"log.txt", L"ab") == 0) {
            fputs(line, file);
            fclose(file);
        }
    };
    DeleteFileW(L"log.txt");
    say("[info] [Plugin] VRTM table: none | has=false\r\n");
    run();
    const auto fresh = gpu.Texture(DXGI_FORMAT_B8G8R8A8_UNORM);
    host::texture = fresh.Get();
    run();
    Check(gpu.Read(fresh.Get())[static_cast<int>(0.19f * Gpu::Height) * Gpu::Width + Gpu::Width / 2] != 0xFFFF0000,
          "nothing is drawn while the log says the game is in its menus");
    say("[info] [Plugin] VRTM table: 59 X-MEN | has=true\r\n");
    host::texture = ui.Get();
    run();
    Check(shown(), "and it is again once a table is loaded");
    DeleteFileW(L"log.txt");
    host::reset();
    run();
    Check(shown(), "they are still drawn after the device is reset");
    DestroyWindow(backglass);
    run();
    const auto alone = gpu.Read(ui.Get());
    Check(alone[static_cast<int>(0.18f * Gpu::Height) * Gpu::Width + Gpu::Width / 2] == 0xFF00FF00,
          "a DMD without a backglass moves to its own higher place");
    DestroyWindow(dmd);
    run();
    Check(host::log.find("off:") == std::string::npos, "closing the windows leaves the plugin running");
    printf("%s", host::log.c_str());
    DestroyWindow(game);
}

static void Arrow() {
    const auto arrow = panels::CursorArrow(100, 100, 3840, 2160);
    const auto corner = panels::CursorArrow(3838, 2158, 3840, 2160);
    Check(arrow.size() == 48 && arrow[0].box.x == 100 && arrow[0].box.y == 100 && arrow[24].image.pixels[0] == 0xFF101010 &&
              arrow[24].image.pixels[8] == 0xFFFFFFFF,
          "the cursor is an arrow with a dark edge, its tip where the mouse is");
    Check(corner.size() == 2 && corner[1].box.x + corner[1].box.w <= 3840, "and it is cut off at the edges");
}

static void Scenes() {
    using panels::Scene;
    Check(panels::SceneFromLog("x VRTM table: script loaded\r\n", Scene::Unknown) == Scene::Unknown &&
              panels::SceneFromLog("VRTM table: 59 X-MEN | has=true\n", Scene::Menu) == Scene::Table &&
              panels::SceneFromLog("VRTM table: 59 X-MEN |\nVRTM table: none | has=false\nVRTM tables: 1 A\n",
                                   Scene::Unknown) == Scene::Menu,
          "the log says whether a table is loaded");
}

static void Aiming() {
    // The app's screen: 3.5 m away and high, 16:9, its middle at the standing origin.
    const Screen screen{{0, 1.6f, 0}, {0, 0, 0, 1}, 3.5f, 3.5f, 0, 0, 16.0f / 9};
    const Rotation ahead{0, 0, 0, 1};
    float u = 0, v = 0;
    Check(AimAt(screen, {0, 1.6f, 0}, ahead, u, v) && u == 0.5f && v == 0.5f, "straight ahead is the screen's middle");
    Check(AimAt(screen, {1, 2.3f, 0}, ahead, u, v) && std::abs(u - 0.6607f) < 0.001f && std::abs(v - 0.3f) < 0.001f,
          "right and up on the screen is a larger u and a smaller v");
    Check(!AimAt(screen, {4, 1.6f, 0}, ahead, u, v), "past the edge isn't on it");
    Check(!AimAt(screen, {0, 1.6f, 0}, {0, 1, 0, 0}, u, v), "nor is pointing the other way");
    Check(!AimAt(screen, {0, 1.6f, -5}, ahead, u, v), "nor from behind it");
    // Recentred a quarter turn to the left: the screen is along -x, and a controller turned the same way hits it.
    const float half = 0.70710678f;
    Screen turned = screen;
    turned.facing = {0, half, 0, half};
    Check(AimAt(turned, {0, 1.6f, 0}, {0, half, 0, half}, u, v) && std::abs(u - 0.5f) < 0.001f &&
              !AimAt(turned, {0, 1.6f, 0}, ahead, u, v),
          "the screen turns with the recentred view");

    Pointer pointer;
    auto step = pointer.Step(true, 1000, 500, false, 3840);
    Check(step.move && step.x == 1000 && !step.press && !step.takeTrigger, "pointing moves the mouse");
    step = pointer.Step(true, 1002, 501, false, 3840);
    Check(!step.move, "a controller's shake doesn't");
    step = pointer.Step(true, 1000, 500, true, 3840);
    Check(step.press && step.takeTrigger && step.x == 1000, "pulling the trigger clicks, and the game doesn't get it");
    step = pointer.Step(true, 1040, 510, true, 3840);
    Check(!step.move && !step.press && step.takeTrigger, "the mouse holds still through the click");
    step = pointer.Step(true, 1040, 510, false, 3840);
    Check(step.release && !step.takeTrigger, "letting go releases");
    pointer.Step(true, 1000, 500, true, 3840);
    step = pointer.Step(true, 1600, 500, true, 3840);
    Check(step.move && step.x == 1600, "a real movement with the trigger held drags");
    Check(pointer.Stop().release && !pointer.Stop().release, "leaving the menus lets go, once");
    step = pointer.Step(true, 1000, 500, true, 3840);
    Check(!step.press && !step.takeTrigger, "a trigger already held isn't a click");
    Pointer away;
    step = away.Step(false, 0, 0, true, 3840);
    Check(!step.press && !step.takeTrigger && !step.move, "off the screen the trigger stays the game's");
    step = away.Step(true, 100, 100, true, 3840);
    Check(!step.press && !step.takeTrigger, "and doesn't click on the way back on");
}

int main() {
    Scenes();
    Aiming();
    Arrow();
    Layout();
    Choosing();
    CaptureWindow();
    Gpu gpu;
    if (gpu.Open()) {
        Draw(gpu);
        Plugin(gpu);
    } else {
        Check(false, "a software Direct3D 12 device is available");
    }
    printf(failures ? "%d failed\n" : "all passed\n", failures);
    return failures;
}
