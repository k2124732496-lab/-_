# 使用 NSIS 3 与 Windows SDK 构建离线安装包；默认完整重建动作图集，也可传入 -GestureDirectory 复用已校验目录。
param(
    [string]$MakeNsis = 'makensis.exe',
    [string]$GestureDirectory = '',
    [switch]$SkipTest
)
$ErrorActionPreference = 'Stop'
$compiler = (Get-Command $MakeNsis -CommandType Application).Source
$nsiScript = Join-Path $PSScriptRoot 'setup.nsi'
if (!(Test-Path -LiteralPath $nsiScript -PathType Leaf)) { throw "缺少安装脚本：$nsiScript" }

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null

# 若未指定外部图集目录，发布流程明确重新生成整套四服装图集与步态数据，避免残留旧资源。
if ([string]::IsNullOrWhiteSpace($GestureDirectory)) {
    $motionRoot = $PSScriptRoot
    & python -B "$PSScriptRoot\build_gesture_frames.py" --output-dir "$motionRoot"
    if ($LASTEXITCODE) { throw '动作图集生成失败。' }
} else {
    if (!(Test-Path -LiteralPath $GestureDirectory -PathType Container)) { throw "指定的图集目录不存在：$GestureDirectory" }
    $motionRoot = (Resolve-Path -LiteralPath $GestureDirectory).Path
}

# 校验 walk-motion.json、四套立绘及 gesture-motion.json 登记的全部六阶段切片是否齐全非空。
$gestureFile = Join-Path $PSScriptRoot 'gesture-motion.json'
$walkFile = Join-Path $motionRoot 'walk-motion.json'
if (!(Test-Path -LiteralPath $gestureFile -PathType Leaf)) { throw "缺少动作配置文件：$gestureFile" }
if (!(Test-Path -LiteralPath $walkFile -PathType Leaf)) { throw "缺少步态轨迹文件：$walkFile" }

$motions = Get-Content -LiteralPath $gestureFile -Raw -Encoding UTF8 | ConvertFrom-Json
$walkData = Get-Content -LiteralPath $walkFile -Raw -Encoding UTF8 | ConvertFrom-Json
$outfits = @('original', 'white', 'navy', 'star')
$requiredGestures = @(
    '慢走','鞠躬','吃糕点','微笑','被吓一跳','生气','开心','挥手告别','害羞','打哈欠',
    '坐下','睡觉','思考','拖动','注视','落地','起跳','专属道具','小跑','伸懒腰','呼吸',
    '抓边','攀爬','翻上窗沿','垂腿坐','顶部悬挂','下落','甩动慌张','晕眩',
    '连续摸头','戳脸','拨呆毛','投喂','靠近探头'
)
$gestureNames = @($motions.PSObject.Properties | ForEach-Object { $_.Name })
foreach ($req in $requiredGestures) {
    if ($gestureNames -notcontains $req) {
        throw "gesture-motion.json 缺少必需动作：$req"
    }
}

$walkTrackNames = @($walkData.PSObject.Properties | ForEach-Object { $_.Name })
$clips = @('preview') + @($motions.PSObject.Properties | ForEach-Object { $_.Value.start })
foreach ($outfit in $outfits) {
    $baseSprite = Join-Path $PSScriptRoot "$outfit.png"
    if (!(Test-Path -LiteralPath $baseSprite -PathType Leaf) -or (Get-Item -LiteralPath $baseSprite).Length -le 0) {
        throw "缺少服装立绘资源：$baseSprite"
    }
    foreach ($trackKey in @($outfit, "$outfit-run")) {
        if ($walkTrackNames -notcontains $trackKey) {
            throw "walk-motion.json 缺少步态轨道：$trackKey"
        }
    }
    foreach ($clip in $clips) {
        $clipPath = Join-Path $motionRoot "motion\$outfit-$clip.png"
        if (!(Test-Path -LiteralPath $clipPath -PathType Leaf) -or (Get-Item -LiteralPath $clipPath).Length -le 0) {
            throw "缺少动作切片资源：$clipPath"
        }
    }
}

if (-not $SkipTest) {
    & "$PSScriptRoot\build.ps1" -Test -GestureDirectory "$motionRoot"
    if ($LASTEXITCODE) { throw '离线回归测试未通过，中止打包。' }
}

$exeOut = Join-Path $dist 'Xiaosiyou.exe'
& "$PSScriptRoot\build.ps1" -Installed -GestureDirectory "$motionRoot" -OutputName 'dist\Xiaosiyou.exe'
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $exeOut -PathType Leaf) -or (Get-Item -LiteralPath $exeOut).Length -le 0) {
    throw '程序编译失败。'
}

& $compiler /V2 /INPUTCHARSET UTF8 "$nsiScript"
if ($LASTEXITCODE) { throw '安装包编译失败。' }

$setupOut = Join-Path $dist 'Xiaosiyou-Setup.exe'
if (!(Test-Path -LiteralPath $setupOut -PathType Leaf) -or (Get-Item -LiteralPath $setupOut).Length -le 0) {
    throw "未生成有效安装包：$setupOut"
}
Get-Item -LiteralPath $setupOut
