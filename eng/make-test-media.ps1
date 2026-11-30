#requires -Version 7.0
# Makes the engine tests' clip with ffmpeg: ten seconds of a test pattern and
# a 440 Hz tone, H.264 and AAC in Matroska. Prints its path.
[CmdletBinding()]
param(
    [string] $OutputPath = 'artifacts/test-media/engine-smoke.mkv'
)

$ErrorActionPreference = 'Stop'
$path = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $path -PathType Leaf) {
    Write-Output $path
    return
}
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw 'ffmpeg is needed to make the test clip.' }
New-Item -ItemType Directory -Path (Split-Path $path -Parent) -Force | Out-Null
& ffmpeg -hide_banner -loglevel error -y `
    -f lavfi -i 'testsrc2=size=640x360:rate=25:duration=10' `
    -f lavfi -i 'sine=frequency=440:sample_rate=48000:duration=10' `
    -c:v libx264 -pix_fmt yuv420p -g 25 -c:a aac -shortest $path
if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed with exit code $LASTEXITCODE." }
Write-Output $path
