// The parts of the DMD/backglass plugin that don't depend on UEVR, so they can be tested alone.
#pragma once

#include <windows.h>
#include <d3d12.h>
#include <wrl/client.h>

#include <cstdint>
#include <string>
#include <vector>

namespace panels {

// A picture, 4 bytes per pixel in the order blue, green, red, alpha, top row first.
struct Image {
    int width = 0;
    int height = 0;
    std::vector<uint32_t> pixels;
    bool empty() const { return pixels.empty(); }
};

// Where a panel goes, as fractions of the UI texture: left, top, width, height.
struct Rect {
    float x, y, w, h;
};

// A rectangle in pixels.
struct Box {
    int x, y, w, h;
};

enum class Kind { Backglass, Dmd };
constexpr int PanelCount = 2;

struct Settings {
    Rect place[PanelCount] = {{0.32f, 0.02f, 0.36f, 0.34f}, {0.36f, 0.37f, 0.28f, 0.12f}};
    // Where the DMD goes when there is no backglass: high, clear of the playfield.
    Rect dmdAlone = {0.36f, 0.12f, 0.28f, 0.12f};
    // The client size each cabinet window is given, used to tell them apart when their titles don't.
    int windowWidth[PanelCount] = {960, 640};
    int windowHeight[PanelCount] = {540, 160};
    // Draw coloured blocks instead of the windows: shows where the panels land.
    bool testPattern = false;
};

// Reads "key=value" lines ("backglass=x,y,w,h", "dmd=...", "backglass_window=WxH", "dmd_window=WxH",
// "test=1"). Anything missing or unreadable keeps its default.
Settings ParseSettings(const std::string& text);

// The largest box with the picture's shape inside the rectangle, centred.
Box Fit(const Rect& place, int textureWidth, int textureHeight, int pictureWidth, int pictureHeight);

// Resizes (bilinear) and makes every pixel opaque.
Image Scale(const Image& source, int width, int height);

// What a window of the game's own process looks like.
struct WindowInfo {
    HWND handle = nullptr;
    std::wstring title;
    std::wstring className;
    int width = 0;
    int height = 0;
};

// One row of the mouse cursor: a picture one pixel high, or a little more, and where it goes.
struct CursorRow {
    Image image;
    Box box{};
};

// An arrow with its tip at (x, y), white with a dark edge, sized for the texture and cut off at its edges.
std::vector<CursorRow> CursorArrow(int x, int y, int textureWidth, int textureHeight);

enum class Scene { Unknown, Menu, Table };

// What the table script's "VRTM table:" lines in UEVR's log say: the last one in `text`, or `before`
// when it has none. Unknown means the script isn't installed, and the panels are always shown.
Scene SceneFromLog(const std::string& text, Scene before);

// UEVR's menu screen, a flat rectangle in the headset's standing space (metres, y up, -z ahead), placed as UEVR
// 1.05's OverlayComponent places it.
struct Vector {
    float x, y, z;
};
struct Rotation {
    float x, y, z, w; // a unit quaternion
};
struct Screen {
    Vector origin;   // the standing origin, or the head when the menus follow it
    Rotation facing; // which way the screen's own axes point: the recentred forward, or the head's
    float distance, size, xOffset, yOffset; // UI_Distance, UI_Size (its height), UI_X_Offset, UI_Y_Offset
    float aspect;                           // the UI texture's width over its height
};

// Where a controller at `from`, turned as `aim` (it points along its -z), points on the screen: u and v from 0 to 1,
// left to right and top to bottom. False when it points past the screen, or away from it.
bool AimAt(const Screen& screen, const Vector& from, const Rotation& aim, float& u, float& v);

// What the mouse should do for one look at a controller.
struct MouseStep {
    bool move = false, press = false, release = false;
    bool takeTrigger = false; // the trigger is the mouse's: the game mustn't see it too
    int x = 0, y = 0;         // where to move to, in the game window's pixels
};

// Turns where a controller points, and its trigger, into mouse moves and clicks. It steadies the hand's shake, leaves
// the mouse alone while the controller is still, and holds still through a click so it doesn't become a drag.
class Pointer {
public:
    // `hit`: it points at the screen, at (x, y) in a window `width` pixels wide.
    MouseStep Step(bool hit, int x, int y, bool trigger, int width);
    // Lets go of the button, when aiming stops.
    MouseStep Stop();

private:
    bool pressed_ = false, dragging_ = false, triggerBefore_ = false, placed_ = false;
    float x_ = 0, y_ = 0; // where the hand points, smoothed
    int atX_ = 0, atY_ = 0; // where the mouse was last put
};

std::vector<WindowInfo> WindowsOfThisProcess();

// The window to show in each panel, or null. The main game window is never chosen.
void ChooseWindows(const std::vector<WindowInfo>& windows, HWND main, const Settings& settings,
                   HWND (&chosen)[PanelCount]);

// The window's client area, even when another window covers it. False when it can't be read.
bool Capture(HWND window, Image& into);

// Copies pictures into a render target on the game's own command queue.
class Painter {
public:
    bool Init(ID3D12Device* device, ID3D12CommandQueue* queue, std::string& error);

    struct Item {
        const Image* image; // already sized to box
        Box box;
    };

    // The target must be in `state`, and is left in it.
    bool Draw(ID3D12Resource* target, D3D12_RESOURCE_STATES state, const std::vector<Item>& items,
              std::string& error);

    void WaitIdle();
    ~Painter();

private:
    static constexpr int Frames = 6; // two draws a frame
    struct Frame {
        Microsoft::WRL::ComPtr<ID3D12CommandAllocator> allocator;
        Microsoft::WRL::ComPtr<ID3D12Resource> upload;
        Microsoft::WRL::ComPtr<ID3D12Resource> target; // held until the GPU has finished the copy into it
        uint64_t uploadSize = 0;
        uint64_t fence = 0;
    };

    Microsoft::WRL::ComPtr<ID3D12Device> device_;
    Microsoft::WRL::ComPtr<ID3D12CommandQueue> queue_;
    Microsoft::WRL::ComPtr<ID3D12GraphicsCommandList> list_;
    Microsoft::WRL::ComPtr<ID3D12Fence> fence_;
    Frame frames_[Frames];
    HANDLE event_ = nullptr;
    uint64_t signalled_ = 0;
    int next_ = 0;

    void Wait(uint64_t value);
};

} // namespace panels
