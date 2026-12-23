# Local, original trusted samples only. Creates a new offline vault; no Steam,
# game assembly, save, network, extracted payload or AppData writes.
[CmdletBinding()]
param([switch]$PrepareOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'RuntimePreparation.Paths.ps1')
function Invoke-Cli {
    & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- @args
    if ($LASTEXITCODE -ne 0) { throw "SCMM command failed: $($args[0])" }
}
if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
Push-Location $root
try {
    & dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'CLI build failed.' }
    & dotnet build examples/managed/SCSE.Example.Managed.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'SDK example build failed.' }
    Check-LocalParent $root
    $local = Join-Path $root 'local'
    if (!(Test-Path -LiteralPath $local)) { New-Item -ItemType Directory -Path $local | Out-Null }
    Check-LocalParent $local
    $work = Join-Path $local ("managed-exercise-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $work | Out-Null
    $vault = Join-Path $work 'vault'
    $dll = Join-Path $root 'examples/managed/bin/Release/netstandard2.1/SCSE.Example.Managed.dll'
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    function Add-ZipText($archive, [string]$name, [string]$value) {
        $entry = $archive.CreateEntry($name)
        $writer = [System.IO.StreamWriter]::new($entry.Open(), [System.Text.UTF8Encoding]::new($false))
        try { $writer.Write($value) } finally { $writer.Dispose() }
    }
    function New-ExamplePackage([string]$id, [string]$entryType, [object[]]$dependencies, [bool]$settings) {
        $path = Join-Path $work ($id + '.zip')
        $manifest = [ordered]@{ schemaVersion = 1; id = $id; name = $id; version = '1.0.0'; apiVersion = '=0.1.0'; gameBuilds = @('27471280'); dependencies = @($dependencies | Where-Object { $null -ne $_ }); conflicts = @() }
        $descriptor = [ordered]@{ schemaVersion = 1; entryType = $entryType }
        $archive = [System.IO.Compression.ZipFile]::Open($path, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            Add-ZipText $archive 'manifest.json' ($manifest | ConvertTo-Json -Depth 6 -Compress)
            Add-ZipText $archive 'payload/scse-plugin.json' ($descriptor | ConvertTo-Json -Compress)
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $dll, 'payload/plugin.dll') | Out-Null
            if ($settings) {
                Add-ZipText $archive 'payload/scmm.settings.json' '{"schemaVersion":1,"settings":[{"key":"greeting","label":"Greeting","kind":"text","default":"Hello from SCSE","maxLength":64}]}'
            }
        } finally { $archive.Dispose() }
        return $path
    }
    $core = New-ExamplePackage -id 'example.managed-core' -entryType 'Sandcastle.Mods.Example.Managed.CorePlugin' -dependencies @() -settings $true
    $ext = New-ExamplePackage -id 'example.managed-extension' -entryType 'Sandcastle.Mods.Example.Managed.ExtensionPlugin' -dependencies @(@{id='example.managed-core';version='*'}) -settings $false
    $coreHash = (Get-FileHash -LiteralPath $core -Algorithm SHA256).Hash
    $extHash = (Get-FileHash -LiteralPath $ext -Algorithm SHA256).Hash
    Invoke-Cli vault-init "$vault"
    Invoke-Cli vault-install "$vault" "$core" "$coreHash"
    Invoke-Cli vault-install "$vault" "$ext" "$extHash"
    Invoke-Cli vault-enable "$vault" "$coreHash" 27471280
    Invoke-Cli vault-enable "$vault" "$extHash" 27471280
    Invoke-Cli vault-set-setting "$vault" "$coreHash" greeting "Hello from a validated SCMM setting"
    $review = (Invoke-Cli managed-review "$vault" 27471280 | Out-String | ConvertFrom-Json)
    $review | ConvertTo-Json -Depth 12
    Write-Host "Offline managed demo vault: $vault"
    if ($PrepareOnly) { return }
    $answer = Read-Host 'Run only the original locally built SCSE samples in the CLI process? Type RUN'
    if ($answer -cne 'RUN') { Write-Host 'Prepared only; no assemblies loaded.'; return }
    if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
    if ($review.ReviewSha256 -notmatch '^[A-F0-9]{64}$') { throw 'Missing review digest.' }
    Invoke-Cli managed-exercise "$vault" 27471280 "$($review.ReviewSha256)" --confirm-trusted-code
    Write-Host 'OFFLINE MANAGED EXERCISE COMPLETE — game runtime disabled.' -ForegroundColor Green
} finally { Pop-Location }
