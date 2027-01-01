# Uses the actual Xiaosiyou runtime validator, never launches the pet or installs a pack.
# Run in 64-bit Windows PowerShell 5.1 (STA): powershell.exe -NoProfile -STA -File ...
param(
    [Parameter(Mandatory=$true)][string]$ExePath,
    [Parameter(Mandatory=$true)][string]$PackPath
)
$ErrorActionPreference = "Stop"
try {
    if ($PSVersionTable.PSEdition -ne "Desktop" -or [System.Threading.Thread]::CurrentThread.GetApartmentState() -ne "STA") {
        throw "Use 64-bit Windows PowerShell 5.1: powershell.exe -NoProfile -STA -File Validate-CharacterPack.ps1 ..."
    }
    if (![Environment]::Is64BitProcess) { throw "64-bit PowerShell is required." }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
    $PackPath = (Resolve-Path -LiteralPath $PackPath).Path
    Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
    $asm = [Reflection.Assembly]::LoadFrom($ExePath)
    if ((Get-Item -LiteralPath $PackPath).PSIsContainer) {
        $type = $asm.GetType("Xiaosiyou.SkinEditorDocument", $true)
    } else {
        if ([IO.Path]::GetExtension($PackPath) -ine ".zip") { throw "Expected a directory or a ZIP file." }
        $type = $asm.GetType("Xiaosiyou.SkinEditorArchive", $true)
    }
    $doc = $type.GetMethod("Open").Invoke($null, @($PackPath))
    $props = $doc.GetType()
    $result = [ordered]@{
        valid = $true
        kind = $props.GetProperty("Kind").GetValue($doc, $null)
        characterId = $props.GetProperty("CharacterId").GetValue($doc, $null)
        outfitId = $props.GetProperty("OutfitId").GetValue($doc, $null)
        name = $props.GetProperty("Name").GetValue($doc, $null)
        version = $props.GetProperty("Version").GetValue($doc, $null)
        customActions = @($props.GetProperty("Actions").GetValue($doc, $null) | ForEach-Object { $_.GetType().GetProperty("id").GetValue($_, $null) })
    }
    $result | ConvertTo-Json -Depth 4
    exit 0
} catch {
    [ordered]@{valid=$false; error=$_.Exception.GetBaseException().Message} | ConvertTo-Json -Depth 3
    exit 1
}
