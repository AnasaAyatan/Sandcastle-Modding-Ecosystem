# Prepare the exact observed loader and diagnostic candidate; never install or launch.
[CmdletBinding(DefaultParameterSetName='Download')]
param(
    [Parameter(Mandatory=$true)][string]$GameDirectory,
    [Parameter(Mandatory=$true,ParameterSetName='Existing')][string]$LoaderZip,
    [Parameter(Mandatory=$true,ParameterSetName='Download')][switch]$DownloadLoader,
    [string]$BackupSaveDirectory,
    [string]$BackupParent
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$hash = '5B63D7D0E92A2448CCD13B738FF95FF1CC1026C6D718555D4DF8E6C824953AC4'
$url = 'https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip'
function Check-Closed {
    if (Get-Process Sandcastle -ErrorAction SilentlyContinue) { throw 'Close Sandcastle first.' }
}
function Check-LocalParent([string]$Path) {
    $dir = Get-Item -LiteralPath $Path -Force
    while ($null -ne $dir) {
        if (!$dir.PSIsContainer -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unsafe preparation directory.' }
        if ($dir.Name -ieq 'steamapps' -or
            ($dir.Name -ieq 'Sandcastle' -and $null -ne $dir.Parent -and $dir.Parent.Name -ieq 'BubblebirdStudio') -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName 'Sandcastle.exe')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName 'UnityPlayer.dll')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName 'scmm-save.json')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName '.scmm-vault')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName '.scmm-lab')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName '.scmm-catalog'))) { throw 'Preparation must be outside protected folders.' }
        $dir = $dir.Parent
    }
}
function Invoke-Cli([string[]]$Command) {
    & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- @Command
    if ($LASTEXITCODE -ne 0) { throw "CLI rejected operation: $($Command[0]). Stop and inspect." }
}
Check-Closed
if ([bool]$BackupSaveDirectory -ne [bool]$BackupParent) { throw 'Specify both backup source and parent, or neither.' }
$GameDirectory = (Get-Item -LiteralPath $GameDirectory).FullName
if ($LoaderZip) { $LoaderZip = (Get-Item -LiteralPath $LoaderZip).FullName }
if ($BackupSaveDirectory) {
    $BackupSaveDirectory = (Get-Item -LiteralPath $BackupSaveDirectory).FullName
    $BackupParent = [IO.Path]::GetFullPath($BackupParent)
    if (!(Test-Path -LiteralPath $BackupParent -PathType Container)) { throw 'Create a dedicated backup parent outside Steam first.' }
    Check-LocalParent $BackupParent
}
Push-Location $root
try {
    Check-LocalParent $root
    $local = Join-Path $root 'local'
    if (!(Test-Path -LiteralPath $local)) { New-Item -ItemType Directory -Path $local | Out-Null }
    Check-LocalParent $local
    $work = Join-Path $local "runtime-preparation-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $work | Out-Null
    & dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'CLI build failed.' }
    $catalog = Join-Path $root 'compatibility/builds.json'
    Invoke-Cli @('probe-installation', $GameDirectory, $catalog)
    $zip = Join-Path $work 'BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip'
    if ($DownloadLoader) {
        Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
    } else {
        Copy-Item -LiteralPath $LoaderZip -Destination $zip
    }
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash -ne $hash) { throw 'Observed loader SHA-256 mismatch; do not extract.' }
    $refs = Join-Path $work 'loader-references'
    Expand-Archive -LiteralPath $zip -DestinationPath $refs
    & dotnet build src/SCSE.BepInEx/SCSE.BepInEx.csproj -c Release --source https://api.nuget.org/v3/index.json "-p:BepInExRoot=$refs"
    if ($LASTEXITCODE -ne 0) { throw 'Actual-loader diagnostic compilation failed.' }
    $stage = Join-Path $work 'stage'
    Invoke-Cli @('stage-diagnostics', $zip, $hash, (Join-Path $root 'src/SCSE.BepInEx/bin/Release/net6.0'), $stage)
    Invoke-Cli @('inspect-stage', $stage)
    Invoke-Cli @('plan-deployment', $stage, $GameDirectory)
    $lab = Join-Path $work 'lab'
    Invoke-Cli @('lab-init', $stage, $lab)
    Invoke-Cli @('lab-install', $lab, $stage, 'loader')
    Invoke-Cli @('lab-install', $lab, $stage, 'diagnostic')
    Invoke-Cli @('lab-recover', $lab)
    Invoke-Cli @('lab-status', $lab)
    $baseline = Join-Path $work 'installation-inventory.json'
    Check-Closed
    Invoke-Cli @('runtime-inventory-capture', $GameDirectory, $catalog, $stage, $baseline)
    Invoke-Cli @('runtime-inventory-compare', $GameDirectory, $catalog, $baseline)
    if ($BackupSaveDirectory) {
        $backup = Join-Path $BackupParent "scmm-save-$([guid]::NewGuid().ToString('N'))"
        Invoke-Cli @('save-backup', $BackupSaveDirectory, $backup)
        Invoke-Cli @('save-verify', $backup)
        Write-Host "Verified save snapshot: $backup"
    }
    Check-Closed
    Write-Host 'RUNTIME DIAGNOSTIC PREPARATION COMPLETE (NO INSTALL OR LAUNCH)' -ForegroundColor Green
    Write-Host "Observed loader SHA-256: $hash"
    Write-Host "Stage: $stage"
    Write-Host "Private installation inventory: $baseline"
    & git status
    if ($LASTEXITCODE -ne 0) { throw 'Git status failed.' }
    & git log -1 --oneline
    if ($LASTEXITCODE -ne 0) { throw 'Git log failed.' }
} finally { Pop-Location }
