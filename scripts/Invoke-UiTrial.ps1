# Two-step developer-only UI trial. Never launches the game, applies a draft,
# changes Steam Cloud, restores saves, or deletes previous trial artifacts.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateSet('Start','Finish')][string]$Action,
    [Parameter(Mandatory=$true)][ValidatePattern('^(?:(?:ui|managed)-preview|runtime)-trial-[0-9]{3,6}$')][string]$SessionName,
    [Parameter(Mandatory=$true)][string]$Preparation,
    [Parameter(Mandatory=$true)][string]$Vault,
    [string]$BaselineSnapshot,
    [switch]$ManagedPreview,
    [switch]$ReleaseRuntime,
    [string]$GameDirectory = 'C:\Program Files (x86)\Steam\steamapps\common\Sandcastle',
    [string]$SaveDirectory = "$env:USERPROFILE\AppData\LocalLow\BubblebirdStudio\Sandcastle",
    [string]$BackupParent = "$env:USERPROFILE\Documents\Sandcastle-Save-Backups"
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'RuntimePreparation.Paths.ps1')
function Assert-Closed {
    if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
}
function Invoke-Cli {
    & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- @args
    if ($LASTEXITCODE -ne 0) { throw "SCMM command failed: $($args[0]) (exit $LASTEXITCODE)" }
}
function Compare-Saves([string]$Before, [string]$After) {
    Invoke-Cli save-verify "$Before"
    Invoke-Cli save-verify "$After"
    $a = Get-Content -LiteralPath (Join-Path $Before 'scmm-save.json') -Raw | ConvertFrom-Json
    $b = Get-Content -LiteralPath (Join-Path $After 'scmm-save.json') -Raw | ConvertFrom-Json
    # Compare-Object refuses empty arrays. Project each record to a unique
    # path/hash/size tuple and compare explicit sorted sets including empty sets.
    $af = @($a.files | Where-Object { $_.path -cnotin @('Player.log','Player-prev.log') } |
        ForEach-Object { "$($_.path)|$($_.sha256)|$($_.bytes)" } | Sort-Object -CaseSensitive)
    $bf = @($b.files | Where-Object { $_.path -cnotin @('Player.log','Player-prev.log') } |
        ForEach-Object { "$($_.path)|$($_.sha256)|$($_.bytes)" } | Sort-Object -CaseSensitive)
    $ad = @($a.directories | Sort-Object -CaseSensitive)
    $bd = @($b.directories | Sort-Object -CaseSensitive)
    if (($af -join "`n") -cne ($bf -join "`n") -or ($ad -join "`n") -cne ($bd -join "`n")) {
        throw "Non-log save data or directory structure changed. Both snapshots retained: $Before ; $After"
    }
    Write-Host 'NON-LOG SAVE DATA VERIFIED' -ForegroundColor Green
}
Assert-Closed
if ([bool]$ReleaseRuntime -ne $SessionName.StartsWith('runtime-trial-', [StringComparison]::Ordinal)) { throw 'The session name and ReleaseRuntime mode must match.' }
if ($ReleaseRuntime -and $ManagedPreview) { throw 'Choose one adapter mode.' }
if ([bool]$ManagedPreview -ne $SessionName.StartsWith('managed-preview-trial-', [StringComparison]::Ordinal)) {
    throw 'The session name and ManagedPreview mode must match.'
}
Push-Location $root
try {
    $local = Join-Path $root 'local'
    Check-LocalParent $local
    $Preparation = (Get-Item -LiteralPath $Preparation).FullName
    Check-LocalParent $Preparation
    $stage = Join-Path $Preparation 'stage'
    $inventory = Join-Path $Preparation 'installation-inventory.json'
    $catalog = Join-Path $root 'compatibility/builds.json'
    $session = Join-Path $local $SessionName
    $snapshot = Join-Path $BackupParent ("scmm-save-" + $SessionName)
    $observation = Get-Content -LiteralPath $inventory -Raw | ConvertFrom-Json
    # The inventory's build is verified again by the CLI, never trusted alone.
    $build = [string]$observation.buildId
    if ($build -notmatch '^[1-9][0-9]{0,19}$') { throw 'Cannot identify prepared Steam build.' }

    if ($Action -eq 'Start') {
        if (!$BaselineSnapshot) { throw 'Start requires the previous verified save snapshot.' }
        if ((Test-Path -LiteralPath $session) -or (Test-Path -LiteralPath $snapshot)) {
            throw 'Session or snapshot already exists. Finish the existing trial or choose a new session name.'
        }
        Invoke-Cli runtime-inventory-compare "$GameDirectory" "$catalog" "$inventory"
        Invoke-Cli inspect-stage "$stage"
        Invoke-Cli save-verify "$BaselineSnapshot"
        if ($ReleaseRuntime) {
            Invoke-Cli managed-inspect-activation "$Vault" "$build"
            $answer = Read-Host 'Steam Cloud disabled, no update, approved trusted profile only, title-screen runtime trial? Type CONFIRM'
        } elseif ($ManagedPreview) {
            Invoke-Cli inspect-managed-preview "$stage"
            $answer = Read-Host 'Steam Cloud disabled, no update, original embedded F2 lifecycle / F1 scene observation trial at title screen approved? Type CONFIRM'
        } else {
            $answer = Read-Host 'Steam Cloud disabled, no Steam update, title-screen-only trial approved? Type CONFIRM'
        }
        if ($answer -cne 'CONFIRM') { throw 'Trial cancelled.' }
        Assert-Closed
        Invoke-Cli save-backup "$SaveDirectory" "$snapshot"
        Compare-Saves "$BaselineSnapshot" "$snapshot"
        if (!$ReleaseRuntime) { Invoke-Cli vault-export-ui-view "$Vault" "$build" }
        Assert-Closed
        if ($ReleaseRuntime) {
            Invoke-Cli trial-install-runtime "$GameDirectory" "$catalog" "$stage" "$inventory" "$SaveDirectory" "$snapshot" "$session" --confirm-reviewed-runtime
            Write-Host 'The approved profile starts automatically on the title scene; F9 opens SCMM, F2 stops the session.'
        } elseif ($ManagedPreview) {
            Invoke-Cli trial-install-managed-preview "$GameDirectory" "$catalog" "$stage" "$inventory" "$SaveDirectory" "$snapshot" "$session" --confirm-embedded-samples-only
            Write-Host 'Open with F9. Press F2 once for lifecycle, and F1 once for scene observation if advertised in the panel.'
        } else {
            Invoke-Cli trial-install-ui-preview "$GameDirectory" "$catalog" "$stage" "$inventory" "$SaveDirectory" "$snapshot" "$session" --confirm-ui-preview-only
        }
        Write-Host 'UI TRIAL READY — launch manually and stay at the title screen.' -ForegroundColor Green
        Write-Host "Press F9; F6/F7/F8 pages; F3/F4 row; F10 edit; F11 stage; F5 reset."
        Write-Host "After closing Sandcastle, run this script again with -Action Finish."
    } else {
        # Recovery runs before optional evidence checks; no draft is applied.
        Invoke-Cli trial-recover "$session"
        $after = Join-Path $BackupParent ("scmm-save-post-" + $SessionName + "-" + [guid]::NewGuid().ToString('N'))
        Assert-Closed
        Invoke-Cli save-backup "$SaveDirectory" "$after"
        Compare-Saves "$snapshot" "$after"
        $log = Join-Path $session 'quarantine/BepInEx/LogOutput.log'
        Invoke-Cli verify-runtime-evidence "$stage" "$GameDirectory" "$catalog" "$log"
        if ($ManagedPreview) {
            Invoke-Cli verify-managed-preview-evidence "$stage" "$GameDirectory" "$catalog" "$log"
            $mode = (Invoke-Cli inspect-managed-preview "$stage" | Out-String | ConvertFrom-Json)
            if ($mode.ScenePreviewAvailable) { Invoke-Cli verify-scene-preview-evidence "$stage" "$GameDirectory" "$catalog" "$log" }
        }
        if ((Get-Item -LiteralPath $log).Length -gt 16777216) { throw 'Log exceeds the trial review limit.' }
        Get-Content -LiteralPath $log | Select-String 'scmm.ui-preview|scse.runtime|scse.managed-preview|scse.scene-observation|Chainloader startup complete|Error|Fatal'
        if ($ReleaseRuntime) {
            $lines = @(Get-Content -LiteralPath $log)
            if (!($lines -match 'scse\.runtime\.started:') -or !($lines -match 'scse\.runtime\.stopped') -or
                ($lines -match 'scse\.runtime\.(blocked-or-failed|mod: .*stop-error)')) {
                throw 'Runtime start/stop evidence incomplete or failure reported. Installation has already been recovered.'
            }
            Write-Host 'RUNTIME START/STOP OBSERVED — review listed mod callbacks.' -ForegroundColor Green
        }
        $ids = @(Get-Content -LiteralPath $log | ForEach-Object {
            if ($_ -cmatch 'scmm\.ui-preview\.draft-staged: ([a-f0-9]{32})') { $Matches[1] }
        } | Select-Object -Unique)
        Write-Host "Drafts found: $($ids.Count)"
        foreach ($id in $ids) {
            & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- vault-review-ui-draft "$Vault" "$build" "$id"
            Write-Host "Draft $id review exit code: $LASTEXITCODE"
        }
        Write-Host "Fresh verified save snapshot: $after"
        Write-Host 'UI TRIAL RECOVERED — runtime remains disabled. Review proposals before explicitly applying one.' -ForegroundColor Green
    }
} finally { Pop-Location }
