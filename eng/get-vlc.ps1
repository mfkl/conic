#requires -Version 7.0
# Downloads the pinned VLC 4 nightly for this machine, verifies its SHA-256
# and extracts it to <OutputDirectory>/vlc-<version>-<commit>. Prints the
# directory holding libvlccore (the runtime directory).
#
# Windows x64 only for now: macOS and Linux are pinned in their own phases
# (docs/VLC4_NATIVE_PLAN.md). VideoLAN keeps nightlies for a limited time;
# when the pinned one is gone, pin a newer nightly whose plugin API is still
# vlc.apiVersion (include/vlc_plugin.h, VLC_API_VERSION_STRING).
[CmdletBinding()]
param(
    [string] $OutputDirectory = 'artifacts/dependencies'
)

$ErrorActionPreference = 'Stop'
$pins = (Get-Content (Join-Path $PSScriptRoot 'versions.json') -Raw | ConvertFrom-Json).vlc
$root = [IO.Path]::GetFullPath($OutputDirectory)

if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'A VLC 4 build is pinned for Windows x64 only so far.'
}

$pin = $pins.windows
$destination = Join-Path $root "vlc-$($pins.version)-$($pins.sourceCommit)"
if (Test-Path -LiteralPath (Join-Path $destination 'libvlccore.dll') -PathType Leaf) {
    Write-Output $destination
    return
}
if (Test-Path -LiteralPath $destination) { throw "Incomplete VLC runtime at $destination; delete it and retry." }

New-Item -ItemType Directory -Path $root -Force | Out-Null
$archive = Join-Path $root ([IO.Path]::GetFileName($pin.url))
if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) {
    Invoke-WebRequest -Uri $pin.url -OutFile $archive
}
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
if ($hash -ne $pin.sha256) {
    Remove-Item -LiteralPath $archive -Force
    throw "SHA-256 mismatch for $($pin.url): expected $($pin.sha256), got $hash."
}

$staging = Join-Path $root ('vlc-extract-' + [Guid]::NewGuid().ToString('N'))
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $staging)
    $extracted = Join-Path $staging $pin.directory
    if (-not (Test-Path -LiteralPath (Join-Path $extracted 'libvlccore.dll') -PathType Leaf)) {
        throw "The archive does not contain $($pin.directory)/libvlccore.dll."
    }
    Move-Item -LiteralPath $extracted -Destination $destination
}
finally {
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $archive -Force -ErrorAction SilentlyContinue
}
Write-Output $destination
