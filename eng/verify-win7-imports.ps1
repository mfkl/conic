#requires -Version 7.0
# Checks that every PE file given (or found in the directories given) imports
# only what Windows 7 SP1 with KB2533623 exports, so it can load there.
#
# - A DLL found beside the file is the app's own (libvlccore, a plugin): not checked.
# - api-ms-win-crt-*: the Universal C Runtime, which the app ships beside itself
#   (KB2999226 on Windows 7): allowed.
# - Any other DLL must be in eng/win7/exports-x64.txt or exports-sp1.txt, and
#   so must each function imported from it. Newer functions are loaded with
#   GetProcAddress instead, which this check does not see.
#
# Exits 1 and lists what Windows 7 lacks when anything fails.
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory, Position = 0, ValueFromRemainingArguments)]
    [string[]] $Path,
    # The app's own DLLs that are not beside every file (VLC's, for the plugin).
    [string[]] $AppLibrary = @('libvlccore.dll', 'libvlc.dll'),
    # Windows 7 system DLLs the SDK has no import library for: their
    # functions are not checked (VLC's own builds link msvcrt.dll).
    [string[]] $UncheckedLibrary = @('msvcrt.dll')
)

$ErrorActionPreference = 'Stop'
$known = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$knownDlls = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($list in 'exports-x64.txt', 'exports-sp1.txt') {
    foreach ($line in Get-Content -LiteralPath (Join-Path $PSScriptRoot "win7/$list")) {
        if ($line -match '^\s*(#|$)') { continue }
        [void]$known.Add($line)
        [void]$knownDlls.Add(($line -split "`t")[0])
    }
}

$files = foreach ($item in $Path) {
    if (Test-Path -LiteralPath $item -PathType Container) {
        Get-ChildItem -LiteralPath $item -Recurse -File -Include *.exe, *.dll
    }
    else { Get-Item -LiteralPath $item }
}
if (-not $files) { throw "No .exe or .dll under $($Path -join ', ')." }

$dumpbin = & (Join-Path $PSScriptRoot 'find-dumpbin.ps1')
$failures = [Collections.Generic.List[string]]::new()
foreach ($file in $files) {
    $dll = $null
    foreach ($line in & $dumpbin /imports $file.FullName) {
        # The section summary follows the imports.
        if ($line -match '^\s+Summary\s*$') { break }
        if ($line -match '^\s{4}(\S+\.(dll|exe|drv|sys|cpl|ocx))\s*$') {
            $dll = $Matches[1].ToLowerInvariant()
            if (Test-Path -LiteralPath (Join-Path $file.DirectoryName $dll)) { $dll = $null }
            elseif ($AppLibrary -contains $dll) { $dll = $null }
            elseif ($UncheckedLibrary -contains $dll) { $dll = $null }
            elseif ($dll -like 'api-ms-win-crt-*') { $dll = $null }
            elseif (-not $knownDlls.Contains($dll)) { $failures.Add("$($file.Name): $dll is not a Windows 7 DLL"); $dll = $null }
            continue
        }
        if (-not $dll) { continue }
        if ($line -match '^\s+[0-9A-F]+\s+(\S+)\s*$') {
            if (-not $known.Contains("$dll`t$($Matches[1])")) { $failures.Add("$($file.Name): $dll!$($Matches[1])") }
        }
        elseif ($line -match '^\s+Ordinal\s+(\d+)') {
            if (-not $known.Contains("$dll`t#$($Matches[1])")) { $failures.Add("$($file.Name): $dll ordinal $($Matches[1])") }
        }
    }
}

if ($failures.Count -gt 0) {
    Write-Host "Not in Windows 7 SP1 with KB2533623:"
    $failures | Sort-Object -Unique | ForEach-Object { Write-Host "  $_" }
    exit 1
}
Write-Host "$(@($files).Count) file(s) import only what Windows 7 SP1 exports."
