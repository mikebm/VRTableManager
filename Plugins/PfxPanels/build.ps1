<#
Builds pfx_panels.dll (the UEVR plugin) into Plugins\PfxPanels\bin, and runs its tests.
Needs Visual Studio or its Build Tools with the "Desktop development with C++" workload.
#>
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) { throw 'No Visual Studio or Build Tools found.' }
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Visual Studio is installed without the C++ tools.' }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'

New-Item -ItemType Directory -Force "$here\bin\obj" | Out-Null
$flags = '/nologo /std:c++17 /O2 /EHsc /W4 /MT /DUNICODE /D_UNICODE /DNOMINMAX'
$libs = 'user32.lib gdi32.lib d3d12.lib dxgi.lib'

function Invoke-Cl([string]$arguments) {
    cmd /c "call `"$vcvars`" >nul && cd /d `"$here`" && cl $flags $arguments"
    if ($LASTEXITCODE -ne 0) { throw "cl failed ($LASTEXITCODE)" }
}

Invoke-Cl "/LD plugin.cpp panels.cpp painter.cpp /Fo:bin\obj\ /Fe:bin\pfx_panels.dll /link /IMPLIB:bin\obj\pfx_panels.lib $libs"
if (-not $SkipTests) {
    Invoke-Cl "test.cpp panels.cpp painter.cpp /Fo:bin\obj\ /Fe:bin\obj\test.exe /link $libs"
    Push-Location $here
    try { & "$here\bin\obj\test.exe" } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw 'plugin tests failed' }
}
Write-Host "Built $here\bin\pfx_panels.dll"
