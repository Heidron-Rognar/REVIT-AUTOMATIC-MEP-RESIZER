<#
.SYNOPSIS
    Packs the build of one Revit version into a zip file.

.DESCRIPTION
    The zip holds the files to copy into %APPDATA%\Autodesk\Revit\Addins\<version>:
    MepResizer.Revit.dll, MepResizer.Core.dll, MepResizer.addin, the Resources folder
    and MepResizer.version.txt.

.PARAMETER RevitVersion
    The Revit version to pack (2022 to 2027).

.PARAMETER Version
    Version written to MepResizer.version.txt. A leading "v" is removed.

.PARAMETER OutputDirectory
    Where the zip is written, relative to the repository root. Defaults to "artifacts".

.EXAMPLE
    .\tools\package.ps1 -RevitVersion 2026 -Version 0.1.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $RevitVersion,

    [string] $Version = '0.0.0',

    [string] $OutputDirectory = 'artifacts'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = $Version.TrimStart('v')

# The output folder depends on the configuration and the target framework; find the newest build.
$build = Get-ChildItem -Path (Join-Path $root "src/MepResizer.Revit/bin/R$RevitVersion") -Recurse -Filter 'MepResizer.Revit.dll' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

if (-not $build) { throw "No build was found for Revit $RevitVersion. Build it first." }

$source = $build.Directory.FullName

foreach ($file in 'MepResizer.Core.dll', 'MepResizer.addin', 'Resources/SizePipes32.png', 'Resources/SizeDucts32.png', 'Resources/RuleSets32.png') {
    if (-not (Test-Path (Join-Path $source $file))) { throw "$file is missing from $source." }
}

$stage = Join-Path ([System.IO.Path]::GetTempPath()) ("MepResizer-R{0}-{1}" -f $RevitVersion, [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null

try {
    Copy-Item -Path (Join-Path $source '*') -Destination $stage -Recurse -Force
    Set-Content -Path (Join-Path $stage 'MepResizer.version.txt') -Value $version -Encoding Ascii

    $target = Join-Path $root $OutputDirectory
    New-Item -ItemType Directory -Path $target -Force | Out-Null

    $zip = Join-Path $target "MepResizer-R$RevitVersion.zip"
    if (Test-Path $zip) { Remove-Item $zip }

    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
    Write-Host "Packed $zip (version $version)"
}
finally {
    Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
}
