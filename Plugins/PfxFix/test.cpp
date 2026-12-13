// Tries the fix on a real UEVRBackend.dll, mapped into this process without running any of it.
//   test.exe <path to UEVRBackend.dll>
#include "fix.h"

#include <cstdint>
#include <cstdio>

static int failures = 0;

static void Check(bool ok, const char* what) {
    printf("%s  %s\n", ok ? "PASS" : "FAIL", what);
    failures += ok ? 0 : 1;
}

int wmain(int argc, wchar_t** argv) {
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
