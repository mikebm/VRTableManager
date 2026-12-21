<#
Builds pfx_fix.dll (the UEVR plugin) into Plugins\PfxFix\bin, and runs its tests.
Needs Visual Studio or its Build Tools with the "Desktop development with C++" workload.
-Backend is a UEVRBackend.dll to try the fix on (not run, only searched and patched in memory).
#>
param([switch]$SkipTests, [string]$Backend = "$env:USERPROFILE\VPinball\UEVR\UEVRBackend.dll")
$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) { throw 'No Visual Studio or Build Tools found.' }
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Visual Studio is installed without the C++ tools.' }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'

New-Item -ItemType Directory -Force "$here\bin\obj" | Out-Null
$flags = '/nologo /std:c++17 /O2 /EHsc /W4 /MT /DUNICODE /D_UNICODE /DNOMINMAX'

function Invoke-Cl([string]$arguments) {
    cmd /c "call `"$vcvars`" >nul && cd /d `"$here`" && cl $flags $arguments"
    if ($LASTEXITCODE -ne 0) { throw "cl failed ($LASTEXITCODE)" }
}

Invoke-Cl "/LD plugin.cpp fix.cpp quit.cpp /Fo:bin\obj\ /Fe:bin\pfx_fix.dll /link /IMPLIB:bin\obj\pfx_fix.lib"
Invoke-Cl "/LD poke.cpp /Fo:bin\obj\ /Fe:bin\obj\pfx_poke.dll /link /IMPLIB:bin\obj\pfx_poke.lib"
if (-not $SkipTests) {
    Invoke-Cl "/LD crashing.cpp /Fo:bin\obj\ /Fe:bin\obj\crashing.dll /link /IMPLIB:bin\obj\crashing.lib"
    Invoke-Cl "test.cpp fix.cpp quit.cpp /Fo:bin\obj\ /Fe:bin\obj\test.exe"
    if (Test-Path $Backend) { & "$here\bin\obj\test.exe" $Backend } else { & "$here\bin\obj\test.exe" }
    if ($LASTEXITCODE -ne 0) { throw 'plugin tests failed' }
}
Write-Host "Built $here\bin\pfx_fix.dll"
