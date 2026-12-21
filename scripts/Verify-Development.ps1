# One local development verification command; optionally read-only fingerprint a real game directory.
[CmdletBinding()]
param([string]$GameDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    & dotnet build tests/SCSE.Tests/SCSE.Tests.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Core build failed.' }
    & dotnet run --project tests/SCSE.Tests/SCSE.Tests.csproj -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
    & dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'CLI build failed.' }
    & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- plan 27471280 examples/manifests
    if ($LASTEXITCODE -ne 0) { throw 'Offline example planning failed.' }

    & "$PSScriptRoot/Test-Desktop.ps1"
    if ($GameDirectory) {
        & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- probe-installation "$GameDirectory" compatibility/builds.json
        if ($LASTEXITCODE -ne 0) { throw 'Game observation mismatch or read-only probe failed; do not activate runtime.' }
    }
    Write-Host 'DEVELOPMENT VERIFICATION COMPLETE' -ForegroundColor Green
    & git status
    if ($LASTEXITCODE -ne 0) { throw 'Git status failed.' }
    & git log -1 --oneline
    if ($LASTEXITCODE -ne 0) { throw 'Git log failed.' }
} finally { Pop-Location }
