#requires -Version 7.0
# Publishes Conic for Windows with Native AOT to <OutputDirectory>, checks
# that it imports only what Windows 7 SP1 exports, and prints Conic.exe's
# path. A development build finds VLC 4 under artifacts/dependencies
# (eng/get-vlc.ps1, then eng/publish-control.ps1 for the control plugin).
[CmdletBinding()]
param(
    [string] $OutputDirectory = 'artifacts/windows',
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$productRoot = Split-Path $PSScriptRoot -Parent
if (-not $IsWindows) { throw 'Conic for Windows is published on Windows.' }

# The AOT linker step looks for Visual Studio with vswhere.
$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path -LiteralPath $installer) -and ($env:PATH -notlike "*$installer*")) { $env:PATH += ";$installer" }

$output = [IO.Path]::GetFullPath((Join-Path $productRoot $OutputDirectory))
& dotnet publish (Join-Path $productRoot 'src/Conic.Windows/Conic.Windows.csproj') -c $Configuration -r win-x64 -o $output --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

$exe = Join-Path $output 'Conic.exe'
& (Join-Path $PSScriptRoot 'verify-win7-imports.ps1') $exe
if ($LASTEXITCODE -ne 0) { throw 'Conic.exe imports what Windows 7 lacks.' }
Write-Output $exe
