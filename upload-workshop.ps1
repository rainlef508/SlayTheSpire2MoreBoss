param(
    [string]$SteamCmdPath = "steamcmd.exe",
    [string]$VdfPath = "$PSScriptRoot\workshop.vdf",
    [string]$SteamUser = ""
)

$ErrorActionPreference = "Stop"

$contentFolder = Join-Path $PSScriptRoot "dist\MoreBakaOptions"
$previewFile = Join-Path $PSScriptRoot "preview.jpg"
$requiredFiles = @(
    (Join-Path $contentFolder "MoreBakaOptions.dll"),
    (Join-Path $contentFolder "MoreBakaOptions.json"),
    (Join-Path $contentFolder "MoreBakaOptions.pck"),
    $previewFile,
    $VdfPath
)

foreach ($path in $requiredFiles) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Required Workshop upload file missing: $path"
    }
}

$previewSize = (Get-Item -LiteralPath $previewFile).Length
if ($previewSize -ge 1MB) {
    throw "Steam Workshop preview image must be under 1 MB: $previewFile"
}

$publishedFileId = "0"
$vdfText = Get-Content -LiteralPath $VdfPath -Raw
$match = [regex]::Match($vdfText, '"publishedfileid"\s+"([^"]*)"')
if ($match.Success -and -not [string]::IsNullOrWhiteSpace($match.Groups[1].Value)) {
    $publishedFileId = $match.Groups[1].Value
}

$stagingRoot = Join-Path $env:TEMP "MoreBakaOptionsWorkshopUpload"
$stagingContent = Join-Path $stagingRoot "content"
$stagingPreview = Join-Path $stagingRoot "preview.jpg"
$stagingVdf = Join-Path $stagingRoot "workshop_upload.vdf"

if (Test-Path -LiteralPath $stagingRoot) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}

New-Item -ItemType Directory -Path $stagingContent -Force | Out-Null
Get-ChildItem -LiteralPath $contentFolder -Force |
    Copy-Item -Destination $stagingContent -Recurse -Force
Copy-Item -LiteralPath $previewFile -Destination $stagingPreview -Force

$stagedFiles = Get-ChildItem -LiteralPath $stagingContent -File -Recurse -Force
if ($stagedFiles.Count -eq 0) {
    throw "Staged Workshop content is empty: $stagingContent"
}

$uploadVdf = @"
"workshopitem"
{
  "appid" "2868840"
  "publishedfileid" "$publishedFileId"
  "contentfolder" "$stagingContent"
  "previewfile" "$stagingPreview"
  "visibility" "0"
  "title" "MoreBakaOptions"
  "description" "Adds extra boss-related gameplay options for Slay the Spire 2. Requires ModConfig."
  "changenote" "Rebuilt for Slay the Spire 2 v0.109.0. Fixes a multiplayer run-start crash caused by the updated RunRngSet Seed API."
}
"@

Set-Content -LiteralPath $stagingVdf -Value $uploadVdf -Encoding ASCII

if ([string]::IsNullOrWhiteSpace($SteamUser)) {
    Write-Host "Files are ready for Steam Workshop upload."
    Write-Host "Staged upload files at: $stagingRoot"
    Write-Host "PublishedFileID: $publishedFileId"
    Write-Host "Run this again with your Steam account name:"
    Write-Host "  .\upload-workshop.cmd -SteamUser YOUR_STEAM_LOGIN"
    Write-Host ""
    Write-Host "If steamcmd.exe is not on PATH, pass its full path:"
    Write-Host "  .\upload-workshop.cmd -SteamCmdPath 'C:\path\to\steamcmd.exe' -SteamUser YOUR_STEAM_LOGIN"
    exit 0
}

& $SteamCmdPath +login $SteamUser +workshop_build_item $stagingVdf +quit
