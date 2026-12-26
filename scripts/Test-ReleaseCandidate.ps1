# One final developer validation workflow. Does not launch the game or publish a release.
[CmdletBinding()]
param(
    [ValidateSet('Start','Finish')][string]$Action='Start',
    [ValidatePattern('^runtime-trial-[0-9]{3,6}$')][string]$SessionName='runtime-trial-012',
    [string]$GameDirectory='C:\Program Files (x86)\Steam\steamapps\common\Sandcastle',
    [string]$PriorStage,
    [string]$PriorTrial,
    [string]$LoaderZip,
    [string]$SaveDirectory="$env:USERPROFILE\AppData\LocalLow\BubblebirdStudio\Sandcastle",
    [string]$BackupParent="$env:USERPROFILE\Documents\Sandcastle-Save-Backups"
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'RuntimePreparation.Paths.ps1')
function Invoke-SCMMCandidateCli {
    & dotnet run --project src/SCMM.Cli -c Release --no-build -- @args
    if ($LASTEXITCODE -ne 0) { throw "SCMM failed: $($args[0])" }
}
function Run-Script([string]$Name,[string[]]$Arguments) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot $Name) @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Name failed; do not continue or launch." }
}
function Assert-Closed {
    if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
}
function Compare-Saves([string]$Before,[string]$After) {
    Invoke-SCMMCandidateCli save-verify "$Before"
    Invoke-SCMMCandidateCli save-verify "$After"
    $a=Get-Content -LiteralPath (Join-Path $Before 'scmm-save.json') -Raw | ConvertFrom-Json
    $b=Get-Content -LiteralPath (Join-Path $After 'scmm-save.json') -Raw | ConvertFrom-Json
    $af=@($a.files | Where-Object {$_.path -cnotin @('Player.log','Player-prev.log')} | ForEach-Object {"$($_.path)|$($_.sha256)|$($_.bytes)"} | Sort-Object -CaseSensitive)
    $bf=@($b.files | Where-Object {$_.path -cnotin @('Player.log','Player-prev.log')} | ForEach-Object {"$($_.path)|$($_.sha256)|$($_.bytes)"} | Sort-Object -CaseSensitive)
    if (($af -join "`n") -cne ($bf -join "`n") -or
        ((@($a.directories | Sort-Object -CaseSensitive)) -join "`n") -cne ((@($b.directories | Sort-Object -CaseSensitive)) -join "`n")) {
        throw "Non-log saves changed; both snapshots retained. Do not overwrite either: $Before ; $After"
    }
    Write-Host 'NON-LOG SAVE DATA VERIFIED' -ForegroundColor Green
}
Assert-Closed
Push-Location $root
try {
    $local=Join-Path $root 'local'
    Check-LocalParent $local
    $receipt=Join-Path $local ($SessionName+'-plan.json')
    if ($Action -eq 'Finish') {
        $plan=Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json
        if ($plan.SessionName -cne $SessionName) { throw 'Trial receipt mismatch.' }
        Run-Script 'Invoke-UiTrial.ps1' @('-Action','Finish','-SessionName',$SessionName,'-Preparation',$plan.Preparation,'-Vault',$plan.Vault,'-ReleaseRuntime','-GameDirectory',$plan.GameDirectory,'-SaveDirectory',$plan.SaveDirectory,'-BackupParent',$plan.BackupParent)
        Invoke-SCMMCandidateCli managed-deactivate
        $release=Join-Path $local ('release-candidate-'+[guid]::NewGuid().ToString('N'))
        Run-Script 'New-ReleaseCandidate.ps1' @('-Preparation',$plan.Preparation,'-Destination',$release)
        Write-Host "COMBINED RELEASE CANDIDATE: $release" -ForegroundColor Green
        return
    }

    if (Test-Path -LiteralPath $receipt) { throw 'This session already has a receipt. Finish or choose a new SessionName.' }
    if (!$PriorStage -or !$PriorTrial -or !$LoaderZip) { throw 'Provide PriorStage, PriorTrial and LoaderZip from the earlier reviewed loader test.' }
    Run-Script 'Verify-Development.ps1' @()
    $GameDirectory=(Get-Item -LiteralPath $GameDirectory).FullName
    $active=@(Get-ChildItem -LiteralPath $local -Directory | ForEach-Object {
        $dir=$_.FullName
        $path=Join-Path $dir 'trial.json'
        if (Test-Path -LiteralPath $path) {
            $j=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
            if ($j.Game -ieq $GameDirectory) {
                $roots=@($j.Roots | Where-Object {
                    (Test-Path -LiteralPath (Join-Path $GameDirectory $_)) -and
                    !(Test-Path -LiteralPath (Join-Path "$dir\payload" $_)) -and
                    !(Test-Path -LiteralPath (Join-Path "$dir\quarantine" $_))
                })
                if ($roots.Count -gt 0) { [PSCustomObject]@{ Directory=$dir; Name=(Split-Path $dir -Leaf); ActiveRoots=$roots } }
            }
        }
    })
    if ($active.Count -gt 1) { $active | Format-List; throw 'Ambiguous active trials. Inspect manually.' }
    if ($active.Count -eq 1) {
        $old=$active[0]
        $old | Format-List
        $baseline=Join-Path $BackupParent ('scmm-save-'+$old.Name)
        if (!(Test-Path -LiteralPath $baseline)) { throw "No matching previous save backup: $baseline. Inspect before recovery." }
        Invoke-SCMMCandidateCli save-verify "$baseline"
        $confirm=Read-Host "Quarantine the identified previous trial $($old.Name)? Type RECOVER"
        if ($confirm -cne 'RECOVER') { throw 'Recovery cancelled.' }
        Invoke-SCMMCandidateCli trial-recover "$($old.Directory)"
        $after=Join-Path $BackupParent ('scmm-save-after-'+$old.Name+'-'+[guid]::NewGuid().ToString('N'))
        Invoke-SCMMCandidateCli save-backup "$SaveDirectory" "$after"
        Compare-Saves "$baseline" "$after"
    }
    # Avoid building or staging while an unrelated loader occupies the installation.
    foreach($name in @('BepInEx','winhttp.dll','doorstop_config.ini','dotnet','.doorstop_version','changelog.txt')) {
        if(Test-Path -LiteralPath (Join-Path $GameDirectory $name)) { throw "Unresolved loader or original-file collision: $name. Do not delete it." }
    }
    $baseline=Join-Path $BackupParent ('scmm-save-before-'+$SessionName+'-'+[guid]::NewGuid().ToString('N'))
    Invoke-SCMMCandidateCli save-backup "$SaveDirectory" "$baseline"

    $before=@(Get-ChildItem $local -Directory -Filter 'managed-exercise-*' | ForEach-Object FullName)
    Run-Script 'Exercise-ManagedMods.ps1' @('-PrepareOnly')
    $new=@(Get-ChildItem $local -Directory -Filter 'managed-exercise-*' | Where-Object {$_.FullName -notin $before})
    if ($new.Count -ne 1) { throw 'Cannot identify original sample vault.' }
    $vault=Join-Path $new[0].FullName 'vault'
    $review=(Invoke-SCMMCandidateCli managed-review "$vault" 27471280 | Out-String | ConvertFrom-Json)
    $review | ConvertTo-Json -Depth 10
    $confirm=Read-Host 'Approve only these two original sample DLLs, replacing the published demo view? Type APPROVE'
    if ($confirm -cne 'APPROVE') { throw 'Runtime approval cancelled.' }
    Invoke-SCMMCandidateCli managed-activate "$vault" 27471280 "$($review.ReviewSha256)" --confirm-trusted-code

    $before=@(Get-ChildItem $local -Directory -Filter 'runtime-candidate-preparation-*' | ForEach-Object FullName)
    Run-Script 'Prepare-UiPreview.ps1' @('-GameDirectory',$GameDirectory,'-PriorStage',$PriorStage,'-PriorTrial',$PriorTrial,'-LoaderZip',$LoaderZip,'-ReleaseRuntime')
    $new=@(Get-ChildItem $local -Directory -Filter 'runtime-candidate-preparation-*' | Where-Object {$_.FullName -notin $before})
    if ($new.Count -ne 1) { throw 'Cannot identify runtime stage.' }
    $prep=$new[0].FullName
    [ordered]@{ SessionName=$SessionName; Preparation=$prep; Vault=$vault; GameDirectory=$GameDirectory; SaveDirectory=$SaveDirectory; BackupParent=$BackupParent } |
        ConvertTo-Json | Set-Content -LiteralPath $receipt -Encoding UTF8
    Run-Script 'Invoke-UiTrial.ps1' @('-Action','Start','-SessionName',$SessionName,'-Preparation',$prep,'-Vault',$vault,'-BaselineSnapshot',$baseline,'-ReleaseRuntime','-GameDirectory',$GameDirectory,'-SaveDirectory',$SaveDirectory,'-BackupParent',$BackupParent)
    Write-Host 'Launch Steam title screen, open F9 and confirm running mods. Press F2 to stop, then close normally.' -ForegroundColor Green
    Write-Host "Next: powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-ReleaseCandidate.ps1 -Action Finish -SessionName $SessionName"
} finally { Pop-Location }
