#include "panels.h"

#include <cstring>

using Microsoft::WRL::ComPtr;

namespace panels {

namespace {
enum class Order { Bgra, Rgba, Rgb10, Unsupported };

Order OrderOf(DXGI_FORMAT format, DXGI_FORMAT& copyFormat) {
    switch (format) {
    case DXGI_FORMAT_B8G8R8A8_TYPELESS:
    case DXGI_FORMAT_B8G8R8A8_UNORM:
    case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
        copyFormat = DXGI_FORMAT_B8G8R8A8_UNORM;
        return Order::Bgra;
    case DXGI_FORMAT_R8G8B8A8_TYPELESS:
    case DXGI_FORMAT_R8G8B8A8_UNORM:
    case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
        copyFormat = DXGI_FORMAT_R8G8B8A8_UNORM;
        return Order::Rgba;
    case DXGI_FORMAT_R10G10B10A2_TYPELESS:
    case DXGI_FORMAT_R10G10B10A2_UNORM:
        copyFormat = DXGI_FORMAT_R10G10B10A2_UNORM;
        return Order::Rgb10;
    default:
        return Order::Unsupported;
    }
}

uint32_t Convert(uint32_t bgra, Order order) {
    const uint32_t b = bgra & 0xFF, g = (bgra >> 8) & 0xFF, r = (bgra >> 16) & 0xFF, a = bgra >> 24;
    switch (order) {
    case Order::Rgba:
        return r | (g << 8) | (b << 16) | (a << 24);
    case Order::Rgb10:
        return ((r << 2) | (r >> 6)) | (((g << 2) | (g >> 6)) << 10) | (((b << 2) | (b >> 6)) << 20) | ((a >> 6) << 30);
    default:
        return bgra;
    }
}

void Transition(ID3D12GraphicsCommandList* list, ID3D12Resource* resource, D3D12_RESOURCE_STATES from,
                D3D12_RESOURCE_STATES to) {
    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition.pResource = resource;
    barrier.Transition.StateBefore = from;
    barrier.Transition.StateAfter = to;
    barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    list->ResourceBarrier(1, &barrier);
}
} // namespace

bool Painter::Init(ID3D12Device* device, ID3D12CommandQueue* queue, std::string& error) {
    device_ = device;
    queue_ = queue;
    for (auto& frame : frames_) {
        if (FAILED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&frame.allocator)))) {
            error = "couldn't create a command allocator";
            return false;
        }
    }
    if (FAILED(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, frames_[0].allocator.Get(), nullptr,
                                         IID_PPV_ARGS(&list_)))) {
        error = "couldn't create a command list";
        return false;
    }
    list_->Close();
    if (FAILED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&fence_)))) {
        error = "couldn't create a fence";
        return false;
    }
    event_ = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    return event_ != nullptr;
}

void Painter::Wait(uint64_t value) {
    if (fence_ && fence_->GetCompletedValue() < value && SUCCEEDED(fence_->SetEventOnCompletion(value, event_))) {
        WaitForSingleObject(event_, 1000);
    }
}

void Painter::WaitIdle() {
    Wait(signalled_);
}

Painter::~Painter() {
    WaitIdle();
    if (event_) {
        CloseHandle(event_);
    }
}

