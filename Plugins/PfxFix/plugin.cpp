// VR Table Manager's UEVR plugin that stops Pinball FX crashing as it starts (fix.h) and as it
// closes (quit.h).
// UEVR loads plugins a couple of seconds before the code it corrects first runs. It uses UEVR's C
// interface directly: the C++ wrapper registers every callback, including ones that run that code.

#include "fix.h"
#include "quit.h"

#include <string>

#include "../PfxPanels/third_party/uevr/API.h"

namespace {

const UEVR_PluginInitializeParam* g_param = nullptr;

void Log(const std::string& text) {
    g_param->functions->log_info("VRTM fix: %s", text.c_str());
}

void OnPresent() {
    static bool said = false;
    if (!said && pfxfix::g_skipped > 0) {
        said = true;
        Log("skipped the bad offset in UEVR's enum search");
    }
}

// Beside the profile's log.txt: <profile>\plugins\pfx_fix.dll -> <profile>\pfx_quit.log
std::wstring QuitLog(HMODULE self) {
    wchar_t path[MAX_PATH] = {};
    GetModuleFileNameW(self, path, MAX_PATH);
    std::wstring folder = path;
    for (int i = 0; i < 2; i++) {
        folder.erase(folder.find_last_of(L'\\'));
    }
    return folder + L"\\pfx_quit.log";
}

} // namespace

extern "C" __declspec(dllexport) void uevr_plugin_required_version(UEVR_PluginVersion* version) {
    version->major = UEVR_PLUGIN_VERSION_MAJOR;
    version->minor = UEVR_PLUGIN_VERSION_MINOR;
    version->patch = UEVR_PLUGIN_VERSION_PATCH;
}

extern "C" __declspec(dllexport) bool uevr_plugin_initialize(const UEVR_PluginInitializeParam* param) {
    g_param = param;

    // The patched code jumps into memory that counts in this DLL: it mustn't be unloaded.
    HMODULE pinned = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                       reinterpret_cast<LPCWSTR>(&OnPresent), &pinned);

    static bool tried = false;
    if (!tried) {
        tried = true;
        const auto backend = GetModuleHandleW(L"UEVRBackend.dll");
        const auto result = backend ? pfxfix::Apply(backend) : pfxfix::Result::NotFound;
        Log(result == pfxfix::Result::Applied    ? "startup crash fix applied"
            : result == pfxfix::Result::NotFound ? "this UEVR isn't the one the startup crash fix knows; nothing changed"
                                                 : "couldn't apply the startup crash fix");
        Log(pfxfix::ApplyQuitFix(QuitLog(pinned).c_str()) ? "closing crash fix applied"
                                                           : "couldn't apply the closing crash fix");
    }
    param->callbacks->on_present(OnPresent);
    return true;
}
