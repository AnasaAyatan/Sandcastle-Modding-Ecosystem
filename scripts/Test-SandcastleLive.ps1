# Windows PowerShell 5.1 and PowerShell 7. Runs independently of a checkout.
[CmdletBinding()]
param(
    [ValidateSet('Guide','Restart','Audit','SelfTest')][string]$Mode='Guide',
    [string]$GameDirectory='C:\Program Files (x86)\Steam\steamapps\common\Sandcastle',
    [string]$SaveDirectory="$env:USERPROFILE\AppData\LocalLow\BubblebirdStudio\Sandcastle",
    [string]$FrameworkZip,
    [ValidateRange(10,600)][int]$StartupSeconds=150
)
$ErrorActionPreference='Stop'
# These hashes pin the published GitHub ZIP and its adapter payload, not a rebuilt candidate.
$releaseHash='028E4BCC552D97315167CD7E03208AD6345BAF828E7587E574BF94ABBC48178B'
$releaseFile='Sandcastle-Modding-Ecosystem-v0.12.0.zip'
$releaseUrl="https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/download/v0.12.0/$releaseFile"
$required=[ordered]@{
    'BepInEx\core\BepInEx.Core.dll'='8C3FF9591881426EB4A271CDD1969EEC5B7E3F29F164EE070FBDDAED18A465AF'
    'BepInEx\core\BepInEx.Unity.IL2CPP.dll'='E46B8D51D34F09317897AD0797302055E193C5FDAD7DD2CAC8710C41C28A76B7'
    'BepInEx\plugins\SCSE\SCSE.BepInEx.dll'='B9DF318AD91636240026376C56FDB02B27A9FFA125B48D8D67CB4E22502C429D'
    'BepInEx\plugins\SCSE\SCSE.Runtime.dll'='707A5D6024321224F7725FFA579A71EB8D6EFC6EA106231A01A7954788F3E494'
    'BepInEx\plugins\SCSE\SCSE.Sdk.dll'='CD3C6A1CD6EFFD5B469B3BA3376F41F9AD634623B6E8C8146EB7CF1479DD1F6D'
}

function Get-ScmmDeployment([string]$Game) {
    foreach ($relative in (@($required.Keys)+@('winhttp.dll','doorstop_config.ini'))) {
        $path=Join-Path $Game $relative
        $state='Missing'
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            if (!$required.Contains($relative)) { $state='Present' }
            elseif ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $required[$relative]) { $state='Match' }
            else { $state='Different' }
        }
        [pscustomobject]@{File=$relative; State=$state}
    }
}

function Get-ScmmTools([string]$Folder) {
    $zip=Join-Path $Folder $releaseFile
    if ($FrameworkZip) { Copy-Item -LiteralPath $FrameworkZip -Destination $zip }
    else { Invoke-WebRequest -Uri $releaseUrl -OutFile $zip -UseBasicParsing -TimeoutSec 120 }
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $releaseHash) { throw 'Wrong release ZIP. Do not use it.' }
    Expand-Archive -LiteralPath $zip -DestinationPath "$Folder\tools"
    $base="$Folder\tools\Sandcastle-Modding-Ecosystem"
    & dotnet "$base\manager\SCMM.Desktop.dll" --self-test | Out-Host
    if ($LASTEXITCODE) { throw 'Desktop startup failed. Check .NET 10 Desktop Runtime x64.' }
    Write-Host '[PASS] v0.12.0 release checksum and desktop self-test'
    return $base
}

function Invoke-ScmmReport {
    $json=& dotnet "$cli" @args
    if ($LASTEXITCODE -ne 0) { throw "SCMM command failed ($($args[0])). Inspect the message above." }
    return (($json -join [Environment]::NewLine) | ConvertFrom-Json)
}

function Assert-ScmmGame {
    $json=& dotnet "$cli" probe-installation $GameDirectory "$package\compatibility\builds.json"
    $code=$LASTEXITCODE
    $probe=($json -join [Environment]::NewLine) | ConvertFrom-Json
    if ($code -ne 0 -or $probe.BuildId -ne '27471280' -or $probe.BaselineMatches -ne $true) {
        throw "Steam build $($probe.BuildId) did not match the observed game files. $($probe.Reason)"
    }
    Write-Host '[PASS] Steam build 27471280 and five observed game files'
}

function New-ScmmSnapshot([string]$Folder) {
    $copy=Invoke-ScmmReport save-backup $SaveDirectory $Folder
    $verified=Invoke-ScmmReport save-verify $Folder
    if (!$copy.SnapshotId -or $copy.SnapshotId -ne $verified.SnapshotId -or $verified.Status -ne 'verified-byte-copy') {
        throw 'Backup verification failed.'
    }
    Write-Host "[PASS] $($verified.FileCount) files verified in $Folder"
    return (Get-Content -LiteralPath "$Folder\scmm-save.json" -Raw -Encoding UTF8 | ConvertFrom-Json)
}

