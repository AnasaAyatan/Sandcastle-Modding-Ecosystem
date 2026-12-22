# Read-only game probe and private local build; never installs or launches.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$GameDirectory,
    [Parameter(Mandatory=$true)][string]$PriorStage,
    [Parameter(Mandatory=$true)][string]$PriorTrial,
    [Parameter(Mandatory=$true)][string]$LoaderZip
)
$ErrorActionPreference = 'Stop'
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
    $work = Join-Path $local "ui-preview-preparation-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $work | Out-Null
    $zip = Join-Path $work 'reviewed-loader.zip'
    Copy-Item -LiteralPath $LoaderZip -Destination $zip
    if ((Get-Item -LiteralPath $zip).Length -ne $candidate.Bytes -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $candidate.Sha256) {
        throw 'Reviewed loader archive fingerprint mismatch.'
    }
    $refs = Join-Path $work 'loader-references'
    Expand-Archive -LiteralPath $zip -DestinationPath $refs
    $output = Join-Path $work 'preview-output'
    & dotnet build src/SCSE.BepInEx/SCSE.BepInEx.csproj -c Release --no-incremental --source https://api.nuget.org/v3/index.json -o "$output" "-p:BepInExRoot=$refs" "-p:InteropRoot=$interop" "-p:EnableUiPreview=true"
    if ($LASTEXITCODE -ne 0) { throw 'Actual Unity interop preview compilation failed.' }
    $stage = Join-Path $work 'stage'
    Invoke-Cli @('stage-diagnostics', $zip, $candidate.Sha256, $output, $stage)
    Invoke-Cli @('inspect-stage', $stage)
    Invoke-Cli @('plan-deployment', $stage, $GameDirectory)
    Invoke-Cli @('trial-rehearse-ui-preview', $stage)
    $inventory = Join-Path $work 'installation-inventory.json'
    if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
    Invoke-Cli @('runtime-inventory-capture', $GameDirectory, $catalog, $stage, $inventory)
    Invoke-Cli @('runtime-inventory-compare', $GameDirectory, $catalog, $inventory)
    Write-Host 'SCMM UI PREVIEW PREPARED (NO INSTALL OR LAUNCH)' -ForegroundColor Green
    Write-Host "Stage: $stage"
    Write-Host "Private installation inventory: $inventory"
} finally { Pop-Location }
