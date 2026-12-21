// Fixes the UEVR 1.05 bug that crashes Pinball FX as it starts (.scratch/pfx-uevr-crash/spec.md).
//
// FEnumProperty::update_offsets looks for the property's UEnum pointer by treating every pointer in
// it as a UObject, including the one it has just identified as another property. Reading that one
// as a UObject gives a garbage name index, and now and then the game overruns a stack buffer
// turning it into text. The fix is to skip the offset already identified:
//     if (i == s_underlying_prop_offset) continue;
// It is applied to UEVRBackend.dll in memory; no file is changed.
#pragma once

#include <windows.h>

namespace pfxfix {

enum class Result {
    Applied,
    NotFound, // not the code this knows: another UEVR version
    Failed,
};

// How many times the bad offset has been skipped.
extern volatile LONG g_skipped;

Result Apply(HMODULE backend);

} // namespace pfxfix