function Compare-ScmmSaves($Before,$After) {
    $old=@{}; $new=@{}
    foreach ($file in $Before.files) { $old[$file.path]=$file.sha256 }
    foreach ($file in $After.files) { $new[$file.path]=$file.sha256 }
    $names=@($old.Keys)+@($new.Keys)
    $changed=@($names | Sort-Object -Unique | Where-Object {
        $_ -notin @('Player.log','Player-prev.log') -and $old[$_] -ne $new[$_]
    })
    [pscustomobject]@{
        ChangedNonLogFiles=$changed.Count
        ProfileChanged=($changed -contains 'Game.profile')
        PreferencesChanged=($changed -contains 'Game.preferences')
        OtherChanges=@($changed | Where-Object { $_ -notin @('Game.profile','Game.preferences') }).Count
        DirectoryChanges=(($Before.directories -join '|') -cne ($After.directories -join '|'))
    }
}

function Read-ScmmLog([string]$Path) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { return '' }
    if ((Get-Item -LiteralPath $Path).Length -gt 16MB) { throw 'Log exceeds 16 MB. Review it locally.' }
    try {
        $stream=[IO.File]::Open($Path,'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        try {
            $reader=[IO.StreamReader]::new($stream)
            try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
    } catch [IO.IOException] { return '' }
}

function Get-ScmmSignals([string]$Text,[int]$ProcessNumber,[datetime]$Started,[string]$PriorRun) {
    $prefix='(?m)^\[Info[ ]*:[ ]*SCSE & SCMM Diagnostics\][ ]*'
    $headers=[regex]::Matches($Text,$prefix+'(\{[^\r\n]*"scse\.diagnostic\.preflight\.v2"[^\r\n]*\})')
    if ($headers.Count -eq 0) { return }
    $header=$headers[$headers.Count-1]
    try {
        $meta=$header.Groups[1].Value | ConvertFrom-Json
        if ($meta.observedUtc -is [datetime]) { $utc=$meta.observedUtc.ToUniversalTime() }
        else { $utc=[datetimeoffset]::Parse($meta.observedUtc).UtcDateTime }
    } catch { return }
    if ($meta.processId -ne $ProcessNumber -or $utc -lt $Started.ToUniversalTime().AddSeconds(-2) -or
        $meta.runId -notmatch '^[a-f0-9]{32}$' -or $meta.runId -eq $PriorRun) { return }
    $identity=($meta.productVersion -eq '0.12.0' -and $meta.buildId -eq '27471280' -and
        $meta.baselineMatches -eq $true -and $meta.processArchitecture -eq 'X64')
    foreach ($relative in $required.Keys) {
        $name=Split-Path $relative -Leaf
        if ($meta.assemblyHashes.$name -ne $required[$relative]) { $identity=$false }
    }
    $run=$Text.Substring($header.Index)
    $events=@([regex]::Matches($run,$prefix+'([^\r\n]+)') | ForEach-Object { $_.Groups[1].Value })
    $startedEvent=$events | Where-Object { $_ -match '^scse\.runtime\.started: ' } | Select-Object -First 1
    $count=$null
    if ($startedEvent -match ' count=(\d+) ') { $count=[int]$Matches[1] }
    if ($events -contains 'scse.runtime.empty') { $count=0 }
    $missing=@('Profiles','Compatibility','Library','NextLaunch' | Where-Object { $events -notcontains "scmm.ui-preview.page: $_" })
    # RefreshView may insert diagnostics between F9 and opened on a fresh profile.
    $navEvents=@($events | Where-Object { $_ -match '^scmm\.ui-preview\.(hotkey: F[0-9]+|opened|closed)$' }) -join '|'
    $f9Open=$navEvents.Contains('scmm.ui-preview.hotkey: F9|scmm.ui-preview.opened')
    $f9Close=$navEvents.Contains('scmm.ui-preview.hotkey: F9|scmm.ui-preview.closed')
    $issues=[regex]::Matches($run,'(?im)^\[(?:Error|Fatal)\s*:|^\[Warning\s*:\s*SCSE & SCMM Diagnostics\].*(?:ui-preview\.(?:failed|blocked|registration-failed|pointer-unavailable|keyboard-unavailable)|launch\.rejected|runtime\.frame-failed)').Count
    $gui=$events -contains 'scmm.ui-preview.gui-callback'
    $signals=[pscustomobject][ordered]@{
        RunId=$meta.runId; IdentityMatches=$identity; GUI=$gui
        F9Open=$f9Open; F9Close=$f9Close; MissingPages=($missing -join ', ')
        NavigationPassed=($identity -and $gui -and $f9Open -and $f9Close -and !$missing.Count -and !$issues)
        StartedPlugins=$count; RuntimeBlockedOrFailed=($run -match 'scse\.runtime\.blocked-or-failed:')
        SelectionSaved=[bool]($events -match '^scmm\.launch\.saved count=')
        StopObserved=($events -contains 'scse.runtime.stopped'); Errors=$issues
    }
    if ($Mode -in @('Restart','SelfTest')) {
        $signals | Add-Member -NotePropertyName Samples -NotePropertyValue (Get-ScmmSampleEvents $events)
    }
    return $signals
}

