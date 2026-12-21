// Test only, never shipped: asks UEVR for one object on the 120th frame, which makes it run
// the same search that crashes Pinball FX (UEVR otherwise only runs it once a headset is showing).

#include "../PfxPanels/third_party/uevr/API.h"

namespace {

const UEVR_PluginInitializeParam* g_param = nullptr;

void OnPresent() {
    static int ticks = 0;
    if (++ticks != 120) {
        return;
    }
    g_param->functions->log_info("VRTM poke: asking for an object");
    const auto found = g_param->sdk->uobject_array->find_uobject(L"ScriptStruct /Script/CoreUObject.Vector");
    g_param->functions->log_info("VRTM poke: %s", found ? "found it" : "not found");
}

} // namespace

extern "C" __declspec(dllexport) void uevr_plugin_required_version(UEVR_PluginVersion* version) {
    version->major = UEVR_PLUGIN_VERSION_MAJOR;
    version->minor = UEVR_PLUGIN_VERSION_MINOR;
    version->patch = UEVR_PLUGIN_VERSION_PATCH;
}

extern "C" __declspec(dllexport) bool uevr_plugin_initialize(const UEVR_PluginInitializeParam* param) {
    g_param = param;
    param->callbacks->on_present(OnPresent);
    return true;
}