bool Painter::Draw(ID3D12Resource* target, D3D12_RESOURCE_STATES state, const std::vector<Item>& items,
                   std::string& error) {
    const auto desc = target->GetDesc();
    DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN;
    const auto order = OrderOf(desc.Format, format);
    if (order == Order::Unsupported || desc.SampleDesc.Count != 1) {
        error = "the UI texture's format (" + std::to_string(desc.Format) + ") isn't one this can draw into";
        return false;
    }

    // Each picture gets its own stretch of one upload buffer, rows padded as Direct3D requires.
    struct Slot {
        const Item* item;
        uint64_t offset;
        uint32_t pitch;
    };
    std::vector<Slot> slots;
    uint64_t size = 0;
    for (const auto& item : items) {
        const auto& box = item.box;
        if (!item.image || item.image->empty() || item.image->width != box.w || item.image->height != box.h ||
            box.x < 0 || box.y < 0 || static_cast<uint64_t>(box.x + box.w) > desc.Width ||
            static_cast<UINT>(box.y + box.h) > desc.Height) {
            continue;
        }
        const uint32_t pitch = (box.w * 4 + D3D12_TEXTURE_DATA_PITCH_ALIGNMENT - 1) &
                               ~(D3D12_TEXTURE_DATA_PITCH_ALIGNMENT - 1u);
        const uint64_t offset = (size + D3D12_TEXTURE_DATA_PLACEMENT_ALIGNMENT - 1) &
                                ~(D3D12_TEXTURE_DATA_PLACEMENT_ALIGNMENT - 1ull);
        slots.push_back({&item, offset, pitch});
        size = offset + static_cast<uint64_t>(pitch) * box.h;
    }
    if (slots.empty()) {
        return true;
    }

    auto& frame = frames_[next_];
    next_ = (next_ + 1) % Frames;
    Wait(frame.fence);
    if (fence_->GetCompletedValue() < frame.fence) {
        return true; // the GPU is far behind; skip this frame rather than reuse memory it's reading
    }

    if (frame.uploadSize < size) {
        D3D12_HEAP_PROPERTIES heap{};
        heap.Type = D3D12_HEAP_TYPE_UPLOAD;
        D3D12_RESOURCE_DESC buffer{};
        buffer.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
        buffer.Width = size;
        buffer.Height = 1;
        buffer.DepthOrArraySize = 1;
        buffer.MipLevels = 1;
        buffer.SampleDesc.Count = 1;
        buffer.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        ComPtr<ID3D12Resource> upload;
        if (FAILED(device_->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &buffer,
                                                    D3D12_RESOURCE_STATE_GENERIC_READ, nullptr,
                                                    IID_PPV_ARGS(&upload)))) {
            error = "couldn't create an upload buffer";
            return false;
        }
        frame.upload = upload;
        frame.uploadSize = size;
    }

    uint8_t* memory = nullptr;
    const D3D12_RANGE none{0, 0};
    if (FAILED(frame.upload->Map(0, &none, reinterpret_cast<void**>(&memory)))) {
        error = "couldn't map the upload buffer";
        return false;
    }
    for (const auto& slot : slots) {
        const auto& image = *slot.item->image;
        for (int y = 0; y < image.height; y++) {
            auto* to = reinterpret_cast<uint32_t*>(memory + slot.offset + static_cast<uint64_t>(slot.pitch) * y);
            const uint32_t* from = &image.pixels[static_cast<size_t>(y) * image.width];
            if (order == Order::Bgra) {
                memcpy(to, from, static_cast<size_t>(image.width) * 4);
                continue;
            }
            for (int x = 0; x < image.width; x++) {
                to[x] = Convert(from[x], order);
            }
        }
    }
    frame.upload->Unmap(0, nullptr);

    if (FAILED(frame.allocator->Reset()) || FAILED(list_->Reset(frame.allocator.Get(), nullptr))) {
        error = "couldn't reset the command list";
        return false;
    }
    Transition(list_.Get(), target, state, D3D12_RESOURCE_STATE_COPY_DEST);
    for (const auto& slot : slots) {
        D3D12_TEXTURE_COPY_LOCATION to{};
        to.pResource = target;
        to.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
        D3D12_TEXTURE_COPY_LOCATION from{};
        from.pResource = frame.upload.Get();
        from.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
        from.PlacedFootprint.Offset = slot.offset;
        from.PlacedFootprint.Footprint = {format, static_cast<UINT>(slot.item->box.w),
                                          static_cast<UINT>(slot.item->box.h), 1, slot.pitch};
        list_->CopyTextureRegion(&to, slot.item->box.x, slot.item->box.y, 0, &from, nullptr);
    }
    Transition(list_.Get(), target, D3D12_RESOURCE_STATE_COPY_DEST, state);
    if (FAILED(list_->Close())) {
        error = "couldn't record the copy";
        return false;
    }
    ID3D12CommandList* lists[] = {list_.Get()};
    queue_->ExecuteCommandLists(1, lists);
    queue_->Signal(fence_.Get(), ++signalled_);
    frame.fence = signalled_;
    frame.target = target;
    return true;
}

} // namespace panels