function Get-ScmmSampleEvents([string[]]$Events) {
    $ids=@()
    $greetings=@()
    $reviews=@()
    $saves=@()
    foreach ($eventLine in $Events) {
        if ($eventLine -cmatch '^scse\.runtime\.mod: ([a-z0-9._-]+) \| start \| complete$') {
            $ids+=$Matches[1]
        } elseif ($eventLine -cmatch '^scse\.runtime\.mod: example\.managed-core \| log:Information \| Configured greeting: (.*)$') {
            # Keep personal setting values out of the summary.
            $greetings+=switch -CaseSensitive ($Matches[1]) {
                'Hello from a validated SCMM setting' { 'Profile' }
                'Hello from SCSE' { 'Default' }
                default { 'Other' }
            }
        } elseif ($eventLine -cmatch '^scse\.runtime\.started: profile=([a-z0-9._-]+) count=[0-9]+ review=([A-F0-9]{64})$') {
            $reviews+="$($Matches[1])/$($Matches[2])"
        } elseif ($eventLine -cmatch '^scmm\.launch\.saved count=([0-9]+)$') {
            $saves+=[int]$Matches[1]
        }
    }
    [pscustomobject]@{ StartedIds=$ids; Greeting=$greetings; Reviews=$reviews; SavedCounts=$saves }
}

function Get-ScmmFixture([string]$Root) {
    $path=Join-Path $Root 'runtime-activation.json'
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw 'No desktop runtime profile is approved.' }
    if ((Get-Item -LiteralPath $path).Length -gt 48MB) { throw 'Oversized approval.' }
    $digest=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    $approved=Get-Content -LiteralPath (Join-Path $Root 'runtime-activation.sha256') -Raw -Encoding ASCII
    if ($digest -cne $approved) { throw 'The desktop approval digest does not match.' }
    $doc=Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
    $core=@($doc.Plugins | Where-Object { $_.Manifest.Id -ceq 'example.managed-core' })
    $ext=@($doc.Plugins | Where-Object { $_.Manifest.Id -ceq 'example.managed-extension' })
    if ($doc.BuildId -ne '27471280' -or $doc.ProductVersion -cne '0.12.0' -or $doc.ReviewSha256 -cnotmatch '^[A-F0-9]{64}$' -or
        $doc.Plugins.Count -ne 2 -or $core.Count -ne 1 -or $ext.Count -ne 1 -or
        $core[0].Settings.greeting -cne 'Hello from a validated SCMM setting') {
        throw 'This test needs the two managed samples and their prepared greeting in a 0.12 desktop approval.'
    }
    $id=[guid]::Parse($doc.ApprovalId)
    $selection=Join-Path $Root ('launch-'+$id.ToString('N')+'.json')
    if ((Get-Item -LiteralPath $selection).Length -gt 2MB) { throw 'Oversized launch selection.' }
    $next=Get-Content -LiteralPath $selection -Raw -Encoding UTF8 | ConvertFrom-Json
    if ([guid]::Parse($next.ApprovalId) -ne $id -or $next.Enabled -isnot [array] -or $next.Settings -isnot [array]) {
        throw 'The launch selection is incomplete or belongs to another approval.'
    }
    $enabled=$next.Enabled
    $settings=$next.Settings
    $state='Other'
    if ($enabled.Count -eq 2 -and $enabled -ccontains $core[0].ArchiveSha256 -and
        $enabled -ccontains $ext[0].ArchiveSha256 -and $settings.Count -eq 0) { $state='BothProfile' }
    if ($enabled.Count -eq 1 -and $enabled[0] -ceq $core[0].ArchiveSha256 -and $settings.Count -eq 1 -and
        $settings[0].Hash -ceq $core[0].ArchiveSha256 -and $settings[0].Key -ceq 'greeting' -and
        $settings[0].Value -ceq 'Hello from SCSE') { $state='CoreDefault' }
    [pscustomobject]@{ Digest=$digest; Review="$($doc.Profile)/$($doc.ReviewSha256)"; State=$state }
}

