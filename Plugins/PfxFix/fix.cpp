#include "fix.h"

#include <cstdint>
#include <cstring>
#include <vector>

namespace pfxfix {

volatile LONG g_skipped = 0;

namespace {

// -1 stands for any byte.
std::vector<uint8_t*> FindAll(uint8_t* begin, uint8_t* end, const std::vector<int>& pattern) {
    std::vector<uint8_t*> found;
    for (uint8_t* at = begin; at + pattern.size() <= end; at++) {
        size_t i = 0;
        while (i < pattern.size() && (pattern[i] < 0 || at[i] == pattern[i])) {
            i++;
        }
        if (i == pattern.size()) {
            found.push_back(at);
        }
    }
    return found;
}

// Where an instruction's 32-bit relative operand points; `next` is the instruction after it.
uint8_t* Target(const uint8_t* operand, uint8_t* next) {
    int32_t offset;
    memcpy(&offset, operand, 4);
    return next + offset;
}

// Executable memory within reach of a 32-bit jump from `from`.
uint8_t* AllocateNear(const uint8_t* from) {
    SYSTEM_INFO info{};
    GetSystemInfo(&info);
    const uintptr_t step = info.dwAllocationGranularity;
    const uintptr_t start = reinterpret_cast<uintptr_t>(from) & ~(step - 1);
    for (uintptr_t distance = step; distance < 0x70000000; distance += step) {
        for (const uintptr_t at : {start - distance, start + distance}) {
            if (auto memory = VirtualAlloc(reinterpret_cast<void*>(at), 0x1000, MEM_COMMIT | MEM_RESERVE,
                                           PAGE_EXECUTE_READWRITE)) {
                return static_cast<uint8_t*>(memory);
            }
        }
    }
    return nullptr;
}

bool Relative(uint8_t* operand, const uint8_t* next, const uint8_t* target) {
    const auto offset = target - next;
    if (offset < INT32_MIN || offset > INT32_MAX) {
        return false;
    }
    const auto value = static_cast<int32_t>(offset);
    memcpy(operand, &value, 4);
    return true;
}

} // namespace

Result Apply(HMODULE backend) {
    auto base = reinterpret_cast<uint8_t*>(backend);
    const auto nt =
        reinterpret_cast<const IMAGE_NT_HEADERS*>(base + reinterpret_cast<const IMAGE_DOS_HEADER*>(base)->e_lfanew);
    const size_t size = nt->OptionalHeader.SizeOfImage;
    uint8_t* code = nullptr;
    uint8_t* codeEnd = nullptr;
    auto section = IMAGE_FIRST_SECTION(nt);
    for (int i = 0; i < nt->FileHeader.NumberOfSections; i++, section++) {
        if (memcmp(section->Name, ".text", 6) == 0) {
            code = base + section->VirtualAddress;
            codeEnd = code + section->Misc.VirtualSize;
        }
    }
    if (!code) {
        return Result::NotFound;
    }

    // The top of the second loop: mov [rsp+70h],r14 / cmp r14,r13 / jae out / mov rax,[r14+r15] /
    // mov rcx,[r14+r12] / test rax,rax / je next / test rcx,rcx / je next
    const auto loops = FindAll(code, codeEnd,
                               {0x4C, 0x89, 0x74, 0x24, 0x70, 0x4D, 0x3B, 0xF5, 0x0F, 0x83, -1,   -1,
                                -1,   -1,   0x4B, 0x8B, 0x04, 0x3E, 0x4B, 0x8B, 0x0C, 0x26, 0x48, 0x85,
                                0xC0, 0x0F, 0x84, -1,   -1,   -1,   -1,   0x48, 0x85, 0xC9, 0x0F, 0x84});
    if (loops.size() != 1) {
        return Result::NotFound;
    }

    // Where the first loop keeps what it found: mov [underlying],edi / call / lea rdx,[its message]
    const char message[] = "[FEnumProperty::update_offsets] Found underlying prop offset";
    uint8_t* underlying = nullptr;
    for (auto at : FindAll(code, codeEnd,
                           {0x89, 0x3D, -1, -1, -1, -1, 0xE8, -1, -1, -1, -1, 0x48, 0x8D, 0x15, -1, -1, -1, -1})) {
        const auto text = Target(at + 14, at + 18);
        if (text >= base && text + sizeof(message) <= base + size && memcmp(text, message, sizeof(message) - 1) == 0) {
            underlying = Target(at + 2, at + 6);
        }
    }
    if (!underlying) {
        return Result::NotFound;
    }

    // cmp r14d,[underlying] / jne keep / add r14,8 / count it
    // keep: mov [rsp+70h],r14 / jmp back
    uint8_t stub[] = {
        0x44, 0x3B, 0x35, 0,    0,    0, 0,             // 0  cmp r14d, [rip+underlying]
        0x75, 28 - 9,                                   // 7  jne 28
        0x49, 0x83, 0xC6, 0x08,                         // 9  add r14, 8
        0x50,                                           // 13 push rax
        0x48, 0xB8, 0,    0,    0,    0, 0, 0, 0, 0,    // 14 mov rax, &g_skipped
        0xF0, 0xFF, 0x00,                               // 24 lock inc dword [rax]
        0x58,                                           // 27 pop rax
        0x4C, 0x89, 0x74, 0x24, 0x70,                   // 28 mov [rsp+70h], r14
        0xE9, 0,    0,    0,    0,                      // 33 jmp back
    };
    const auto loop = loops[0];
    const auto memory = AllocateNear(loop);
    if (!memory) {
        return Result::Failed;
    }
    const auto counter = &g_skipped;
    memcpy(stub + 16, &counter, 8);
    if (!Relative(stub + 3, memory + 7, underlying) || !Relative(stub + 34, memory + sizeof(stub), loop + 5)) {
        return Result::Failed;
    }
    memcpy(memory, stub, sizeof(stub));

    uint8_t jump[5] = {0xE9};
    DWORD old = 0;
    if (!Relative(jump + 1, loop + 5, memory) || !VirtualProtect(loop, sizeof(jump), PAGE_EXECUTE_READWRITE, &old)) {
        return Result::Failed;
    }
    memcpy(loop, jump, sizeof(jump));
    VirtualProtect(loop, sizeof(jump), old, &old);
    FlushInstructionCache(GetCurrentProcess(), loop, sizeof(jump));
    return Result::Applied;
}

} // namespace pfxfix
