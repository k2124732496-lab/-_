# 桌宠动作实机验收入口：在指定输出目录内建唯一隔离临时子目录，加载本地已编译 EXE 执行资源核验与 WPF 实时同向走转跑停步采样。
param(
    [string]$ExePath = '',
    [string]$OutDir = '',
    [string]$CompareWith = '',
    [string]$CharacterSdkDir = '',
    [string[]]$Outfits = @('original', 'white', 'navy', 'star')
)

$ErrorActionPreference = 'Stop'

# 解析待测 EXE 路径与证据输出目录（默认相对当前 tests 目录）。
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $ExePath = Join-Path $repoRoot 'Xiaosiyou.exe'
}
$ExePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ExePath)
if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
    throw "Target executable not found: $ExePath"
}

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $OutDir = Join-Path $PSScriptRoot ('motion-evidence\' + $stamp)
}
$OutDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

# 临时目录一律建在 -OutDir 下，命名唯一，退出时只清理自己创建的子目录。
$runTag = '_tmp_' + $PID + '_' + ([guid]::NewGuid().ToString('N').Substring(0, 8))
$tempDir = Join-Path $OutDir $runTag
$createdTempDir = $false

$runnerSource = Join-Path $PSScriptRoot 'VerifyMotion.cs'
if (-not (Test-Path -LiteralPath $runnerSource -PathType Leaf)) {
    throw "Runner source not found: $runnerSource"
}

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    throw ".NET Framework 4.x compiler not found: $csc"
}

function Write-Utf8NoBom([string]$path, [string]$text) {
    $enc = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($path, $text, $enc)
}

function Seed-IsolatedData([string]$dir, [string]$today) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    # 预置离线占位配置与养成状态，避免首次启动弹聊天窗、播提示音、发问候气泡或触发跨日同步，不访问网络与真实用户数据。
    $settingsJson = '{"Text":{"BaseUrl":"https://127.0.0.1","Model":"offline-verify","ProtectedKey":"offline-verify-placeholder"}}'
    $uiJson = '{"ThemeMode":"day","PetScale":0.6666667,"SoundMode":0,"PetQuiet":false,"DisableCare":true,"DisableSummary":true,"GreetingDate":"' + $today + '"}'
    $lifeJson = '{"Mood":78,"Energy":85,"Affection":0,"FirstMetDate":"' + $today + '","LastActiveDate":"' + $today + '","TodayDate":"' + $today + '","TotalFocusMinutes":0,"Milestones":[],"ActivityMode":"auto","GravityEnabled":true,"LinkEnabled":false,"FocusSynced":true,"FocusRewardCarryMinutes":0,"TodayCasualAffection":0}'
    Write-Utf8NoBom (Join-Path $dir 'settings.json') $settingsJson
    Write-Utf8NoBom (Join-Path $dir 'ui.json') $uiJson
    Write-Utf8NoBom (Join-Path $dir 'pet-state.json') $lifeJson
    Write-Utf8NoBom (Join-Path $dir 'outfit.txt') 'original'
}

$compareFull = ''
if (-not [string]::IsNullOrWhiteSpace($CompareWith)) {
    $compareFull = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($CompareWith)
}

$runnerExit = 1
try {
    New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
    $createdTempDir = $true

    $today = Get-Date -Format 'yyyy-MM-dd'
    Seed-IsolatedData $tempDir $today
    Seed-IsolatedData (Join-Path $tempDir 'Data') $today

    # 复制待测 EXE 到隔离目录，保证产品原文件与真实用户数据目录零接触。
    $copiedExe = Join-Path $tempDir ([System.IO.Path]::GetFileName($ExePath))
    Copy-Item -LiteralPath $ExePath -Destination $copiedExe -Force

    # 仅在隔离目录内临时编译 C#5 WPF 驱动，不向仓库落盘二进制。
    $runnerExe = Join-Path $tempDir 'VerifyMotionRunner.exe'
    $refs = @(
        'System.Core',
        'System.Drawing',
        'System.Web.Extensions',
        'System.Xaml',
        'System.Windows.Forms',
        'WPF\WindowsBase',
        'WPF\PresentationCore',
        'WPF\PresentationFramework'
    )
    $cscArgs = @(
        '/nologo',
        '/target:exe',
        '/platform:x64',
        '/optimize+',
        '/codepage:65001',
        "/out:$runnerExe"
    )
    foreach ($r in $refs) {
        $cscArgs += "/r:$framework\$r.dll"
    }
    $cscArgs += $runnerSource

    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Runner compilation failed with exit code $LASTEXITCODE."
    }

    $outfitList = ($Outfits | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join ','
    if ([string]::IsNullOrWhiteSpace($outfitList)) {
        $outfitList = 'original,white,navy,star'
    }

    $sdkFull = if ([string]::IsNullOrWhiteSpace($CharacterSdkDir)) { '' } else { (Resolve-Path -LiteralPath $CharacterSdkDir).Path }
    & $runnerExe $copiedExe $OutDir $outfitList $ExePath $compareFull $sdkFull
    $runnerExit = $LASTEXITCODE
} finally {
    # 只删除本次自己创建的唯一临时子目录，保留 -OutDir 内其他文件与目录。
    if ($createdTempDir -and (Test-Path -LiteralPath $tempDir -PathType Container)) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

exit $runnerExit
