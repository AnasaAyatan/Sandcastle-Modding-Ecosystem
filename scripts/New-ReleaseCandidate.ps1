[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Preparation,
    [Parameter(Mandatory=$true)][string]$Destination
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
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
    $adapter=Join-Path $package 'adapter'
    $manager=Join-Path $package 'manager'
    $cli=Join-Path $package 'cli'
    $sdk=Join-Path $package 'sdk'
    $compat=Join-Path $package 'compatibility'
    $stagedAdapter=Join-Path $stage 'diagnostic/BepInEx/plugins/SCSE'
    New-Item -ItemType Directory -Path $adapter,$manager,$cli,$sdk,$compat -Force | Out-Null
    foreach ($name in @('SCSE.BepInEx.dll','SCSE.Runtime.dll','SCSE.Sdk.dll')) {
        Copy-Item -LiteralPath (Join-Path $stagedAdapter $name) -Destination (Join-Path $adapter $name)
    }
    & dotnet publish src/SCMM.Desktop -c Release --self-contained false -o "$manager"
    if ($LASTEXITCODE -ne 0) { throw 'Manager publish failed.' }
    & dotnet publish src/SCMM.Cli -c Release --self-contained false -o "$cli"
    if ($LASTEXITCODE -ne 0) { throw 'CLI publish failed.' }
    Copy-Item -LiteralPath (Join-Path $adapter 'SCSE.Sdk.dll') -Destination (Join-Path $sdk 'SCSE.Sdk.dll')
    Copy-Item -LiteralPath (Join-Path $root 'compatibility/builds.json') -Destination (Join-Path $compat 'builds.json')
    Copy-Item -LiteralPath (Join-Path $root 'docs/RELEASE-CANDIDATE.md') -Destination (Join-Path $package 'README.md')
    foreach ($name in @('SDK.md','MANAGED-MODS.md')) {
        Copy-Item -LiteralPath (Join-Path $root ('docs/'+$name)) -Destination (Join-Path $sdk $name)
    }
    Copy-Item -LiteralPath (Join-Path $root 'scripts/Install-ReleaseCandidate.ps1') -Destination (Join-Path $package 'Install.ps1')
    Copy-Item -LiteralPath (Join-Path $root 'examples/managed/ExamplePlugins.cs') -Destination (Join-Path $sdk 'ExamplePlugins.cs')
    $required=@('adapter/SCSE.BepInEx.dll','adapter/SCSE.Runtime.dll','adapter/SCSE.Sdk.dll',
        'manager/SCMM.Desktop.exe','manager/SCMM.Desktop.dll','manager/SCMM.Desktop.runtimeconfig.json',
        'cli/SCMM.Cli.dll','cli/SCMM.Cli.runtimeconfig.json','sdk/SCSE.Sdk.dll','sdk/SDK.md',
        'sdk/MANAGED-MODS.md','sdk/ExamplePlugins.cs','compatibility/builds.json','README.md','Install.ps1')
    foreach ($path in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $package $path) -PathType Leaf)) { throw "Release file missing: $path" }
    }
    $files=@(Get-ChildItem -LiteralPath $package -File -Recurse)
    if ($files | Where-Object { $_.Name -like 'Unity*' -or $_.Name -like 'Il2Cpp*' -or $_.Name -like 'BepInEx*' -or $_.Name -eq 'Assembly-CSharp.dll' -or $_.Extension -eq '.zip' }) {
        throw 'Unexpected loader/game dependency in release candidate.'
    }
    $files | Sort-Object FullName | ForEach-Object {
        "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)  $($_.FullName.Substring($package.Length+1))"
    } | Set-Content -LiteralPath (Join-Path $package 'SHA256SUMS.txt') -Encoding UTF8
    $archive=Join-Path $Destination 'Sandcastle-Modding-Ecosystem-v0.10.0-candidate.zip'
    Compress-Archive -LiteralPath $package -DestinationPath $archive
    Get-FileHash -LiteralPath $archive -Algorithm SHA256
    Write-Host 'Local release candidate built. Windows runtime verification and publication approval still required.'
} finally { Pop-Location }
