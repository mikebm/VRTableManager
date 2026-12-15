// Tries the fix on a real UEVRBackend.dll, mapped into this process without running any of it.
//   test.exe <path to UEVRBackend.dll>
#include "fix.h"
#include "quit.h"

#include <cstdint>
#include <cstdio>
#include <string>

static int failures = 0;

static void Check(bool ok, const char* what) {
    printf("%s  %s\n", ok ? "PASS" : "FAIL", what);
    failures += ok ? 0 : 1;
}

// Runs this program again to quit with a DLL loaded that aborts as it unloads; returns how it ended.
static DWORD Quit(const wchar_t* self, const wchar_t* mode, const std::wstring& log) {
    std::wstring command = L"\"" + std::wstring(self) + L"\" " + mode + L" \"" + log + L"\"";
    STARTUPINFOW startup{sizeof(startup)};
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(self, &command[0], nullptr, nullptr, FALSE, 0, nullptr, nullptr, &startup, &process)) {
        return 1;
    }
    WaitForSingleObject(process.hProcess, 30000);
    DWORD code = 1;
    GetExitCodeProcess(process.hProcess, &code);
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return code;
}

static void TestQuit() {
    wchar_t self[MAX_PATH] = {};
    GetModuleFileNameW(nullptr, self, MAX_PATH);
    const std::wstring log = std::wstring(self) + L".quit.log";
    DeleteFileW(log.c_str());

    Check(Quit(self, L"quit-unfixed", log) == 0xC0000409, "without the fix, quitting crashes");
    Check(Quit(self, L"quit-fixed", log) == 7, "with it, the program ends with its own exit code");
    Check(GetFileAttributesW(log.c_str()) != INVALID_FILE_ATTRIBUTES, "and says so in the log");
    DeleteFileW(log.c_str());
}

// The program run again by TestQuit.
static int QuitChild(const wchar_t* mode, const wchar_t* log) {
    SetErrorMode(SEM_NOGPFAULTERRORBOX);
    wchar_t self[MAX_PATH] = {};
    GetModuleFileNameW(nullptr, self, MAX_PATH);
    std::wstring folder = self;
    folder.erase(folder.find_last_of(L'\\') + 1);
    if (!LoadLibraryW((folder + L"crashing.dll").c_str())) {
        return 2;
    }
    if (wcscmp(mode, L"quit-fixed") == 0 && !pfxfix::ApplyQuitFix(log)) {
        return 3;
    }
    return 7;
}

int wmain(int argc, wchar_t** argv) {
    if (argc == 3 && wcsncmp(argv[1], L"quit-", 5) == 0) {
        return QuitChild(argv[1], argv[2]);
    }
    TestQuit();
    Check(pfxfix::Apply(GetModuleHandleW(nullptr)) == pfxfix::Result::NotFound, "other code is left alone");
    if (argc < 2) {
        printf("SKIP  no UEVRBackend.dll given\n");
        return failures;
    }
    const auto backend = LoadLibraryExW(argv[1], nullptr, DONT_RESOLVE_DLL_REFERENCES);
    Check(backend != nullptr, "UEVRBackend.dll maps");
    if (backend) {
        Check(pfxfix::Apply(backend) == pfxfix::Result::Applied, "the fix finds its place in this UEVR");
        Check(pfxfix::Apply(backend) == pfxfix::Result::NotFound, "and isn't applied twice");
    }
    printf(failures ? "%d failed\n" : "all passed\n", failures);
    return failures;
}
