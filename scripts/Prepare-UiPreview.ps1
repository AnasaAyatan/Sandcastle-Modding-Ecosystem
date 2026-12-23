# Read-only game probe and private local build; never installs or launches.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$GameDirectory,
    [Parameter(Mandatory=$true)][string]$PriorStage,
    [Parameter(Mandatory=$true)][string]$PriorTrial,
    [Parameter(Mandatory=$true)][string]$LoaderZip,
    [switch]$ManagedPreview,
    [switch]$ReleaseRuntime
)
$ErrorActionPreference = 'Stop'
if ($ManagedPreview -and $ReleaseRuntime) { throw 'Choose one adapter mode.' }
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'RuntimePreparation.Paths.ps1')
function Invoke-Cli([string[]]$Command) {
    & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- @Command
    if ($LASTEXITCODE -ne 0) { throw "CLI failed: $($Command[0])" }
}
if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
$GameDirectory = (Get-Item -LiteralPath $GameDirectory).FullName
$PriorTrial = (Get-Item -LiteralPath $PriorTrial).FullName
$PriorStage = (Get-Item -LiteralPath $PriorStage).FullName
$LoaderZip = (Get-Item -LiteralPath $LoaderZip).FullName
$interop = Join-Path $PriorTrial 'quarantine/BepInEx/interop'
$log = Join-Path $PriorTrial 'quarantine/BepInEx/LogOutput.log'
Check-LocalParent $root
Check-LocalParent $PriorTrial
Check-LocalParent $interop
Check-LocalParent (Split-Path -Parent $LoaderZip)
Push-Location $root
try {
    & dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'CLI compilation failed.' }
    $catalog = Join-Path $root 'compatibility/builds.json'
    Invoke-Cli @('verify-runtime-evidence', $PriorStage, $GameDirectory, $catalog, $log)
    Invoke-Cli @('inspect-menu-owners', $interop)
    $audit = (Invoke-Cli @('inspect-ui-interop', $interop) | Out-String | ConvertFrom-Json)
    $eventApi = $audit.Modules | Where-Object { $_.Module -eq 'UnityEngine.IMGUIModule' } |
        ForEach-Object { $_.Types | Where-Object { $_.Type -eq 'UnityEngine.Event' } }
    $eventApi | ConvertTo-Json -Depth 4
    if (!$eventApi -or !$eventApi.Present -or @($eventApi.MissingMethods).Count -ne 0) {
        throw 'Required local Unity Event metadata is incomplete; preview needs review.'
    }
    $candidate = (Invoke-Cli @('loader-candidate') | Out-String | ConvertFrom-Json)
    if ($candidate.Build -ne 794 -or $candidate.Sha256 -notmatch '^[A-F0-9]{64}$') { throw 'Preview requires reviewed loader 794.' }
    $local = Join-Path $root 'local'
    Check-LocalParent $local
    $prefix = if ($ReleaseRuntime) { 'runtime-candidate-preparation-' } elseif ($ManagedPreview) { 'managed-preview-preparation-' } else { 'ui-preview-preparation-' }
    $work = Join-Path $local ($prefix + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $work | Out-Null
    $zip = Join-Path $work 'reviewed-loader.zip'
    Copy-Item -LiteralPath $LoaderZip -Destination $zip
    if ((Get-Item -LiteralPath $zip).Length -ne $candidate.Bytes -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $candidate.Sha256) {
        throw 'Reviewed loader archive fingerprint mismatch.'
    }
    $refs = Join-Path $work 'loader-references'
    Expand-Archive -LiteralPath $zip -DestinationPath $refs
    $output = Join-Path $work 'preview-output'
    if ($ManagedPreview) {
        & dotnet build examples/managed/SCSE.Example.Managed.csproj -c Release --no-incremental
        if ($LASTEXITCODE -ne 0) { throw 'Original sample build failed.' }
    }
    if ($ManagedPreview -or $ReleaseRuntime) {
        & dotnet build src/SCSE.ManagedHost/SCSE.ManagedHost.csproj -c Release -p:BuildLoaderClr=true --source https://api.nuget.org/v3/index.json
        if ($LASTEXITCODE -ne 0) { throw 'Managed host cannot compile against CLR 6.' }
    }
    $managedFlag = if ($ManagedPreview) { 'true' } else { 'false' }
    $runtimeFlag = if ($ReleaseRuntime) { 'true' } else { 'false' }
    & dotnet build src/SCSE.BepInEx/SCSE.BepInEx.csproj -c Release --no-incremental --source https://api.nuget.org/v3/index.json -o "$output" "-p:BepInExRoot=$refs" "-p:InteropRoot=$interop" "-p:EnableUiPreview=true" "-p:EnableManagedPreview=$managedFlag" "-p:EnableReleaseRuntime=$runtimeFlag"
    if ($LASTEXITCODE -ne 0) { throw 'Actual Unity interop preview compilation failed.' }
    $stage = Join-Path $work 'stage'
    Invoke-Cli @('stage-diagnostics', $zip, $candidate.Sha256, $output, $stage)
    Invoke-Cli @('inspect-stage', $stage)
    Invoke-Cli @('plan-deployment', $stage, $GameDirectory)
    if ($ManagedPreview) {
        $sample = Join-Path $root 'examples/managed/bin/Release/netstandard2.1/SCSE.Example.Managed.dll'
        $observedSample = (Invoke-Cli @('inspect-managed-preview', $stage) | Out-String | ConvertFrom-Json)
        $observedSample | ConvertTo-Json -Depth 4
        if ($observedSample.SampleSha256 -ne (Get-FileHash -LiteralPath $sample -Algorithm SHA256).Hash) { throw 'Embedded sample differs from locally built original.' }
        Invoke-Cli @('trial-rehearse-managed-preview', $stage)
    } elseif ($ReleaseRuntime) {
        Invoke-Cli @('trial-rehearse-runtime', $stage)
    } else {
        Invoke-Cli @('trial-rehearse-ui-preview', $stage)
    }
    $inventory = Join-Path $work 'installation-inventory.json'
    if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
    Invoke-Cli @('runtime-inventory-capture', $GameDirectory, $catalog, $stage, $inventory)
    Invoke-Cli @('runtime-inventory-compare', $GameDirectory, $catalog, $inventory)
    if ($ReleaseRuntime) { Write-Host 'SCSE/SCMM RUNTIME CANDIDATE PREPARED (NO INSTALL OR LAUNCH)' -ForegroundColor Green }
    elseif ($ManagedPreview) { Write-Host 'SCSE EMBEDDED SAMPLE PREVIEW PREPARED (NO INSTALL OR LAUNCH)' -ForegroundColor Green }
    else { Write-Host 'SCMM UI PREVIEW PREPARED (NO INSTALL OR LAUNCH)' -ForegroundColor Green }
    Write-Host "Preparation: $work"
    Write-Host "Stage: $stage"
    Write-Host "Private installation inventory: $inventory"
} finally { Pop-Location }
