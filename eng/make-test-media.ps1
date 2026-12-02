#requires -Version 7.0
# Makes the engine tests' clip with ffmpeg: ten seconds of a test pattern,
# H.264 in Matroska, with two AAC tones (440 Hz English, 660 Hz French), an
# English SRT subtitle and two chapters. Prints its path.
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
$subtitle = [IO.Path]::GetTempFileName()
$chapters = [IO.Path]::GetTempFileName()
try {
    Set-Content -LiteralPath $subtitle -Value "1`n00:00:00,000 --> 00:00:10,000`nConic test subtitle`n"
    Set-Content -LiteralPath $chapters -Value ";FFMETADATA1`n[CHAPTER]`nTIMEBASE=1/1000`nSTART=0`nEND=5000`ntitle=Start`n[CHAPTER]`nTIMEBASE=1/1000`nSTART=5000`nEND=10000`ntitle=Middle`n"
    & ffmpeg -hide_banner -loglevel error -y `
        -f lavfi -i 'testsrc2=size=640x360:rate=25:duration=10' `
        -f lavfi -i 'sine=frequency=440:sample_rate=48000:duration=10' `
        -f lavfi -i 'sine=frequency=660:sample_rate=48000:duration=10' `
        -f srt -i $subtitle -f ffmetadata -i $chapters `
        -map 0 -map 1 -map 2 -map 3 -map_chapters 4 `
        -metadata:s:a:0 language=eng -metadata:s:a:1 language=fre -metadata:s:s:0 language=eng `
        -c:v libx264 -pix_fmt yuv420p -g 25 -c:a aac -c:s srt $path
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed with exit code $LASTEXITCODE." }
}
finally { Remove-Item -LiteralPath $subtitle, $chapters -ErrorAction SilentlyContinue }
Write-Output $path
