#requires -Version 7.0
# Publishes the Conic.Control interface plugin with Native AOT and installs
# it in the VLC 4 runtime's plugins/conic directory, where VLC finds it.
# Prints the installed plugin's path.
[CmdletBinding()]
param(
    [string] $VlcDirectory,
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$productRoot = Split-Path $PSScriptRoot -Parent
if (-not $VlcDirectory) { $VlcDirectory = & (Join-Path $PSScriptRoot 'get-vlc.ps1') }
if (-not $IsWindows) { throw 'The control plugin is installed for Windows only so far.' }

# The AOT linker step looks for Visual Studio with vswhere, which the
# Visual Studio Installer directory holds.
$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path -LiteralPath $installer) -and ($env:PATH -notlike "*$installer*")) { $env:PATH += ";$installer" }

$output = Join-Path $productRoot "artifacts/control/$Configuration"
& dotnet publish (Join-Path $productRoot 'src/Conic.Control/Conic.Control.csproj') -c $Configuration -r win-x64 -o $output --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

$destination = Join-Path $VlcDirectory 'plugins/conic'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $output 'libconic_control_plugin.dll') -Destination $destination -Force
Write-Output (Join-Path $destination 'libconic_control_plugin.dll')