function Initialize-ScmmFixture {
    try {
        $fixture=Get-ScmmFixture $userRoot
        if ($fixture.State -eq 'BothProfile') { return $fixture }
        throw 'The current next-launch selection differs from the sample baseline.'
    } catch { Write-Host $_.Exception.Message }
    $prepare=Join-Path $PSScriptRoot 'Exercise-ManagedMods.ps1'
    Write-Host 'Use a separate test vault. Approving it on the desktop replaces the active approval, including next-launch overrides.'
    Write-Host 'If you currently use another profile, record its vault, selection and settings first. You can reapprove it and reapply those choices afterward.'
    if (!(Test-Path -LiteralPath $prepare -PathType Leaf)) {
        throw 'Run Restart from the project checkout to prepare the sample vault, or approve an existing sample vault on the desktop first.'
    }
    if ((Read-Host 'Type SAMPLES to build a new test vault, or press Enter to leave your setup as it is') -cne 'SAMPLES') {
        throw 'Paused before the first game launch.'
    }
    Assert-ScmmClosed
    & $prepare -PrepareOnly | Out-Host
    Write-Host 'In SCMM Desktop, probe the game under Compatibility, open the printed demo vault, then choose In-game drafts > Approve runtime profile. Review the two sample DLLs. Close the desktop when finished.'
    Start-Process -FilePath (Join-Path $package 'manager\SCMM.Desktop.exe') -Wait
    Assert-ScmmClosed
    $fixture=Get-ScmmFixture $userRoot
    if ($fixture.State -ne 'BothProfile') { throw 'The approved sample baseline is required before launch.' }
    return $fixture
}

function Assert-ScmmRestartLog($Evidence,$Fixture,[int]$Phase,[string[]]$PriorIds) {
    if (!$Evidence -or !$Evidence.IdentityMatches -or !$Evidence.GUI -or $Evidence.Errors -or
        $Evidence.RuntimeBlockedOrFailed -or $PriorIds -contains $Evidence.RunId) {
        throw "Launch $Phase has missing, repeated or unsuccessful runtime evidence."
    }
    $sample=$Evidence.Samples
    $expectedIds='example.managed-core,example.managed-extension'
    $greeting='Profile'
    if ($Phase -eq 2) { $expectedIds='example.managed-core'; $greeting='Default' }
    if (($sample.StartedIds -join ',') -cne $expectedIds -or $Evidence.StartedPlugins -ne $sample.StartedIds.Count -or
        ($sample.Greeting -join ',') -cne $greeting -or ($sample.Reviews -join ',') -cne $Fixture.Review) {
        throw "Launch $Phase did not start the expected samples with the expected greeting and desktop review."
    }
    $counts=$sample.SavedCounts
    if (($Phase -eq 1 -and (!$counts.Count -or $counts[-1] -ne 1)) -or
        ($Phase -eq 2 -and (!$counts.Count -or $counts[-1] -ne 2)) -or ($Phase -eq 3 -and $counts.Count)) {
        throw "Launch $Phase did not finish with the expected save action."
    }
}

function Start-ScmmRestarts([string]$Folder,$Before,$Fixture) {
    $report=[ordered]@{ Status='Incomplete'; Build='27471280'; Framework='0.12.0'; Launches=@() }
    $reportPath=Join-Path $Folder 'restart-summary.json'
    $ids=@()
    $instructions=@(
        '1 of 3. At the title screen open F9 then F1. Select the core row and click Default for Greeting. Select the extension row and press F10 to turn just the extension OFF. Press F11 twice to save, then quit normally.',
        '2 of 3. Only the core should run. Open F9 then F1. Click Desktop defaults, press F11 twice to save, then quit normally.',
        '3 of 3. Both samples should run again. Check F9 then F6. Leave the selection as shown and quit normally.'
    )
    try {
        foreach ($phase in 1..3) {
            Assert-ScmmClosed
            $current=Get-ScmmFixture $userRoot
            $expected='BothProfile'
            if ($phase -eq 2) { $expected='CoreDefault' }
            if ($current.Digest -cne $Fixture.Digest -or $current.State -cne $expected) {
                throw "Approval or saved selection changed before launch $phase."
            }
            Write-Host $instructions[$phase-1] -ForegroundColor Cyan
            Write-Host 'Stay at the title screen. Keep saved worlds closed.'
            $live=Invoke-ScmmLaunch
            $entry=[ordered]@{ Phase=$phase; Session=$live }
            $report.Launches+=@($entry)
            $after=New-ScmmSnapshot (Join-Path $Folder "after-$phase")
            $entry.SaveChanges=Compare-ScmmSaves $Before $after
            if ($entry.SaveChanges.OtherChanges -or $entry.SaveChanges.DirectoryChanges) {
                throw "World files or other save data changed. Inspect the private before and after-$phase snapshots."
            }
            $current=Get-ScmmFixture $userRoot
            $entry.SavedSelection=$current.State
            $expected='BothProfile'
            if ($phase -eq 1) { $expected='CoreDefault' }
            Assert-ScmmRestartLog $live $Fixture $phase $ids
            if ($current.Digest -cne $Fixture.Digest -or $current.State -cne $expected) {
                throw "The persisted selection or approval after launch $phase did not match."
            }
            $ids+=$live.RunId
            Write-Host "[PASS] Launch $phase runtime, greeting and saved selection"
            $report | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $reportPath -Encoding UTF8
        }
        $null=Invoke-ScmmReport save-verify "$Folder\before"
        $report.Status='Passed'
    } catch {
        $report.Reason=$_.Exception.Message
        Write-Host 'If the test was interrupted after a sample edit, open F9 then F1 on the same sample approval. Click Desktop defaults, press F11 twice and restart.'
        throw
    } finally {
        $report | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $reportPath -Encoding UTF8
        Write-Host "Restart persistence: $($report.Status). Private report: $reportPath"
    }
}

