# Build and exercise the actual WinForms controls with synthetic data only.
[CmdletBinding()]
param([switch]$SkipBuild, [string]$PackageRoot, [ValidateSet('GitHub','Nexus')][string]$Channel = 'GitHub')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$id = [guid]::NewGuid().ToString('N')
$testRoot = Join-Path ([IO.Path]::GetTempPath()) "scmm-ui-test-$id"
$reportPath = Join-Path $testRoot 'report.json'
Push-Location $root
try {
    $expected = if ($Channel -eq 'Nexus') { 66 } else { 69 }
    if (!$SkipBuild -and !$PackageRoot) {
        & dotnet build src/SCMM.Desktop/SCMM.Desktop.csproj -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed.' }
    }
    $exe = Join-Path $root 'src/SCMM.Desktop/bin/Release/net10.0-windows/SCMM.Desktop.exe'
    if ($PackageRoot) { $exe = Join-Path $PackageRoot 'manager/SCMM.Desktop.exe' }
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Desktop executable missing.' }
    if (Test-Path -LiteralPath $testRoot) { throw 'Unexpected existing test directory.' }

    $process = Start-Process -FilePath $exe -ArgumentList @('--ui-test', $id) -PassThru
    try {
        if (!$process.WaitForExit(120000)) {
            if (!$process.HasExited) { $process.Kill() }
            throw "Desktop UI test timed out. Test workspace: $testRoot"
        }
        $exitCode = $process.ExitCode
    } finally { $process.Dispose() }
    if (!(Test-Path -LiteralPath $reportPath -PathType Leaf)) {
        throw "Desktop UI test did not produce a report (exit $exitCode). Workspace: $testRoot"
    }

    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    foreach ($check in $report.Checks) {
        if ($check.Passed) { Write-Host "[PASS] $($check.Name)" -ForegroundColor Green }
        else { Write-Host "[FAIL] $($check.Name): $($check.Detail)" -ForegroundColor Red }
    }
    Write-Host "Report: $reportPath"
    if ($exitCode -ne 0 -or $report.Passed -ne $true -or $report.Mode -ne 'synthetic-ui-events' -or
        $report.Checks.Count -ne $expected -or @($report.Checks | Where-Object { !$_.Passed }).Count -ne 0 -or
        $report.RuntimeEnabled -ne $false -or $report.InstallAuthorized -ne $false) {
        throw "Desktop graphical event verification failed (exit $exitCode)."
    }
    Write-Host "SCMM UI RESULT: $expected passed, 0 failed" -ForegroundColor Green
} finally { Pop-Location }
