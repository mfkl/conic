#requires -Version 7.0
# Regenerates eng/win7/exports-x64.txt: every function the Windows SDK 7.1
# import libraries (x64) say a system DLL exports, one "dll<TAB>function"
# per line, the DLL in lower case. The SDK matches Windows 7 RTM; what SP1
# and KB2533623 added is in exports-sp1.txt, kept by hand.
#
# Downloads the SDK's ISO (571 MB) from Microsoft and unpacks its Build
# package with an administrative install (msiexec /a), which installs
# nothing. Needs 7-Zip and Visual Studio's dumpbin.
[CmdletBinding()]
param(
    [string] $WorkDirectory = 'artifacts/win7-sdk'
)

$ErrorActionPreference = 'Stop'
$isoUrl = 'https://download.microsoft.com/download/F/1/0/F10113F5-B750-4969-A255-274341AC6BCE/GRMSDKX_EN_DVD.iso'
$isoSha256 = '9f495e52f33d68125277cbca3565ce57904af7d506758a14691fa6e2479ad65c'
$work = [IO.Path]::GetFullPath($WorkDirectory)
New-Item -ItemType Directory -Path $work -Force | Out-Null

$iso = Join-Path $work 'GRMSDKX_EN_DVD.iso'
if (-not (Test-Path -LiteralPath $iso)) { Invoke-WebRequest -Uri $isoUrl -OutFile $iso }
if ((Get-FileHash -LiteralPath $iso -Algorithm SHA256).Hash.ToLowerInvariant() -ne $isoSha256) { throw "SHA-256 mismatch for $iso." }

$libs = Join-Path $work 'sdk/Program Files/Microsoft SDKs/Windows/v7.1/Lib/x64'
if (-not (Test-Path -LiteralPath $libs)) {
    & 7z x $iso 'Setup\WinSDKBuild_amd64\*' "-o$work\iso" -y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw '7-Zip could not extract the SDK Build package.' }
    $msi = Join-Path $work 'iso\Setup\WinSDKBuild_amd64\WinSDKBuild_amd64.msi'
    $process = Start-Process msiexec.exe -ArgumentList '/a', "`"$msi`"", '/qn', "TARGETDIR=`"$(Join-Path $work 'sdk')`"" -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "msiexec /a failed with exit code $($process.ExitCode)." }
}

$dumpbin = & (Join-Path $PSScriptRoot '..\find-dumpbin.ps1')
$exports = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
foreach ($lib in Get-ChildItem -LiteralPath $libs -Filter *.lib) {
    $dll = $null
    foreach ($line in & $dumpbin /headers $lib.FullName) {
        if ($line -match '^\s+DLL name\s+:\s+(\S+)') { $dll = $Matches[1].ToLowerInvariant() }
        # An export by ordinal (ws2_32's) has no Name line: its symbol is its
        # name, and "#ordinal" is what an import by ordinal matches.
        elseif ($line -match '^\s+Symbol name\s+:\s+(\S+)' -and $dll) { [void]$exports.Add("$dll`t$($Matches[1])") }
        elseif ($line -match '^\s+Ordinal\s+:\s+(\d+)' -and $dll) { [void]$exports.Add("$dll`t#$($Matches[1])"); $dll = $null }
        elseif ($line -match '^\s+Name\s+:\s+(\S+)' -and $dll) { [void]$exports.Add("$dll`t$($Matches[1])"); $dll = $null }
    }
}
$output = Join-Path $PSScriptRoot 'exports-x64.txt'
[IO.File]::WriteAllLines($output, [string[]]@($exports))
"$($exports.Count) exports written to $output"
