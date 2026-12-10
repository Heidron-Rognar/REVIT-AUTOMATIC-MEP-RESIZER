<#
.SYNOPSIS
    Installs or updates the MEP Resizer add-in for Revit.

.DESCRIPTION
    Reads the latest release of the repository on GitHub, shows what is installed and
    asks whether to update. Answering y downloads the package for each Revit version
    and copies it into %APPDATA%\Autodesk\Revit\Addins\<version>.

    The first run installs the add-in for the Revit versions found on this computer.
    Close Revit before updating: its files cannot be replaced while it is running.

.PARAMETER Yes
    Do not ask; install or update without prompting.

.PARAMETER Versions
    Revit versions to install or update, for example -Versions 2024, 2026. By default
    the versions that already have the add-in; if there is none, the Revit versions
    installed on this computer.

.PARAMETER Repository
    GitHub repository, as owner/name.

.PARAMETER Token
    Access token. Needed only for a private repository.

.PARAMETER AddinsRoot
    Folder that holds the per-version add-in folders.
    Defaults to %APPDATA%\Autodesk\Revit\Addins.

.PARAMETER ApiUrl
    Base address of the GitHub API. Defaults to https://api.github.com.

.EXAMPLE
    .\update.cmd
    .\update.cmd -Yes
    .\update.cmd -Versions 2026
#>
[CmdletBinding()]
param(
    [switch] $Yes,
    [string[]] $Versions,
    [string] $Repository = 'Heidron-Rognar/REVIT-AUTOMATIC-MEP-RESIZER',
    [string] $Token,
    [string] $AddinsRoot,
    [string] $ApiUrl = 'https://api.github.com',

    # Set by an older updater that hands over to this one.
    [string] $ReplaceUpdaterIn
)

# Version of this script; the release holds it as MepResizerUpdate-v<version>.zip.
$UpdaterVersion = 1
$SupportedVersions = @('2022', '2023', '2024', '2025', '2026', '2027')

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Get-Headers {
    $headers = @{ 'User-Agent' = 'MepResizerUpdate' }
    if ($Token) { $headers['Authorization'] = "Bearer $Token" }
    return $headers
}

function Invoke-Download {
    param([string] $Uri, [string] $Path, [string] $Accept)

    $headers = Get-Headers
    if ($Accept) { $headers['Accept'] = $Accept }

    if ($PSVersionTable.PSVersion.Major -lt 6) {
        Invoke-WebRequest -Uri $Uri -Headers $headers -OutFile $Path -UseBasicParsing
    }
    else {
        Invoke-WebRequest -Uri $Uri -Headers $headers -OutFile $Path
    }
}

function Expand-Package {
    param([string] $Zip, [string] $Destination)

    if (Test-Path $Destination) { Remove-Item -Path $Destination -Recurse -Force }

    # Expand-Archive fails on some Windows PowerShell 5.1 installations
    # ("Cannot find an overload for ExtractToDirectory"), so unpack with .NET directly.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($Zip, $Destination)
}

function Get-AssetUri {
    param($Asset)

    if ($Token) { return $Asset.url }
    return $Asset.browser_download_url
}

function Get-RevitVersionsOnThisComputer {
    $found = @()
    $roots = @()

    if ($env:ProgramW6432) { $roots += (Join-Path $env:ProgramW6432 'Autodesk') }
    if ($env:ProgramFiles) { $roots += (Join-Path $env:ProgramFiles 'Autodesk') }
    if ($env:LOCALAPPDATA) { $roots += (Join-Path $env:LOCALAPPDATA 'Autodesk\Revit') }

    foreach ($root in $roots) {
        if (-not (Test-Path $root)) { continue }

        foreach ($folder in (Get-ChildItem -Path $root -Directory -ErrorAction SilentlyContinue)) {
            if ($folder.Name -match '^(?:Autodesk )?Revit (\d{4})$') { $found += $Matches[1] }
        }
    }

    return @($found | Where-Object { $SupportedVersions -contains $_ } | Sort-Object -Unique)
}

function Get-InstalledVersion {
    param([string] $Folder)

    $file = Join-Path $Folder 'MepResizer.version.txt'
    if (-not (Test-Path $file)) { return '' }

    $text = Get-Content -Path $file -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $text) { return '' }
    return "$text".Trim()
}

