<#
.SYNOPSIS
    Builds the add-in for the supported Revit versions.

.PARAMETER Versions
    Revit versions to build. Defaults to 2022-2027.

.PARAMETER Configuration
    Debug or Release. The Revit version is appended, for example "Release R2024".

.PARAMETER Deploy
    Also copy each build to %APPDATA%\Autodesk\Revit\Addins\<version>.

.EXAMPLE
    .\build.ps1
    .\build.ps1 -Versions 2025, 2026 -Deploy
#>
[CmdletBinding()]
param(
    [string[]] $Versions = @('2022', '2023', '2024', '2025', '2026', '2027'),
    [string] $Configuration = 'Release',
    [switch] $Deploy
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$solution = Join-Path $root 'MepResizer.sln'

foreach ($version in $Versions) {
    $config = "$Configuration R$version"
    Write-Host "==> $config" -ForegroundColor Cyan

    $arguments = @('build', $solution, '-c', $config)
    if ($Deploy) { $arguments += '-p:CopyToRevitAddins=true' }

    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "The build of $config failed." }

    Write-Host "    Output: src\MepResizer.Revit\bin\R$version\$config"
}
