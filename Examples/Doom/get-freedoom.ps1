<#
.SYNOPSIS
Downloads Freedoom Phase 1 (freedoom1.wad), a free Doom WAD, for Examples/Doom.

.DESCRIPTION
Freedoom (https://freedoom.github.io) is a free, BSD-licensed replacement for the game data of The Ultimate Doom:
four episodes (E1M1-E4M9) in the same WAD format as DOOM1.WAD. The script downloads the official release zip from
GitHub, checks its SHA-256 against the one Freedoom published, and extracts freedoom1.wad to the wad/ folder next to
this script (Examples/Doom/wad/).
Building Doom copies it next to Doom.exe, where WadLocator finds it when there is no DOOM1.WAD. *.wad is gitignored,
so the WAD is never committed.

.EXAMPLE
./Examples/Doom/get-freedoom.ps1

.EXAMPLE
./Examples/Doom/get-freedoom.ps1; ./run-game.ps1 Doom
#>
param(
    [switch] $Force
)

$ErrorActionPreference = 'Stop'

$version = '0.13.0'
$zipUrl = "https://github.com/freedoom/freedoom/releases/download/v$version/freedoom-$version.zip"
# From https://github.com/freedoom/freedoom/releases/download/v0.13.0/freedoom-0.13.0-CHECKSUM (PGP-signed)
$zipSha256 = '3f9b264f3e3ce503b4fb7f6bdcb1f419d93c7b546f4df3e874dd878db9688f59'

$wadFolder = Join-Path $PSScriptRoot 'wad'
$wadPath = Join-Path $wadFolder 'freedoom1.wad'
if ((Test-Path $wadPath) -and -not $Force) {
    Write-Host "Already there: $wadPath (-Force downloads it again)"
    exit 0
}

$zipPath = Join-Path ([System.IO.Path]::GetTempPath()) "freedoom-$version.zip"
try {
    Write-Host "Downloading $zipUrl (24 MB)..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -Uri $zipUrl -OutFile $zipPath -UseBasicParsing

    $actual = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $zipSha256) {
        throw "SHA-256 mismatch for freedoom-$version.zip: expected $zipSha256, got $actual"
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entry = $zip.Entries | Where-Object { $_.Name -eq 'freedoom1.wad' } | Select-Object -First 1
        if (-not $entry) {
            throw "freedoom1.wad is not in freedoom-$version.zip"
        }

        New-Item -ItemType Directory -Force -Path $wadFolder | Out-Null
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $wadPath, $true)
    }
    finally {
        $zip.Dispose()
    }
}
finally {
    Remove-Item -Path $zipPath -Force -ErrorAction SilentlyContinue
}

Write-Host "Saved $wadPath ($((Get-Item $wadPath).Length) bytes)."
Write-Host "Build and run Doom from the repository root: ./run-game.ps1 Doom"
