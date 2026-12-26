# Build the Windows companion with the installed .NET Framework compiler and Windows SDK.
param([string]$OutputName = 'Xiaosiyou.exe', [string]$GestureDirectory = $PSScriptRoot, [switch]$Installed, [switch]$Test)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
$metadata = Get-ChildItem $sdk -Directory | Where-Object { $_.Name -match '^10\.' } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$metadata) { throw 'Windows 10/11 SDK metadata is required to build.' }
$refs = @('System.Net.Http','System.Web.Extensions','System.Security','System.Xaml','System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','WPF\System.Speech','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','WPF\UIAutomationTypes','WPF\UIAutomationClient')
$target = '/target:winexe'
if ($Test) {
    $target = '/target:exe'
    $OutputName = "Regression-$PID.exe"
}
$arguments = @('/nologo',$target,'/platform:x64','/optimize+','/codepage:65001',"/out:$PSScriptRoot\$OutputName", "/r:$($metadata.FullName)\Windows.winmd")
foreach ($reference in $refs) { $arguments += "/r:$framework\$reference.dll" }
if ($Installed) { $arguments += '/define:INSTALLED' }
$arguments += "/resource:$PSScriptRoot\Memory.default.md,persona.md"
$arguments += "/r:$framework\Microsoft.VisualBasic.dll"
$arguments += "/win32icon:$PSScriptRoot\Xiaosiyou.ico"
$arguments += "/r:$framework\System.Windows.Forms.dll"
$arguments += "/r:$framework\System.Drawing.dll"
$arguments += "/resource:$PSScriptRoot\gesture-motion.json,gesture-motion.json"
$arguments += "/resource:$GestureDirectory\walk-motion.json,walk-motion.json"
$arguments += "/resource:$PSScriptRoot\AssistantBlank.pptx,assistant.pptx"
$sources = (Get-ChildItem "$PSScriptRoot\*.cs").FullName
if ($Test) {
    $binary = Join-Path $PSScriptRoot $OutputName
    try {
        & "$framework\csc.exe" @arguments /main:Xiaosiyou.Regression @sources "$PSScriptRoot\tests\Regression.cs"
        if ($LASTEXITCODE) { throw 'Test compilation failed.' }
        & $binary
        if ($LASTEXITCODE) { throw 'Regression failed.' }
    } finally {
        if (Test-Path -LiteralPath $binary) { Remove-Item -LiteralPath $binary }
    }
    return
}
$motions = Get-Content -LiteralPath "$PSScriptRoot\gesture-motion.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$clips = @('preview') + @($motions.PSObject.Properties | ForEach-Object { $_.Value.start })
foreach ($outfit in 'original','white','navy','star') {
    $arguments += "/resource:$PSScriptRoot\$outfit.png,$outfit.png"
    foreach ($clip in $clips) {
        $file = "$outfit-$clip.png"
        $arguments += "/resource:$GestureDirectory\motion\$file,$file"
    }
}
& "$framework\csc.exe" @arguments @sources
if ($LASTEXITCODE) { exit $LASTEXITCODE }