function Watch-ScmmGame([System.Diagnostics.Process]$GameProcess,[string]$OldRun) {
    $start=$GameProcess.StartTime
    $number=$GameProcess.Id
    $last=''
    $logPath=Join-Path $GameDirectory 'BepInEx\LogOutput.log'
    if ($Mode -eq 'Guide') {
        Write-Host 'At the title screen press F9, F7, F8, F6, F1, then F9. Pause briefly between keys.'
        Write-Host 'Keep existing worlds closed. Exit Sandcastle normally when done.'
    }
    $reported=$false
    do {
        $done=$GameProcess.HasExited
        $text=Read-ScmmLog $logPath
        $signals=Get-ScmmSignals $text $number $start $OldRun
        if ($signals) {
            $state=$signals | ConvertTo-Json -Compress
            if ($state -ne $last) {
                Write-Host $state
                $last=$state
                if (!$signals.IdentityMatches -or $signals.Errors) {
                    Write-Warning 'Runtime mismatch or error. Exit normally and inspect the report.'
                }
            }
        } elseif (!$reported -and ((Get-Date)-$start).TotalSeconds -gt 90) {
            Write-Warning 'No matching preflight yet. If startup stalled, exit normally. Do not force-close from this script.'
            $reported=$true
        }
        if (!$done) { Start-Sleep -Milliseconds 950 }
    } until ($done)
    return $signals
}

