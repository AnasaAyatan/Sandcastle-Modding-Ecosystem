# Exercise only a freshly extracted package and throwaway data, never a Steam library.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Work, [ValidateSet('GitHub','Nexus')][string]$Channel)
$ErrorActionPreference = 'Stop'
$folder = Join-Path $Work "verify/$Channel"
$package = Join-Path $folder 'Sandcastle-Modding-Ecosystem'
$cli = Join-Path $package 'cli/SCMM.Cli.dll'
function Invoke-PackageCommand {
    & dotnet "$cli" @args
    if ($LASTEXITCODE) { throw "Failure in $Channel CLI command $($args[0])" }
}
$usage = (Invoke-PackageCommand) -join ' '
$online = $Channel -eq 'GitHub'
if (($usage.Contains('check-updates') -ne $online) -or ($usage.Contains('catalog-fetch') -ne $online) -or !$usage.Contains('catalog-import')) {
    throw 'Incorrect distribution features'
}
Invoke-PackageCommand plan 27471280 examples/manifests
& dotnet "$package/manager/SCMM.Desktop.dll" --self-test
if ($LASTEXITCODE) { throw "$Channel manager startup failed" }
& node tests/vortex/check-package.js $folder
if ($LASTEXITCODE) { throw "$Channel Vortex mapping failed" }
$root = Join-Path $Work "scratch-$Channel"
$source = Join-Path $root 'sample/BubblebirdStudio/Sandcastle'
$backup = Join-Path $root 'backup'
$recovered = Join-Path $root 'recovered'
New-Item -ItemType Directory -Path "$source/worlds/empty" | Out-Null
[IO.File]::WriteAllBytes("$source/worlds/example.dat", [byte[]](0,1,2,128,255))
[IO.File]::WriteAllText("$source/Game.profile", 'synthetic fixture')
Invoke-PackageCommand save-backup $source $backup
Invoke-PackageCommand save-verify $backup
Invoke-PackageCommand save-recover $backup $recovered
foreach ($name in 'worlds/example.dat','Game.profile') {
    if ((Get-FileHash "$source/$name").Hash -ne (Get-FileHash "$recovered/$name").Hash) {
        throw "Save mismatch for $name"
    }
}
if (!(Test-Path "$recovered/worlds/empty" -PathType Container)) { throw 'Lost an empty save directory' }
Write-Host "$Channel packaged save recovery and Vortex mapping passed"
