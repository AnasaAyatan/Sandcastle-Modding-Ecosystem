# Prepare a private trial, verify deployment and verify purge. Never deploys,
# launches, deletes, restores or changes game files or settings on its own.
[CmdletBinding()]
param(
    [ValidateSet('Prepare','Verify','Finish')][string]$Action='Prepare',
    [Parameter(Mandatory=$true)][string]$Session,
    [string]$GameDirectory='C:\Program Files (x86)\Steam\steamapps\common\Sandcastle',
    [string]$SaveDirectory="$env:USERPROFILE\AppData\LocalLow\BubblebirdStudio\Sandcastle",
    [string]$LoaderZip,
    [string]$FrameworkZip,
    [int]$NexusGameId=0
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Split-Path -Parent $PSScriptRoot
$Session=[IO.Path]::GetFullPath($Session)
$GameDirectory=(Get-Item -LiteralPath $GameDirectory).FullName
$SaveDirectory=(Get-Item -LiteralPath $SaveDirectory).FullName
function Assert-GameClosed {
    if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle before continuing.' }
}
function Invoke-ScmmCli {
    & dotnet run --project (Join-Path $root 'src/SCMM.Cli/SCMM.Cli.csproj') -c Release --no-build -- @args
    if ($LASTEXITCODE -ne 0) { throw "SCMM CLI failed: $($args[0])" }
}
function Get-RegularInventory([string]$Directory) {
    $stack=New-Object 'System.Collections.Generic.Stack[string]'
    $stack.Push($Directory)
    while ($stack.Count -gt 0) {
        $current=$stack.Pop()
        foreach($item in Get-ChildItem -LiteralPath $current -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link: $($item.FullName)" }
            if ($item.PSIsContainer) { $stack.Push($item.FullName); continue }
            [PSCustomObject]@{path=$item.FullName.Substring($Directory.Length+1).Replace('\','/')
                sha256=(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash}
        }
    }
}
function Assert-OriginalInventory($records) {
    foreach($record in $records) {
        $p=Join-Path $GameDirectory $record.path
        if (!(Test-Path -LiteralPath $p -PathType Leaf) -or (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -cne $record.sha256) {
            throw "Original game file missing or changed: $($record.path)"
        }
    }
}
function Get-ExpectedDeployment([string]$Package, $inventory) {
    foreach($entry in $inventory.files) {
        $relative=$entry.path
        if ($relative -cin @('changelog.txt','doorstop_license.txt','LICENSE','LICENSE.txt','README.md')) {
            $relative='SCMM-Vortex/Loader-notices/'+$relative
        }
        [PSCustomObject]@{path=$relative;sha256=$entry.sha256}
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead($Package)
    try {
        $prefix='Sandcastle-Modding-Ecosystem/'
        foreach($entry in $zip.Entries) {
            $entryName=$entry.FullName.Replace('\','/')
            if ($entryName.EndsWith('/')) { continue }
            if (!$entryName.StartsWith($prefix,[StringComparison]::Ordinal)) { throw 'Expected original combined release ZIP.' }
            $relative=$entryName.Substring($prefix.Length)
            if ($relative -cin @('Install.ps1','SHA256SUMS.txt')) { continue }
            if ($relative -notmatch '^[A-Za-z0-9._+-]+(/[A-Za-z0-9._+-]+)*$' -or
                ($relative.Split('/') | Where-Object { $_ -eq '.' -or $_ -eq '..' })) { throw 'Invalid release path.' }
            if ($relative.StartsWith('adapter/')) { $relative='BepInEx/plugins/SCSE/'+$relative.Substring(8) }
            else { $relative='SCMM-Vortex/Framework/'+$relative }
            $sha=[Security.Cryptography.SHA256]::Create()
            $stream=$entry.Open()
            try { $hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
            finally { $stream.Dispose(); $sha.Dispose() }
            [PSCustomObject]@{path=$relative;sha256=$hash}
        }
    } finally { $zip.Dispose() }
}
Assert-GameClosed
if ($Action -eq 'Prepare') {
    if (!$LoaderZip -or !$FrameworkZip) { throw 'Provide the original pinned loader ZIP and combined framework ZIP.' }
    if (Test-Path -LiteralPath $Session) { throw 'Select a fresh trial session.' }
    foreach($base in @($GameDirectory,$SaveDirectory)) {
        if ($Session -ieq $base -or $Session.StartsWith($base+'\',[StringComparison]::OrdinalIgnoreCase)) {
            throw 'Keep the trial outside the live installation and saves.'
        }
    }
    foreach($rel in @('BepInEx','dotnet','winhttp.dll','doorstop_config.ini','.doorstop_version','SCMM-Vortex')) {
        if (Test-Path -LiteralPath (Join-Path $GameDirectory $rel)) { throw "Existing loader/framework collision: $rel. Do not mix manual and Vortex deployment." }
    }
    & dotnet build (Join-Path $root 'src/SCMM.Cli/SCMM.Cli.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'CLI build failed.' }
    $result=Invoke-ScmmCli probe-installation "$GameDirectory" (Join-Path $root 'compatibility/builds.json') | Out-String | ConvertFrom-Json
    if ($result.BuildId -ne '27471280' -or !$result.BaselineMatches) { throw 'Game build or fingerprint differs from the verified candidate.' }
    $originals=@(Get-RegularInventory "$GameDirectory")
    if ($originals.Count -eq 0) { throw 'No original game files found.' }
    New-Item -ItemType Directory -Path $Session | Out-Null
    & (Join-Path $PSScriptRoot 'New-VortexExtension.ps1') -LoaderZip "$LoaderZip" -Destination (Join-Path $Session 'extension') -NexusGameId $NexusGameId
    $inventory=Get-Content -Raw -LiteralPath (Join-Path $Session 'extension/game-sandcastle/loader-inventory.json') | ConvertFrom-Json
    $framework=(Get-Item -LiteralPath $FrameworkZip).FullName
    $expected=@(Get-ExpectedDeployment "$framework" $inventory)
    if (@($expected | Group-Object path | Where-Object Count -gt 1).Count -ne 0) { throw 'Deployment file collision.' }
    foreach($record in $expected) {
        if (Test-Path -LiteralPath (Join-Path $GameDirectory $record.path)) { throw "Deployment would collide: $($record.path)" }
    }
    Invoke-ScmmCli save-backup "$SaveDirectory" (Join-Path $Session 'save-before')
    $meta=[ordered]@{schemaVersion=1;game=$GameDirectory;save=$SaveDirectory;originals=$originals;expected=$expected
        frameworkSha256=(Get-FileHash -LiteralPath $framework -Algorithm SHA256).Hash}
    $meta | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 -LiteralPath (Join-Path $Session 'trial.json')
    Assert-OriginalInventory $originals
    Write-Host "VORTEX TRIAL PREPARED: $Session" -ForegroundColor Green
    Write-Host "Framework ZIP: $framework"
    Write-Host "Framework SHA256: $($meta.frameworkSha256)"
    Write-Host 'Install extension in Vortex, then import the original BepInEx and framework ZIPs separately.'
    return
}
$meta=Get-Content -Raw -LiteralPath (Join-Path $Session 'trial.json') | ConvertFrom-Json
if ($meta.schemaVersion -ne 1 -or $meta.game -ine $GameDirectory -or $meta.save -ine $SaveDirectory) { throw 'Incorrect trial directory or game/save path.' }
Assert-OriginalInventory $meta.originals
if ($Action -eq 'Verify') {
    foreach($record in $meta.expected) {
        $p=Join-Path $GameDirectory $record.path
        if (!(Test-Path -LiteralPath $p -PathType Leaf) -or (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -cne $record.sha256) {
            throw "Deployment missing or changed: $($record.path)"
        }
    }
    Invoke-ScmmCli save-verify (Join-Path $Session 'save-before')
    Write-Host 'VORTEX DEPLOYMENT VERIFIED — original game files unchanged.' -ForegroundColor Green
    return
}
# Purge with Vortex first. Generated interop/cache/log files may remain;
# report them without deleting or relocating anything.
foreach($record in $meta.expected) {
    if (Test-Path -LiteralPath (Join-Path $GameDirectory $record.path)) { throw "Purge incomplete: $($record.path)" }
}
$after=Join-Path $Session ('save-after-'+[guid]::NewGuid().ToString('N'))
Invoke-ScmmCli save-verify (Join-Path $Session 'save-before')
Invoke-ScmmCli save-backup "$SaveDirectory" "$after"
$a=Get-Content -LiteralPath (Join-Path $Session 'save-before/scmm-save.json') -Raw | ConvertFrom-Json
$b=Get-Content -LiteralPath (Join-Path $after 'scmm-save.json') -Raw | ConvertFrom-Json
$changes=@(Compare-Object -ReferenceObject @($a.files) -DifferenceObject @($b.files) -Property path,sha256,bytes -CaseSensitive)
if (($changes | Where-Object { $_.path -notin @('Player.log','Player-prev.log') }) -or
    (($a.directories -join "`n") -cne ($b.directories -join "`n"))) {
    $changes | Format-Table
    throw 'Unexpected non-log save changes. Backups retained; do not overwrite saves.'
}
$originalPaths=@($meta.originals | ForEach-Object path)
$residual=@(Get-RegularInventory "$GameDirectory" | Where-Object { $_.path -cnotin $originalPaths })
Write-Host 'VORTEX PURGE VERIFIED — all expected deployed files absent, originals and non-log saves unchanged.' -ForegroundColor Green
if ($residual.Count -gt 0) {
    Write-Warning 'Unmanaged/generated residual files remain; inspect before another clean trial. Nothing was deleted.'
    $residual | Select-Object path | Format-Table
}