function Assert-ScmmClosed {
    if (Get-Process -Name Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle before continuing.' }
}

function Invoke-ScmmLaunch {
    $prior=Read-ScmmLog "$GameDirectory\BepInEx\LogOutput.log"
    $oldRun=''
    $ids=[regex]::Matches($prior,'"runId":"([a-f0-9]{32})"')
    if ($ids.Count) { $oldRun=$ids[$ids.Count-1].Groups[1].Value }
    Assert-ScmmGame
    if (Get-ScmmDeployment $GameDirectory | Where-Object { $_.State -in @('Missing','Different') }) { throw 'Deployment changed.' }
    Assert-ScmmClosed
    Start-Process 'steam://rungameid/3216520'
    $deadline=(Get-Date).AddSeconds($StartupSeconds)
    do {
        Start-Sleep -Milliseconds 600
        $found=@(Get-Process Sandcastle -ErrorAction SilentlyContinue)
    } until ($found.Count -or (Get-Date) -gt $deadline)
    if ($found.Count -ne 1) { throw 'Could not identify one Sandcastle process. Check Steam and close the game normally if it starts.' }
    if ($found[0].Path -ne (Get-Item -LiteralPath "$GameDirectory\Sandcastle.exe").FullName) {
        throw 'Steam opened a different Sandcastle installation. Exit normally.'
    }
    try { Watch-ScmmGame $found[0] $oldRun } finally { $found[0].Dispose() }
    Assert-ScmmClosed
}

function Start-ScmmTest {
    if (!(Test-Path -LiteralPath "$GameDirectory\Sandcastle.exe" -PathType Leaf)) { throw 'Sandcastle.exe missing. Specify -GameDirectory.' }
    $deployment=@(Get-ScmmDeployment $GameDirectory)
    $deployment | Format-Table -AutoSize | Out-Host
    $running=@(Get-Process -Name Sandcastle -ErrorAction SilentlyContinue)
    $vortex=Test-Path -LiteralPath "$GameDirectory\SCMM-Vortex\Framework"
    $approval=Test-Path -LiteralPath "$env:LOCALAPPDATA\SandcastleModdingEcosystem\runtime-activation.json"
    Write-Host "Vortex framework folder: $vortex | Game running: $([bool]$running.Count) | Approval file present: $approval"
    if ($Mode -eq 'Audit') { return }
    Assert-ScmmClosed
    $homeFolder=[Environment]::GetFolderPath('MyDocuments')
    if (!$homeFolder) { throw 'Documents folder unavailable.' }
    $folder=Join-Path $homeFolder ("Sandcastle-Save-Backups\test-012-"+[guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $folder | Out-Null
    Write-Host "Private test folder: $folder"
    $package=Get-ScmmTools $folder
    $cli=Join-Path $package 'cli\SCMM.Cli.dll'
    Assert-ScmmGame
    $before=New-ScmmSnapshot "$folder\before"
    if ($deployment | Where-Object { $_.State -in @('Missing','Different') }) {
        Write-Host "Combined framework ZIP: $folder\$releaseFile"
        Write-Host 'For Vortex: close the game, disable the older framework, install the new framework ZIP and deploy.'
        Write-Host 'Keep only the original Unity.IL2CPP-win-x64 BepInEx 794 loader enabled. Stop on file conflicts.'
        Write-Host 'For a manual install use the previous recovery session first. Never mix installers.'
        Write-Host 'Manual installation and upgrade instructions are in the extracted README.md.'
        Invoke-Item -LiteralPath $folder
        $null=Read-Host 'Press Enter after deployment finishes and Vortex is closed, or Ctrl+C to pause'
        Assert-ScmmClosed
        $deployment=@(Get-ScmmDeployment $GameDirectory)
        $deployment | Format-Table -AutoSize | Out-Host
        if ($deployment | Where-Object { $_.State -in @('Missing','Different') }) { throw 'Deployment incomplete. Do not launch.' }
        Assert-ScmmGame
    }

    $extra=@(Get-ChildItem -LiteralPath "$GameDirectory\BepInEx\plugins" -File -Filter 'SCSE.BepInEx.dll' -Recurse |
        Where-Object { $_.FullName -ne (Get-Item -LiteralPath "$GameDirectory\BepInEx\plugins\SCSE\SCSE.BepInEx.dll").FullName })
    if ($extra.Count) { throw 'Duplicate SCSE adapters detected. Resolve the extra deployment before testing.' }
    if ($Mode -eq 'Restart') {
        $userRoot=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'SandcastleModdingEcosystem'
        $fixture=Initialize-ScmmFixture
        Write-Host 'PLAY starts three consecutive title-screen launches. PowerShell checks each exit before starting the next.'
    }
    Write-Host 'Only launch if Steam Cloud is paused, no update is pending and you trust all enabled plugins.'
    Write-Host 'The game may update preferences and profiles. The test never enables mods or restores saves.'
    if ((Read-Host 'Type PLAY to start through Steam, or Enter to finish with the backup only') -cne 'PLAY') { return }
    Assert-ScmmClosed
    $null=Invoke-ScmmReport save-verify "$folder\before"
    $ready=New-ScmmSnapshot "$folder\at-launch"
    $delta=Compare-ScmmSaves $before $ready
    if ($delta.ChangedNonLogFiles -or $delta.DirectoryChanges) { throw 'Saves changed during preparation. Check both snapshots before launch.' }
    if ($Mode -eq 'Restart') {
        Start-ScmmRestarts $folder $before $fixture
        return
    }
    $evidence=Invoke-ScmmLaunch
    $after=New-ScmmSnapshot "$folder\after"
    $null=Invoke-ScmmReport save-verify "$folder\before"
    $difference=Compare-ScmmSaves $before $after
    $summary=[ordered]@{
        Build='27471280'; Framework='0.12.0'; VerifiedBackups=$true
        FreshPreflight=($null -ne $evidence); Session=$evidence; SaveChanges=$difference
    } | ConvertTo-Json -Depth 5
    Set-Content -LiteralPath "$folder\summary.json" -Encoding UTF8 -Value $summary
    Write-Host 'SCMM TEST SUMMARY'
    Write-Host $summary
    if (!$evidence) { Write-Warning 'No fresh log matched this game process. The UI test is inconclusive.' }
    if ($difference.ChangedNonLogFiles -or $difference.DirectoryChanges) { Write-Warning 'Inspect the local snapshots before further testing. Nothing has been restored.' }
    Write-Host "Private snapshots and summary: $folder"
}

function Test-ScmmRestarts([string]$Folder,[string]$Header,[datetime]$Now) {
    $userRoot=Join-Path $Folder 'sample-approval'
    New-Item -ItemType Directory -Path $userRoot | Out-Null
    $approval=[guid]::NewGuid()
    $core='A'*64
    $ext='B'*64
    $review='C'*64
    $plugins=@(
        @{ Manifest=@{ Id='example.managed-core' }; ArchiveSha256=$core; Settings=@{ greeting='Hello from a validated SCMM setting' } },
        @{ Manifest=@{ Id='example.managed-extension' }; ArchiveSha256=$ext; Settings=@{} }
    )
    $activation=Join-Path $userRoot 'runtime-activation.json'
    @{ ApprovalId=$approval; Profile='demo'; BuildId='27471280'; ProductVersion='0.12.0'; ReviewSha256=$review; Plugins=$plugins } |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $activation -Encoding UTF8
    [IO.File]::WriteAllText("$userRoot\runtime-activation.sha256",(Get-FileHash -LiteralPath $activation).Hash)
    $selection=Join-Path $userRoot ('launch-'+$approval.ToString('N')+'.json')
    function Set-TestSelection([bool]$Both) {
        $saved=@{ ApprovalId=$approval; Enabled=@($core); Settings=@() }
        if ($Both) { $saved.Enabled+=@($ext) }
        else { $saved.Settings+=@(@{ Hash=$core; Key='greeting'; Value='Hello from SCSE' }) }
        $saved | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $selection -Encoding UTF8
    }
    Set-TestSelection $true
    $fixture=Get-ScmmFixture $userRoot
    if ($fixture.State -ne 'BothProfile') { throw 'Both-plugin sample fixture failed.' }
    $scripted=[pscustomobject]@{ Calls=0 }
    # Replace only the Steam boundary within this self-test's scope.
    function Invoke-ScmmLaunch {
        $scripted.Calls++
        $n=$scripted.Calls
        $meta=$Header | ConvertFrom-Json
        $meta.runId=[guid]::NewGuid().ToString('N')
        $events=@(($meta | ConvertTo-Json -Compress),'scmm.ui-preview.gui-callback')
        $greeting='Hello from a validated SCMM setting'
        $count=2
        if ($n -eq 2) { $count=1; $greeting='Hello from SCSE' }
        $events+="scse.runtime.mod: example.managed-core | log:Information | Configured greeting: $greeting"
        $events+='scse.runtime.mod: example.managed-core | start | complete'
        if ($count -eq 2) { $events+='scse.runtime.mod: example.managed-extension | start | complete' }
        $events+="scse.runtime.started: profile=demo count=$count review=$review"
        if ($n -eq 1) { $events+='scmm.launch.saved count=1'; Set-TestSelection $false }
        if ($n -eq 2) { $events+='scmm.launch.saved count=2'; Set-TestSelection $true }
        $sampleLog=($events | ForEach-Object { '[Info   :SCSE & SCMM Diagnostics] '+$_ }) -join [Environment]::NewLine
        Get-ScmmSignals $sampleLog 712 $Now ''
    }
    $cycle=Join-Path $Folder 'cycle'
    New-Item -ItemType Directory -Path $cycle | Out-Null
    $initial=New-ScmmSnapshot "$cycle\before"
    Start-ScmmRestarts $cycle $initial $fixture
    $summary=Get-Content -LiteralPath "$cycle\restart-summary.json" -Raw | ConvertFrom-Json
    if ($summary.Status -ne 'Passed' -or $summary.Launches.Count -ne 3) { throw 'Restart cycle incomplete.' }
    $middle=$summary.Launches[1].Session
    foreach ($bad in 'Repeat','Greeting','Mod','Review','Save') {
        $copy=$middle | ConvertTo-Json -Depth 6 | ConvertFrom-Json
        $old=@()
        switch ($bad) {
            'Repeat'  { $old+=@($copy.RunId) }
            'Greeting'{ $copy.Samples.Greeting=@('Profile') }
            'Mod'     { $copy.Samples.StartedIds=@('example.managed-extension') }
            'Review'  { $copy.Samples.Reviews=@('other/'+$review) }
            'Save'    { $copy.Samples.SavedCounts=@() }
        }
        $rejected=$false
        try { Assert-ScmmRestartLog $copy $fixture 2 $old } catch { $rejected=$true }
        if (!$rejected) { throw "Incorrect restart evidence accepted ($bad)." }
    }
    Write-Host '[PASS] Three synthetic launches, persisted approvals, settings and startup evidence'
}

function Test-ScmmWatcher {
    $folder=Join-Path ([IO.Path]::GetTempPath()) ('scmm-watch-'+[guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $folder | Out-Null
    $package=Get-ScmmTools $folder
    $cli=Join-Path $package 'cli\SCMM.Cli.dll'
    $fake=Join-Path $folder 'fixture'
    $SaveDirectory=Join-Path $fake 'BubblebirdStudio\Sandcastle'
    New-Item -ItemType Directory -Path $SaveDirectory | Out-Null
    if (@(Get-ScmmDeployment $fake | Where-Object State -eq 'Missing').Count -ne 7) { throw 'Missing deployment check failed' }
    New-Item -ItemType Directory -Path "$fake\BepInEx\plugins\SCSE" | Out-Null
    Copy-Item "$package\adapter\*.dll" "$fake\BepInEx\plugins\SCSE"
    if (@(Get-ScmmDeployment $fake | Where-Object State -eq 'Match').Count -ne 3) { throw 'Release DLL mismatch' }
    Set-Content "$fake\BepInEx\plugins\SCSE\SCSE.Runtime.dll" 'sample'
    if (@(Get-ScmmDeployment $fake | Where-Object State -eq 'Different').Count -ne 1) { throw 'Unexpected DLL accepted' }
    Set-Content "$SaveDirectory\Game.profile" 'sample'
    $one=New-ScmmSnapshot "$folder\one"
    Set-Content "$SaveDirectory\Player.log" 'log'
    $two=New-ScmmSnapshot "$folder\two"
    if ((Compare-ScmmSaves $one $two).ChangedNonLogFiles) { throw 'Log changes were misclassified' }
    Set-Content "$SaveDirectory\Game.profile" 'changed'
    Set-Content "$SaveDirectory\castle.dat" 'sample'
    $three=New-ScmmSnapshot "$folder\three"
    $d=Compare-ScmmSaves $two $three
    if (!$d.ProfileChanged -or $d.OtherChanges -ne 1) { throw 'Save comparison failed' }

    $hashes=@{}
    foreach ($key in $required.Keys) { $hashes[(Split-Path $key -Leaf)]=$required[$key] }
    $now=[datetime]::UtcNow
    $id=[guid]::NewGuid().ToString('N')
    $line=@{
        eventName='scse.diagnostic.preflight.v2'; observedUtc=$now.ToString('o'); runId=$id; processId=712
        buildId='27471280'; productVersion='0.12.0'; processArchitecture='X64'; baselineMatches=$true; assemblyHashes=$hashes
    } | ConvertTo-Json -Compress
    $prefix='[Info   :SCSE & SCMM Diagnostics] '
    $events=@($line,'scmm.ui-preview.gui-callback','scmm.ui-preview.hotkey: F9',
        'scmm.ui-preview.view-unavailable: FileNotFoundException','scmm.ui-preview.opened',
        'scmm.ui-preview.page: Profiles','scmm.ui-preview.page: Compatibility','scmm.ui-preview.page: Library',
        'scmm.ui-preview.page: NextLaunch','scse.runtime.started: profile=demo count=2 review=sample',
        'scmm.ui-preview.hotkey: F9','scmm.ui-preview.closed')
    $log=Join-Path $folder 'test.log'
    $events | ForEach-Object { $prefix+$_ } | Set-Content -LiteralPath $log -Encoding UTF8
    $raw=Read-ScmmLog $log
    $observed=Get-ScmmSignals $raw 712 $now ''
    if (!$observed.NavigationPassed -or $observed.StartedPlugins -ne 2 -or $observed.SelectionSaved) { throw 'Valid session failed' }
    if (Get-ScmmSignals $raw 712 $now $id) { throw 'Stale run accepted' }
    if (Get-ScmmSignals $raw 999 $now '') { throw 'Stale process accepted' }
    if (Get-ScmmSignals $raw 712 ($now.AddMinutes(1)) '') { throw 'Stale timestamp accepted' }
    if ((Get-ScmmSignals ($raw.Replace('0.12.0','0.11.0')) 712 $now '').NavigationPassed) { throw 'Old framework accepted' }
    if ((Get-ScmmSignals ($raw.Replace('hotkey: F9','hotkey: F6')) 712 $now '').NavigationPassed) { throw 'Mouse-only navigation counted as F9' }
    if ((Get-ScmmSignals ($raw.Replace('NextLaunch','Library')) 712 $now '').NavigationPassed) { throw 'Missing tab accepted' }
    if ((Get-ScmmSignals ($raw+'[Fatal  : BepInEx] sample') 712 $now '').NavigationPassed) { throw 'Fatal log accepted' }
    # Follow a harmless short-lived process to exercise polling and the final
    # log read with a real Windows PID and timestamps, without Steam or a game.
    $GameDirectory=$fake
    $dummy=Start-Process powershell.exe -ArgumentList '-NoProfile -NonInteractive -Command "Start-Sleep -Seconds 2"' -PassThru
    try {
        $liveHeader=$line | ConvertFrom-Json
        $liveHeader.observedUtc=[datetime]::UtcNow.ToString('o')
        $liveHeader.processId=$dummy.Id
        $events[0]=$liveHeader | ConvertTo-Json -Compress
        $events | ForEach-Object { $prefix+$_ } | Set-Content -LiteralPath "$fake\BepInEx\LogOutput.log" -Encoding UTF8
        $polled=Watch-ScmmGame $dummy ''
        if (!$polled.NavigationPassed -or $polled.RunId -ne $id) { throw 'Polling test failed' }
    } finally { $dummy.Dispose() }
    Test-ScmmRestarts $folder $line $now
    Write-Host "[PASS] PowerShell $($PSVersionTable.PSVersion) deployment, snapshots and log checks"
}

if ($Mode -eq 'SelfTest') { Test-ScmmWatcher } else { Start-ScmmTest }
