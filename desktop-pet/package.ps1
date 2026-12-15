# Build a standalone offline installer with NSIS 3 and the Windows SDK.
param([string]$MakeNsis = 'makensis.exe')
$ErrorActionPreference = 'Stop'
$compiler = (Get-Command $MakeNsis -CommandType Application).Source
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
if (!(Test-Path "$PSScriptRoot\motion\original-preview.png")) {
    & python -B "$PSScriptRoot\build_gesture_frames.py"
    if ($LASTEXITCODE) { throw 'Animation build failed.' }
}
& "$PSScriptRoot\build.ps1" -Installed -OutputName 'dist\Xiaosiyou.exe'
if ($LASTEXITCODE) { throw 'Application build failed.' }
& $compiler /V2 /INPUTCHARSET UTF8 "$PSScriptRoot\setup.nsi"
if ($LASTEXITCODE) { throw 'Installer build failed.' }
Get-Item "$dist\Xiaosiyou-Setup.exe"
