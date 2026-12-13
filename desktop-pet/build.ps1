# Build the Windows companion with the installed .NET Framework compiler and Windows SDK.
param([string]$OutputName = 'Xiaosiyou.exe', [string]$GestureDirectory = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
$metadata = Get-ChildItem $sdk -Directory | Where-Object { $_.Name -match '^10\.' } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$metadata) { throw 'Windows 10/11 SDK metadata is required to build.' }
$refs = @('System.Net.Http','System.Web.Extensions','System.Security','System.Xaml','System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','WPF\UIAutomationTypes','WPF\UIAutomationClient')
$arguments = @('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001',"/out:$PSScriptRoot\$OutputName", "/r:$($metadata.FullName)\Windows.winmd")
foreach ($reference in $refs) { $arguments += "/r:$framework\$reference.dll" }
$arguments += "/resource:$PSScriptRoot\..\decoded\final\spritesheet-extended.png,atlas.png"
$arguments += "/resource:$PSScriptRoot\..\motion_profile.json,motion.json"
$arguments += "/resource:$PSScriptRoot\Memory.default.md,persona.md"
$arguments += "/win32icon:$PSScriptRoot\Xiaosiyou.ico"
$arguments += "/r:$framework\System.Windows.Forms.dll"
$arguments += "/r:$framework\System.Drawing.dll"
foreach ($outfit in 'white','navy','star') { $arguments += "/resource:$PSScriptRoot\$outfit.png,$outfit.png" }
$arguments += "/resource:$PSScriptRoot\gesture-motion.json,gesture-motion.json"
$arguments += "/resource:$GestureDirectory\walk-motion.json,walk-motion.json"
foreach ($outfit in 'original','white','navy','star') { $arguments += "/resource:$GestureDirectory\$outfit-motion.png,$outfit-motion.png" }
$arguments += "/r:$framework\Microsoft.VisualBasic.dll"
$sources = (Get-ChildItem "$PSScriptRoot\*.cs").FullName
& "$framework\csc.exe" @arguments @sources
if ($LASTEXITCODE) { exit $LASTEXITCODE }
