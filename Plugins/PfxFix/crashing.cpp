// For the tests: a DLL that aborts while the process unloads it, as Meta's runtime does.
#include <windows.h>
#include <intrin.h>

BOOL WINAPI DllMain(HINSTANCE, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_DETACH) {
        __fastfail(FAST_FAIL_FATAL_APP_EXIT);
    }
    return TRUE;
}
