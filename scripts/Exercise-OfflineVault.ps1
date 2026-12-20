# Demonstrates offline package operations in a fresh project-local directory.
# Does not modify Steam, the game, save files, or any existing vault.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$demo = Join-Path $root ('local\vault-demo-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $demo | Out-Null
$zipPath = Join-Path $demo 'example-core.zip'
$vault = Join-Path $demo 'vault'
Add-Type -AssemblyName System.IO.Compression
$stream = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew)
try {
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
    try {
        $entry = $zip.CreateEntry('manifest.json')
        $writer = [IO.StreamWriter]::new($entry.Open(), [Text.UTF8Encoding]::new($false))
        try { $writer.Write([IO.File]::ReadAllText((Join-Path $root 'examples\manifests\example.core.json'))) }
        finally { $writer.Dispose() }
        $entry = $zip.CreateEntry('payload/README.txt')
        $writer = [IO.StreamWriter]::new($entry.Open(), [Text.UTF8Encoding]::new($false))
        try { $writer.Write('Offline fixture only. No game code.') }
        finally { $writer.Dispose() }
    } finally { $zip.Dispose() }
} finally { $stream.Dispose() }
$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
function Invoke-Scmm([string[]]$CommandArgs) {
    & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- @CommandArgs
    if ($LASTEXITCODE -ne 0) { throw "SCMM demo failed: $($CommandArgs[0])" }
}
Push-Location $root
try {
    & dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'CLI build failed.' }
    Invoke-Scmm -CommandArgs @('inspect-package', $zipPath, $hash)
    Invoke-Scmm -CommandArgs @('vault-init', $vault)
    Invoke-Scmm -CommandArgs @('vault-install', $vault, $zipPath, $hash)
    Invoke-Scmm -CommandArgs @('vault-enable', $vault, $hash, '27471280')
    Invoke-Scmm -CommandArgs @('vault-disable', $vault, $hash, '27471280')
    Invoke-Scmm -CommandArgs @('vault-uninstall', $vault, $hash)
    Invoke-Scmm -CommandArgs @('vault-rollback', $vault, '27471280')
    Invoke-Scmm -CommandArgs @('vault-list', $vault)
    Write-Host "OFFLINE VAULT DEMO COMPLETE: $demo" -ForegroundColor Green
    Write-Host 'Temporary demo archive and vault are retained under ignored local/ for inspection.'
} finally { Pop-Location }
