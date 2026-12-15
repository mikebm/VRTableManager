#include "quit.h"

#include <cstdint>
#include <cstdio>
#include <cstring>
#include <cwchar>

namespace pfxfix {
namespace {

wchar_t g_log[MAX_PATH] = {};

void Note(UINT status) {
    const auto file = CreateFileW(g_log, FILE_APPEND_DATA, FILE_SHARE_READ, nullptr, OPEN_ALWAYS,
                                  FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        return;
    }
    SYSTEMTIME now;
    GetLocalTime(&now);
    char line[128];
    const int length = snprintf(line, sizeof(line), "%04u-%02u-%02u %02u:%02u:%02u ended the game as it quit (%u)\r\n",
                                now.wYear, now.wMonth, now.wDay, now.wHour, now.wMinute, now.wSecond, status);
    DWORD written = 0;
    WriteFile(file, line, static_cast<DWORD>(length), &written, nullptr);
    CloseHandle(file);
}

// Never returns, so the function it replaces is never needed again.
void WINAPI End(UINT status) {
    Note(status);
    TerminateProcess(GetCurrentProcess(), status);
}

} // namespace

bool ApplyQuitFix(const wchar_t* log) {
    const auto ntdll = GetModuleHandleW(L"ntdll.dll");
    const auto exit = ntdll ? reinterpret_cast<uint8_t*>(GetProcAddress(ntdll, "RtlExitUserProcess")) : nullptr;
    if (!exit || wcsncpy_s(g_log, log, _TRUNCATE) != 0) {
        return false;
    }

    // jmp [rip+0], followed by the address it reads.
    uint8_t jump[14] = {0xFF, 0x25, 0, 0, 0, 0};
    const auto target = &End;
    memcpy(jump + 6, &target, 8);

    DWORD old = 0;
    if (!VirtualProtect(exit, sizeof(jump), PAGE_EXECUTE_READWRITE, &old)) {
        return false;
    }
    memcpy(exit, jump, sizeof(jump));
    VirtualProtect(exit, sizeof(jump), old, &old);
    FlushInstructionCache(GetCurrentProcess(), exit, sizeof(jump));
    return true;
}

} // namespace pfxfix
