# Local owner-approved Windows installation. Uses an official loader archive supplied by the user.
[CmdletBinding()]
param(
    [ValidateSet('Install','Recover')][string]$Action='Install',
    [string]$GameDirectory='C:\Program Files (x86)\Steam\steamapps\common\Sandcastle',
    [string]$LoaderZip,
    [string]$AdapterRoot,
    [string]$Session,
    [string]$WorkParent = "$env:USERPROFILE\Documents",
    [string]$SaveDirectory="$env:USERPROFILE\AppData\LocalLow\BubblebirdStudio\Sandcastle"
)
$ErrorActionPreference='Stop'
if ([string]::IsNullOrWhiteSpace($PSScriptRoot)) {
    throw 'Run Install.ps1 as a file from the extracted release. For a Vortex deployment, skip this installer and use Vortex.'
}
$cli=Join-Path $PSScriptRoot 'cli\SCMM.Cli.dll'
if (!(Test-Path -LiteralPath $cli -PathType Leaf)) {
    throw 'Missing cli\SCMM.Cli.dll beside the installer. Extract the full release ZIP and run its Install.ps1 file.'
}
$catalog=Join-Path $PSScriptRoot 'compatibility\builds.json'
function SCMM {
    & dotnet "$cli" @args
    if ($LASTEXITCODE -ne 0) { throw "SCMM failed: $($args[0])" }
}
if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
if ($Action -eq 'Recover') {
    if (!$Session) { throw 'Provide the exact session path printed at installation.' }
    SCMM trial-recover "$Session"
    return
}
# The standalone recovery package carries the same-build adapter hashes but
# not the adapter DLLs. Its installer requires the separately obtained runtime.
$adapterSums=Join-Path $PSScriptRoot 'RUNTIME-ADAPTER-SHA256SUMS.txt'
if (!$AdapterRoot) { $AdapterRoot=Join-Path $PSScriptRoot 'adapter' }
if (Test-Path -LiteralPath $adapterSums -PathType Leaf) {
    if (!(Test-Path -LiteralPath $AdapterRoot -PathType Container)) {
        throw 'Provide the extracted matching runtime adapter folder via -AdapterRoot.'
    }
    $adapterNames=@('SCSE.BepInEx.dll','SCSE.Runtime.dll','SCSE.Sdk.dll')
    $seen=@{}
    foreach ($line in Get-Content -LiteralPath $adapterSums) {
        $record=[regex]::Match($line, '^([A-F0-9]{64})  adapter/(SCSE\.(?:BepInEx|Runtime|Sdk)\.dll)$')
        if (!$record.Success) { throw 'Invalid runtime adapter checksum record.' }
        $hash=$record.Groups[1].Value; $name=$record.Groups[2].Value
        if ($seen.ContainsKey($name)) { throw 'Duplicate runtime adapter checksum record.' }
        $seen[$name]=$true
        $dll=Join-Path $AdapterRoot $name
        if (!(Test-Path -LiteralPath $dll -PathType Leaf) -or
            ((Get-Item -LiteralPath $dll).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -cne $hash) {
            throw "Runtime adapter checksum mismatch: $name"
        }
    }
    if ($seen.Count -ne 3 -or @($adapterNames | Where-Object { !$seen.ContainsKey($_) }).Count) {
        throw 'Incomplete runtime adapter checksum manifest.'
    }
} elseif ($PSBoundParameters.ContainsKey('AdapterRoot')) {
    throw 'Use the combined package adapter or the matching runtime with its standalone recovery tools.'
}
if (!$LoaderZip) { throw 'Provide the reviewed official BepInEx 794 ZIP using -LoaderZip.' }
$loaderHash='0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60'
if ((Get-FileHash -LiteralPath $LoaderZip -Algorithm SHA256).Hash -ne $loaderHash) { throw 'Unsupported loader archive.' }
$approval=Read-Host 'Game closed, Steam Cloud disabled, clean installation and local candidate approved? Type CONFIRM'
if ($approval -cne 'CONFIRM') { throw 'Cancelled.' }
# Recovery needs a private work directory on the same disk as the Steam install.
$WorkParent=(Get-Item -LiteralPath $WorkParent).FullName
if ([IO.Path]::GetPathRoot($WorkParent) -ine [IO.Path]::GetPathRoot($GameDirectory)) { throw 'Choose -WorkParent on the same drive as Sandcastle.' }
$work=Join-Path $WorkParent ("SCMM-private-"+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$stage=Join-Path $work 'stage'
$inventory=Join-Path $work 'installation-inventory.json'
$snapshot=Join-Path $work 'save-backup'
$Session=Join-Path $work 'session'
SCMM stage-diagnostics "$LoaderZip" "$loaderHash" "$AdapterRoot" "$stage"
SCMM trial-rehearse-runtime "$stage"
SCMM plan-deployment "$stage" "$GameDirectory"
SCMM runtime-inventory-capture "$GameDirectory" "$catalog" "$stage" "$inventory"
SCMM save-backup "$SaveDirectory" "$snapshot"
SCMM trial-install-runtime "$GameDirectory" "$catalog" "$stage" "$inventory" "$SaveDirectory" "$snapshot" "$Session" --confirm-reviewed-runtime
Write-Host "RECOVERY SESSION: $Session" -ForegroundColor Cyan
Write-Host "Verified save backup: $snapshot"
Write-Host 'Launch via Steam; F9 opens SCMM. Use manager\SCMM.Desktop.exe to import and approve mods while game is closed.'
