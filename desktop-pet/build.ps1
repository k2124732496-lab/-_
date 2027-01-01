# Build the Windows companion with the installed .NET Framework compiler and Windows SDK.
param([string]$OutputName = 'Xiaosiyou.exe', [string]$GestureDirectory = $PSScriptRoot, [switch]$Installed, [switch]$Test)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $csc -PathType Leaf)) { throw ".NET Framework 4.x compiler not found: $csc" }
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
$metadata = Get-ChildItem -LiteralPath $sdk -Directory | Where-Object { $_.Name -match '^10\.' } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$metadata) { throw 'Windows 10/11 SDK metadata is required to build.' }

$gestureRoot = (Resolve-Path -LiteralPath $GestureDirectory).Path
$gestureJsonPath = Join-Path $PSScriptRoot 'gesture-motion.json'
$walkJsonPath = Join-Path $gestureRoot 'walk-motion.json'
foreach ($requiredFile in @(
    (Join-Path $PSScriptRoot 'Memory.default.md'),
    (Join-Path $PSScriptRoot 'Xiaosiyou.ico'),
    (Join-Path $PSScriptRoot 'AssistantBlank.pptx'),
    $gestureJsonPath,
    $walkJsonPath
)) {
    if (!(Test-Path -LiteralPath $requiredFile -PathType Leaf) -or (Get-Item -LiteralPath $requiredFile).Length -le 0) {
        throw "Required build resource is missing or empty: $requiredFile"
    }
}

$motions = Get-Content -LiteralPath $gestureJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
$walkData = Get-Content -LiteralPath $walkJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
$outfits = @('original', 'white', 'navy', 'star')
$requiredGestures = @(
    '慢走','鞠躬','吃糕点','微笑','被吓一跳','生气','开心','挥手告别','害羞','打哈欠',
    '坐下','睡觉','思考','拖动','注视','落地','起跳','专属道具','小跑','伸懒腰','呼吸',
    '抓边','攀爬','翻上窗沿','垂腿坐','顶部悬挂','下落','甩动慌张','晕眩',
    '连续摸头','戳脸','拨呆毛','投喂','靠近探头'
)
$gestureProps = @($motions.PSObject.Properties)
$gestureNames = @($gestureProps | ForEach-Object { $_.Name })
foreach ($req in $requiredGestures) {
    if ($gestureNames -notcontains $req) {
        throw "gesture-motion.json is missing required gesture: $req"
    }
}
$seenStarts = @{}
$starts = @()
foreach ($prop in $gestureProps) {
    $startVal = [int]$prop.Value.start
    if ($seenStarts.ContainsKey($startVal)) {
        throw "Duplicate start offset $startVal in gesture-motion.json ($($seenStarts[$startVal]) and $($prop.Name))."
    }
    $seenStarts[$startVal] = $prop.Name
    $starts += $startVal
}
$clips = @('preview') + $starts

$walkTrackNames = @($walkData.PSObject.Properties | ForEach-Object { $_.Name })
foreach ($outfit in $outfits) {
    foreach ($trackKey in @($outfit, "$outfit-run")) {
        if ($walkTrackNames -notcontains $trackKey) {
            throw "walk-motion.json is missing required track: $trackKey"
        }
    }
}

$refs = @('System.IO.Compression','System.Net.Http','System.Web.Extensions','System.Security','System.Xaml','System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','WPF\System.Speech','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','WPF\UIAutomationTypes','WPF\UIAutomationClient')
$target = '/target:winexe'
if ($Test) {
    $target = '/target:exe'
    $OutputName = "Regression-$PID.exe"
}
$outPath = if ([System.IO.Path]::IsPathRooted($OutputName)) { $OutputName } else { Join-Path $PSScriptRoot $OutputName }
$outParent = Split-Path -Parent $outPath
if (![string]::IsNullOrWhiteSpace($outParent) -and !(Test-Path -LiteralPath $outParent -PathType Container)) {
    New-Item -ItemType Directory -Path $outParent -Force | Out-Null
}

$arguments = @('/nologo',$target,'/platform:x64','/optimize+','/codepage:65001',"/out:$outPath", "/r:$($metadata.FullName)\Windows.winmd")
foreach ($reference in $refs) { $arguments += "/r:$framework\$reference.dll" }
if ($Installed) { $arguments += '/define:INSTALLED' }
$arguments += "/resource:$PSScriptRoot\Memory.default.md,persona.md"
$arguments += "/r:$framework\Microsoft.VisualBasic.dll"
$arguments += "/win32icon:$PSScriptRoot\Xiaosiyou.ico"
$arguments += "/r:$framework\System.Windows.Forms.dll"
$arguments += "/r:$framework\System.Drawing.dll"
$arguments += "/resource:$gestureJsonPath,gesture-motion.json"
$arguments += "/resource:$walkJsonPath,walk-motion.json"
$arguments += "/resource:$PSScriptRoot\AssistantBlank.pptx,assistant.pptx"

foreach ($outfit in $outfits) {
    $baseSprite = Join-Path $PSScriptRoot "$outfit.png"
    if (!(Test-Path -LiteralPath $baseSprite -PathType Leaf) -or (Get-Item -LiteralPath $baseSprite).Length -le 0) {
        throw "Outfit base sprite is missing or empty: $baseSprite"
    }
    $arguments += "/resource:$baseSprite,$outfit.png"
    foreach ($clip in $clips) {
        $file = "$outfit-$clip.png"
        $clipPath = Join-Path $gestureRoot "motion\$file"
        if (!(Test-Path -LiteralPath $clipPath -PathType Leaf) -or (Get-Item -LiteralPath $clipPath).Length -le 0) {
            throw "Motion clip resource is missing or empty: $clipPath"
        }
        $arguments += "/resource:$clipPath,$file"
    }
}

$sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name).FullName
if ($Test) {
    try {
        & $csc @arguments /main:Xiaosiyou.Regression @sources "$PSScriptRoot\tests\Regression.cs"
        if ($LASTEXITCODE) { throw 'Test compilation failed.' }
        & $outPath
        if ($LASTEXITCODE) { throw 'Regression failed.' }
    } finally {
        if (Test-Path -LiteralPath $outPath -PathType Leaf) { Remove-Item -LiteralPath $outPath -Force }
    }
    return
}
& $csc @arguments /main:Xiaosiyou.Pet @sources
if ($LASTEXITCODE) { exit $LASTEXITCODE }
