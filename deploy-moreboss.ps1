param(
    [string]$Source = "",
    [string]$Destination = "C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2\mods\moreboss"
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($Source)) {
    $Source = Join-Path $PSScriptRoot "dist\moreboss"
}

if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
    throw "Source directory not found: $Source"
}

$requiredFiles = @("moreboss.dll", "moreboss.json", "moreboss.pck")
foreach ($file in $requiredFiles) {
    $path = Join-Path $Source $file
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Required built mod file missing: $path"
    }
}

$destinationParent = Split-Path -Parent $Destination
if (-not (Test-Path -LiteralPath $destinationParent -PathType Container)) {
    New-Item -ItemType Directory -Path $destinationParent | Out-Null
}

if (-not (Test-Path -LiteralPath $Destination -PathType Container)) {
    New-Item -ItemType Directory -Path $Destination | Out-Null
}

Get-ChildItem -LiteralPath $Source -Force |
    Copy-Item -Destination $Destination -Recurse -Force

Write-Host "Deployed moreboss mod:"
Write-Host "  From: $Source"
Write-Host "  To:   $Destination"
