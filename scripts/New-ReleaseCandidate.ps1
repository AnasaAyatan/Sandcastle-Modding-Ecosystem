[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Preparation,
    [Parameter(Mandatory=$true)][string]$Destination
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    if (Test-Path -LiteralPath $Destination) { throw 'Choose a new destination directory.' }
    $Destination=[IO.Path]::GetFullPath($Destination)
    $stage=Join-Path $Preparation 'stage'
    & dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'CLI build failed.' }
    & dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-rehearse-runtime "$stage"
    if ($LASTEXITCODE -ne 0) { throw 'Expected verified runtime candidate stage.' }
    $package=Join-Path $Destination 'Sandcastle-Modding-Ecosystem'
    New-Item -ItemType Directory -Path "$packageadapter" -Force | Out-Null
    foreach ($name in @('SCSE.BepInEx.dll','SCSE.Runtime.dll','SCSE.Sdk.dll')) {
        $source=Join-Path "$stagediagnosticBepInExpluginsSCSE" $name
        Copy-Item -LiteralPath $source -Destination "$packageadapter$name"
    }
    & dotnet publish src/SCMM.Desktop -c Release --self-contained false -o "$packagemanager"
    if ($LASTEXITCODE -ne 0) { throw 'Manager publish failed.' }
    & dotnet publish src/SCMM.Cli -c Release --self-contained false -o "$packagecli"
    if ($LASTEXITCODE -ne 0) { throw 'CLI publish failed.' }
    New-Item -ItemType Directory -Path "$packagesdk","$packagecompatibility" | Out-Null
    Copy-Item -LiteralPath "$packageadapterSCSE.Sdk.dll" -Destination "$packagesdkSCSE.Sdk.dll"
    Copy-Item -LiteralPath "$rootcompatibilityuilds.json" -Destination "$packagecompatibilityuilds.json"
    Copy-Item -LiteralPath "$rootdocsRELEASE-CANDIDATE.md" -Destination "$packageREADME.md"
    Copy-Item -LiteralPath "$rootdocsSDK.md","$rootdocsMANAGED-MODS.md" -Destination "$packagesdk"
    Copy-Item -LiteralPath "$rootscriptsInstall-ReleaseCandidate.ps1" -Destination "$packageInstall.ps1"
    Copy-Item -LiteralPath "$rootexamplesmanagedExamplePlugins.cs" -Destination "$packagesdk"
    $files=@(Get-ChildItem -LiteralPath $package -File -Recurse)
    if ($files | Where-Object { $_.Name -like 'Unity*' -or $_.Name -like 'Il2Cpp*' -or $_.Name -like 'BepInEx*' -or $_.Name -eq 'Assembly-CSharp.dll' -or $_.Extension -eq '.zip' }) {
        throw 'Unexpected loader/game dependency in release candidate.'
    }
    $files | ForEach-Object {
        "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)  $($_.FullName.Substring($package.Length+1))"
    } | Set-Content -LiteralPath "$packageSHA256SUMS.txt" -Encoding UTF8
    $archive=Join-Path $Destination 'Sandcastle-Modding-Ecosystem-v0.10.0-candidate.zip'
    Compress-Archive -LiteralPath $package -DestinationPath $archive
    Get-FileHash -LiteralPath $archive -Algorithm SHA256
    Write-Host 'Local release candidate built. Windows runtime verification and publication approval still required.'
} finally { Pop-Location }
