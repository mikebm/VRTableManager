#include "panels.h"

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <cwctype>
#include <sstream>

namespace panels {

Settings ParseSettings(const std::string& text) {
    Settings s;
    std::istringstream lines(text);
    std::string line;
    while (std::getline(lines, line)) {
        const auto eq = line.find('=');
        if (eq == std::string::npos) {
            continue;
        }
        const auto key = line.substr(0, eq);
        const auto value = line.substr(eq + 1);
        if (key == "backglass" || key == "dmd" || key == "dmd_alone") {
            Rect r{};
            if (sscanf_s(value.c_str(), "%f,%f,%f,%f", &r.x, &r.y, &r.w, &r.h) == 4 && r.x >= 0 && r.y >= 0 &&
                r.w > 0 && r.h > 0 && r.x + r.w <= 1.0001f && r.y + r.h <= 1.0001f) {
                (key == "dmd_alone" ? s.dmdAlone : s.place[key == "dmd" ? 1 : 0]) = r;
            }
        } else if (key == "backglass_window" || key == "dmd_window") {
            int w = 0, h = 0;
            if (sscanf_s(value.c_str(), "%dx%d", &w, &h) == 2 && w > 0 && h > 0) {
                const int i = key == "dmd_window" ? 1 : 0;
                s.windowWidth[i] = w;
                s.windowHeight[i] = h;
            }
        } else if (key == "test") {
            s.testPattern = !value.empty() && value[0] == '1';
        }
    }
    return s;
}

Box Fit(const Rect& place, int textureWidth, int textureHeight, int pictureWidth, int pictureHeight) {
    const int left = static_cast<int>(place.x * textureWidth);
    const int top = static_cast<int>(place.y * textureHeight);
    const int width = std::min(static_cast<int>(place.w * textureWidth), textureWidth - left);
    const int height = std::min(static_cast<int>(place.h * textureHeight), textureHeight - top);
    if (width <= 0 || height <= 0 || pictureWidth <= 0 || pictureHeight <= 0) {
        return {0, 0, 0, 0};
    }
    const double scale = std::min(static_cast<double>(width) / pictureWidth,
                                  static_cast<double>(height) / pictureHeight);
    const int w = std::max(1, static_cast<int>(pictureWidth * scale));
    const int h = std::max(1, static_cast<int>(pictureHeight * scale));
    return {left + (width - w) / 2, top + (height - h) / 2, w, h};
}

Image Scale(const Image& source, int width, int height) {
    Image out;
    if (source.empty() || width <= 0 || height <= 0) {
        return out;
    }
    out.width = width;
    out.height = height;
    out.pixels.resize(static_cast<size_t>(width) * height);
    // 16.16 fixed point, sampling at pixel centres.
    const int64_t stepX = (static_cast<int64_t>(source.width) << 16) / width;
    const int64_t stepY = (static_cast<int64_t>(source.height) << 16) / height;
    for (int y = 0; y < height; y++) {
        const int64_t sy = std::max<int64_t>(0, y * stepY + stepY / 2 - 0x8000);
        const int y0 = static_cast<int>(sy >> 16);
        const int y1 = std::min(y0 + 1, source.height - 1);
        const uint32_t fy = (sy >> 8) & 0xFF;
        const uint32_t* row0 = &source.pixels[static_cast<size_t>(y0) * source.width];
        const uint32_t* row1 = &source.pixels[static_cast<size_t>(y1) * source.width];
        uint32_t* to = &out.pixels[static_cast<size_t>(y) * width];
        for (int x = 0; x < width; x++) {
            const int64_t sx = std::max<int64_t>(0, x * stepX + stepX / 2 - 0x8000);
            const int x0 = static_cast<int>(sx >> 16);
            const int x1 = std::min(x0 + 1, source.width - 1);
            const uint32_t fx = (sx >> 8) & 0xFF;
            uint32_t pixel = 0xFF000000u;
            for (int shift = 0; shift < 24; shift += 8) {
                const uint32_t a = (row0[x0] >> shift) & 0xFF, b = (row0[x1] >> shift) & 0xFF;
                const uint32_t c = (row1[x0] >> shift) & 0xFF, d = (row1[x1] >> shift) & 0xFF;
                const uint32_t upper = a * (256 - fx) + b * fx;
                const uint32_t lower = c * (256 - fx) + d * fx;
                pixel |= (((upper * (256 - fy) + lower * fy) >> 16) & 0xFF) << shift;
            }
            to[x] = pixel;
        }
    }
    return out;
}

namespace {
BOOL CALLBACK Collect(HWND window, LPARAM into) {
    DWORD process = 0;
    GetWindowThreadProcessId(window, &process);
    if (process != GetCurrentProcessId() || !IsWindowVisible(window) || IsIconic(window)) {
        return TRUE;
    }
    RECT client{};
    GetClientRect(window, &client);
    if (client.right < 32 || client.bottom < 32) {
        return TRUE;
    }
    // Not GetWindowText: it sends a message to the window's thread, which may be waiting on us.
    wchar_t title[256]{}, name[256]{};
    InternalGetWindowText(window, title, 255);
    GetClassNameW(window, name, 255);
    reinterpret_cast<std::vector<WindowInfo>*>(into)->push_back({window, title, name, client.right, client.bottom});
    return TRUE;
}

bool Contains(std::wstring text, const wchar_t* part) {
    std::transform(text.begin(), text.end(), text.begin(), [](wchar_t c) { return static_cast<wchar_t>(towlower(c)); });
    return text.find(part) != std::wstring::npos;
}
} // namespace

std::vector<WindowInfo> WindowsOfThisProcess() {
    std::vector<WindowInfo> windows;
    EnumWindows(Collect, reinterpret_cast<LPARAM>(&windows));
    return windows;
}

void ChooseWindows(const std::vector<WindowInfo>& windows, HWND main, const Settings& settings,
                   HWND (&chosen)[PanelCount]) {
    chosen[0] = chosen[1] = nullptr;
    auto usable = [&](const WindowInfo& w) {
        // UEVR's own and the console aren't cabinet windows.
        return w.handle != main && w.className != L"ConsoleWindowClass" && !Contains(w.title, L"uevr");
    };
    // First by what the window calls itself, then by the size the app gave it.
    for (const auto& w : windows) {
        if (!usable(w)) {
            continue;
        }
        if (!chosen[0] && (Contains(w.title, L"backglass") || Contains(w.className, L"backglass"))) {
            chosen[0] = w.handle;
        } else if (!chosen[1] && (Contains(w.title, L"dmd") || Contains(w.title, L"dot") ||
                                  Contains(w.className, L"dmd") || Contains(w.className, L"dotmatrix"))) {
            chosen[1] = w.handle;
        }
    }
    for (int i = 0; i < PanelCount; i++) {
        for (const auto& w : windows) {
            if (!chosen[i] && usable(w) && w.handle != chosen[1 - i] &&
                std::abs(w.width - settings.windowWidth[i]) <= 2 && std::abs(w.height - settings.windowHeight[i]) <= 2) {
                chosen[i] = w.handle;
            }
        }
    }
}

bool Capture(HWND window, Image& into) {
    RECT client{};
    if (!IsWindow(window) || !GetClientRect(window, &client) || client.right <= 0 || client.bottom <= 0) {
        return false;
    }
    const int width = client.right, height = client.bottom;
    BITMAPINFO info{};
    info.bmiHeader.biSize = sizeof(info.bmiHeader);
    info.bmiHeader.biWidth = width;
    info.bmiHeader.biHeight = -height; // top row first
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;

    HDC screen = GetDC(nullptr);
    if (!screen) {
        return false;
    }
    void* bits = nullptr;
    HBITMAP bitmap = CreateDIBSection(screen, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    HDC memory = CreateCompatibleDC(screen);
    bool ok = false;
    if (bitmap && memory && bits) {
        HGDIOBJ before = SelectObject(memory, bitmap);
        // PW_CLIENTONLY | PW_RENDERFULLCONTENT: the second is what gets a Direct3D window's picture.
        if (PrintWindow(window, memory, 1 | 2)) {
            GdiFlush();
            into.width = width;
            into.height = height;
            into.pixels.resize(static_cast<size_t>(width) * height);
            memcpy(into.pixels.data(), bits, into.pixels.size() * 4);
            ok = true;
        }
        SelectObject(memory, before);
    }
    if (memory) {
        DeleteDC(memory);
    }
    if (bitmap) {
        DeleteObject(bitmap);
    }
    ReleaseDC(nullptr, screen);
    return ok;
}

} // namespace panels

namespace panels {

// Rows rather than one square picture: what is drawn replaces the menu, so only the arrow itself may be.
std::vector<CursorRow> CursorArrow(int x, int y, int textureWidth, int textureHeight) {
    std::vector<CursorRow> rows;
    const int height = textureHeight / 45;
    const int edge = height / 16 > 1 ? height / 16 : 1;
    if (x < 0 || y < 0 || x >= textureWidth) {
        return rows;
    }
    for (int row = 0; row < height && y + row < textureHeight; row++) {
        const int full = 1 + row * 2 / 3;
        const int width = x + full > textureWidth ? textureWidth - x : full;
        CursorRow out;
        out.box = {x, y + row, width, 1};
        out.image.width = width;
        out.image.height = 1;
        for (int i = 0; i < width; i++) {
            const bool dark = row < edge || row >= height - edge || i < edge || i >= full - edge;
            out.image.pixels.push_back(dark ? 0xFF101010 : 0xFFFFFFFF);
        }
        rows.push_back(std::move(out));
    }
    return rows;
}

} // namespace panels

namespace panels {

Scene SceneFromLog(const std::string& text, Scene before) {
    // In the order written. A pause menu on a table is handled like the menus: the controllers point at it.
    const std::string table = "VRTM table: ", pause = "VRTM pause: ";
    for (std::size_t line = 0; line < text.size();) {
        auto end = text.find('\n', line);
        if (end == std::string::npos) {
            end = text.size();
        }
        const auto row = text.substr(line, end - line);
        line = end + 1;
        if (const auto at = row.find(table); at != std::string::npos) {
            const auto value = at + table.size();
            if (row.compare(value, 4, "none") == 0) {
                before = Scene::Menu;
            } else if (value < row.size() && row[value] >= '0' && row[value] <= '9') {
                before = Scene::Table;
            }
        } else if (const auto at = row.find(pause); at != std::string::npos) {
            const auto value = at + pause.size();
            if (row.compare(value, 3, "yes") == 0) {
                before = Scene::Menu;
            } else if (row.compare(value, 2, "no") == 0 && before == Scene::Menu) {
                before = Scene::Table;
            }
        }
    }
    return before;
}

} // namespace panels

namespace panels {

namespace {
Vector Turn(const Rotation& q, const Vector& v) {
    // v + 2w(q x v) + 2 q x (q x v)
    const Vector t{2 * (q.y * v.z - q.z * v.y), 2 * (q.z * v.x - q.x * v.z), 2 * (q.x * v.y - q.y * v.x)};
    return {v.x + q.w * t.x + q.y * t.z - q.z * t.y, v.y + q.w * t.y + q.z * t.x - q.x * t.z,
            v.z + q.w * t.z + q.x * t.y - q.y * t.x};
}
} // namespace

bool AimAt(const Screen& screen, const Vector& from, const Rotation& aim, float& u, float& v) {
    if (screen.size <= 0 || screen.aspect <= 0) {
        return false;
    }
    // Into the screen's own axes, where it stands at z = -distance facing +z.
    const Rotation back{-screen.facing.x, -screen.facing.y, -screen.facing.z, screen.facing.w};
    const auto at = Turn(back, {from.x - screen.origin.x, from.y - screen.origin.y, from.z - screen.origin.z});
    const auto way = Turn(back, Turn(aim, {0, 0, -1}));
    if (way.z > -0.001f) {
        return false; // along it, or away from it
    }
    const float reach = (-screen.distance - at.z) / way.z;
    if (reach <= 0) {
        return false; // behind the screen
    }
    u = (at.x + way.x * reach - screen.xOffset) / (screen.size * screen.aspect) + 0.5f;
    v = 0.5f - (at.y + way.y * reach - screen.yOffset) / screen.size;
    return u >= 0 && u <= 1 && v >= 0 && v <= 1;
}

MouseStep Pointer::Step(bool hit, int x, int y, bool trigger, int width) {
    MouseStep step;
    const bool pulled = trigger && !triggerBefore_;
    triggerBefore_ = trigger;
    if (hit) {
        // Smoothed against the hand's shake; a big swing is followed at once.
        const bool jump = !placed_ || std::abs(x - x_) + std::abs(y - y_) > width / 10;
        x_ = jump ? x : x_ + (x - x_) * 0.4f;
        y_ = jump ? y : y_ + (y - y_) * 0.4f;
        const int to = static_cast<int>(x_ + 0.5f), down = static_cast<int>(y_ + 0.5f);
        const int moved = std::abs(to - atX_) + std::abs(down - atY_);
        if (pressed_ && !dragging_) {
            dragging_ = moved > width / 40; // a real drag, not the jolt of the trigger
        }
        // A still controller leaves the mouse to whoever else is moving it.
        if (!placed_ || (pressed_ ? dragging_ && moved > 0 : moved > width / 640) || (pulled && !pressed_)) {
            step.move = true;
            atX_ = to;
            atY_ = down;
            placed_ = true;
        }
    }
    if (pulled && hit && !pressed_) {
        step.press = pressed_ = true;
        dragging_ = false;
    }
    step.takeTrigger = pressed_ && trigger;
    if (pressed_ && !trigger) {
        step.release = true;
        pressed_ = false;
    }
    step.x = atX_;
    step.y = atY_;
    return step;
}

MouseStep Pointer::Stop() {
    MouseStep step;
    step.release = pressed_;
    pressed_ = dragging_ = placed_ = false;
    triggerBefore_ = true; // a trigger held through isn't a new pull
    return step;
}

} // namespace panels
