[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [switch] $NoRestore
)

$ErrorActionPreference = 'Stop'
$productRoot = Split-Path $PSScriptRoot -Parent
$results = Join-Path $productRoot "artifacts/ci/Core/$Configuration"

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed with exit code $LASTEXITCODE" }
}

Push-Location $productRoot
try {
    New-Item -ItemType Directory -Path $results -Force | Out-Null
    $restoreArguments = @()
    if ($NoRestore) { $restoreArguments = @('--no-restore') }

    # The shared core has no dependency on VLC or a graphical session.
    $project = 'Conic.Core.Tests'
    Invoke-Dotnet build "tests/$project/$project.csproj" -c $Configuration @restoreArguments --verbosity minimal
    Invoke-Dotnet test "tests/$project/$project.csproj" -c $Configuration --no-build `
        --logger "trx;LogFileName=$project.trx" --results-directory $results --verbosity minimal
}
finally {
    Pop-Location
}