function Install-Package {
    param([string] $Tag, [string] $Version, $Assets, $Plan)

    $running = @(Get-Process -Name 'Revit' -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) { throw 'Revit is running. Close Revit and start the update again.' }

    $temp = Join-Path ([System.IO.Path]::GetTempPath()) ('MepResizerUpdate-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temp | Out-Null

    $done = @()

    try {
        foreach ($item in $Plan) {
            $asset = $Assets | Where-Object { $_.name -ieq "MepResizer-R$($item.Version).zip" } | Select-Object -First 1
            if (-not $asset) {
                Write-Host "  Revit $($item.Version): release $Tag has no package for this version; skipped." -ForegroundColor Yellow
                continue
            }

            Write-Host "  Revit $($item.Version): downloading $($asset.name)..."

            $zip = Join-Path $temp $asset.name
            Invoke-Download -Uri (Get-AssetUri $asset) -Path $zip -Accept $null

            $package = Join-Path $temp "R$($item.Version)"
            Expand-Package -Zip $zip -Destination $package

            foreach ($file in 'MepResizer.addin', 'MepResizer.Revit.dll', 'MepResizer.Core.dll', 'MepResizer.version.txt') {
                if (-not (Test-Path (Join-Path $package $file))) {
                    throw "The package $($asset.name) does not contain $file."
                }
            }

            if ($item.Installed) {
                if ($env:LOCALAPPDATA) { $backupRoot = Join-Path $env:LOCALAPPDATA 'MepResizer\backup' }
                else { $backupRoot = Join-Path $temp 'backup' }

                $backup = Join-Path $backupRoot ("R{0}-{1}" -f $item.Version, (Get-Date -Format 'yyyyMMdd-HHmmss'))
                New-Item -ItemType Directory -Path $backup -Force | Out-Null
                Copy-Item -Path (Join-Path $item.Folder 'MepResizer.*') -Destination $backup -Recurse -Force -ErrorAction SilentlyContinue
                if (Test-Path (Join-Path $item.Folder 'Resources')) {
                    Copy-Item -Path (Join-Path $item.Folder 'Resources') -Destination $backup -Recurse -Force
                }
            }

            New-Item -ItemType Directory -Path $item.Folder -Force | Out-Null
            Remove-Item -Path (Join-Path $item.Folder 'MepResizer.*') -Recurse -Force -ErrorAction SilentlyContinue
            if (Test-Path (Join-Path $item.Folder 'Resources')) {
                Remove-Item -Path (Join-Path $item.Folder 'Resources') -Recurse -Force
            }

            Copy-Item -Path (Join-Path $package '*') -Destination $item.Folder -Recurse -Force

            if ((Get-InstalledVersion $item.Folder) -ne $Version) {
                throw "The files for Revit $($item.Version) could not be written to $($item.Folder)."
            }

            $done += $item.Version
        }
    }
    finally {
        Remove-Item -Path $temp -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host ''
    if ($done.Count -gt 0) {
        Write-Host ("MEP Resizer {0} is installed for Revit {1}." -f $Version, ($done -join ', ')) -ForegroundColor Green
        Write-Host 'Start Revit to use it.'
    }
    else {
        Write-Host 'Nothing was installed.' -ForegroundColor Yellow
    }

    return ($done.Count -gt 0)
}

function Invoke-Update {
    param([string] $Tag, [string] $Version, $Assets)

    # ---- what to install or update -------------------------------------------
    $folders = @()
    if (Test-Path $AddinsRoot) {
        $folders = @(Get-ChildItem -Path $AddinsRoot -Directory -ErrorAction SilentlyContinue |
            Where-Object { $SupportedVersions -contains $_.Name })
    }

    if ($Versions) {
        # "2024,2026" and "2024, 2026" are accepted as well as -Versions 2024 2026.
        $targets = @($Versions | ForEach-Object { "$_" -split '[,\s]+' } | Where-Object { $_ })
    }
    else {
        $withAddin = @($folders | Where-Object { Test-Path (Join-Path $_.FullName 'MepResizer.addin') })
        if ($withAddin.Count -gt 0) {
            $targets = @($withAddin | ForEach-Object { $_.Name })
        }
        else {
            $targets = @(Get-RevitVersionsOnThisComputer)
        }
    }

    if ($targets.Count -eq 0) {
        throw 'No Revit version was found on this computer. Run again with the versions to install, for example: update.cmd -Versions 2026'
    }

    $plan = @()
    foreach ($target in $targets) {
        $folder = Join-Path $AddinsRoot $target
        $plan += New-Object PSObject -Property @{
            Version = $target
            Folder = $folder
            Installed = Test-Path (Join-Path $folder 'MepResizer.addin')
            Current = Get-InstalledVersion $folder
        }
    }

    Write-Host ''
    Write-Host "Latest release: $Tag"
    foreach ($item in $plan) {
        if (-not $item.Installed) { $state = 'not installed' }
        elseif ($item.Current) { $state = "version $($item.Current)" }
        else { $state = 'installed, version unknown' }
        Write-Host ("  Revit {0}: {1}" -f $item.Version, $state)
    }

    $outdated = @($plan | Where-Object { -not $_.Installed -or $_.Current -ne $Version })
    if ($outdated.Count -eq 0) {
        Write-Host ''
        Write-Host "MEP Resizer $Version is already installed. Nothing to do." -ForegroundColor Green
        return $true
    }

    if (-not $Yes) {
        Write-Host ''
        $answer = Read-Host 'Update? (y/n)'
        if ($answer -notmatch '^\s*y') {
            Write-Host 'Nothing was changed.'
            return $true
        }
    }

    Write-Host ''
    return (Install-Package -Tag $Tag -Version $Version -Assets $Assets -Plan $outdated)
}

$exitCode = 0

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

    if (-not $AddinsRoot) {
        if (-not $env:APPDATA) { throw 'APPDATA is not set. Pass -AddinsRoot with the Revit add-ins folder.' }
        $AddinsRoot = Join-Path $env:APPDATA 'Autodesk\Revit\Addins'
    }

    Write-Host 'MEP Resizer updater' -ForegroundColor Cyan

    # ---- the latest release ----------------------------------------------------
    $uri = "$ApiUrl/repos/$Repository/releases/latest"
    try {
        $release = Invoke-RestMethod -Uri $uri -Headers (Get-Headers)
    }
    catch {
        throw ("The latest release could not be read from {0}.`n{1}`nCheck the repository name, your internet connection and whether the repository has a release." -f $uri, $_.Exception.Message)
    }

    $tag = [string]$release.tag_name
    if (-not $tag) { throw "The repository $Repository has no release." }

    $version = $tag.TrimStart('v')
    $assets = @($release.assets)

    # ---- a newer updater hands over to it ----------------------------------------
    if (-not $ReplaceUpdaterIn -and $PSScriptRoot) {
        $newest = 0
        $newestName = ''
        foreach ($asset in $assets) {
            if ($asset.name -match '^MepResizerUpdate-v?(\d+)\.zip$') {
                $number = [int]$Matches[1]
                if ($number -gt $newest) { $newest = $number; $newestName = $asset.name }
            }
        }

        if ($newest -gt $UpdaterVersion) {
            $asset = $assets | Where-Object { $_.name -eq $newestName } | Select-Object -First 1
            $temp = Join-Path ([System.IO.Path]::GetTempPath()) ('MepResizerUpdate-' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Path $temp | Out-Null

            try {
                $zip = Join-Path $temp $asset.name
                Invoke-Download -Uri (Get-AssetUri $asset) -Path $zip -Accept 'application/octet-stream'

                $package = Join-Path $temp 'updater'
                Expand-Package -Zip $zip -Destination $package
                $new = Join-Path $package 'MepResizerUpdate.ps1'

                if (Test-Path $new) {
                    Copy-Item -Path $zip -Destination (Join-Path $PSScriptRoot $asset.name) -Force
                    Write-Host "The updater itself is being updated to version $newest." -ForegroundColor Cyan

                    $forward = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $new, '-ReplaceUpdaterIn', $PSScriptRoot)
                    foreach ($key in $PSBoundParameters.Keys) {
                        $value = $PSBoundParameters[$key]
                        if ($value -is [System.Management.Automation.SwitchParameter]) {
                            if ($value.IsPresent) { $forward += "-$key" }
                        }
                        else {
                            $forward += "-$key"
                            foreach ($part in @($value)) { $forward += [string]$part }
                        }
                    }

                    $shell = (Get-Process -Id $PID).Path
                    & $shell @forward
                    exit $LASTEXITCODE
                }
            }
            finally {
                Remove-Item -Path $temp -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }

    # ---- install or update ------------------------------------------------------
    if (-not (Invoke-Update -Tag $tag -Version $version -Assets $assets)) { $exitCode = 1 }
}
catch {
    Write-Host ''
    Write-Host ("Update failed: {0}" -f $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
}

# ---- put this version of the updater in place of the one that started it ----------
if ($ReplaceUpdaterIn) {
    $zipName = "MepResizerUpdate-v$UpdaterVersion.zip"

    try {
        Copy-Item -Path (Join-Path $PSScriptRoot 'MepResizerUpdate.ps1') -Destination (Join-Path $ReplaceUpdaterIn 'MepResizerUpdate.ps1') -Force
        Copy-Item -Path (Join-Path $PSScriptRoot 'update.cmd') -Destination (Join-Path $ReplaceUpdaterIn 'update.cmd') -Force
        Remove-Item -Path (Join-Path $ReplaceUpdaterIn 'MepResizerUpdate-*.zip') -Force -ErrorAction SilentlyContinue
        Write-Host "The updater in $ReplaceUpdaterIn is now version $UpdaterVersion." -ForegroundColor Cyan
    }
    catch {
        Write-Host "The updater in $ReplaceUpdaterIn could not be replaced automatically." -ForegroundColor Yellow
        Write-Host "Extract $zipName (next to the updater) into that folder to finish." -ForegroundColor Yellow
    }
}

exit $exitCode
