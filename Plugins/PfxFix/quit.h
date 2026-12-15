// Stops Pinball FX crashing as it closes in VR.
//
// Meta's OpenXR runtime (RuntimeIPCServiceClient_64.dll) aborts while the game is closing, after
// the game has written its saves and settings. So when the game asks Windows to end the process,
// it is ended there and then: no DLL gets to unload.
#pragma once

#include <windows.h>

namespace pfxfix {

// Takes over ntdll's RtlExitUserProcess, which every orderly exit goes through (ExitProcess is the
// same function). A line is added to `log` when it is used, so a crash with no line happened
// before this point.
bool ApplyQuitFix(const wchar_t* log);

} // namespace pfxfix
