# Windows, .NET SDK 10, Node 22, Python 3.11+. Build outside the game. No game files are read.
[CmdletBinding()]
param([string]$InteropRoot, [string]$Destination)
$ErrorActionPreference = 'Stop'
function Invoke-PreviewDotnet {
    & dotnet @args
    if ($LASTEXITCODE) { throw "dotnet failed for $($args[1])" }
}
function Get-PreviewDependency([string]$Url, [string]$Path, [string]$Sha) {
    Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile $Path -TimeoutSec 150
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Sha) { throw "Input mismatch for $Path" }
}
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (!$Destination) { $Destination = 'local/manager-preview' }
    if (Test-Path -LiteralPath $Destination) { throw 'Use a fresh build directory.' }
    $work = (New-Item -ItemType Directory -Path $Destination).FullName
    $loader = Join-Path $work 'loader'
    $loaderZip = Join-Path $work 'loader.zip'
    $published = Join-Path $work 'previous.zip'
    $sha = '0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60'
    Get-PreviewDependency 'https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip' $loaderZip $sha
    Get-PreviewDependency 'https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/download/v0.10.1-preview/Sandcastle-Modding-Ecosystem-v0.10.1-preview.zip' $published '8e9f463eeaa4de31c593776d115775de202a073e32d8bfec5eaaa8825a45da45'
    Expand-Archive -LiteralPath $loaderZip -DestinationPath $loader
    Expand-Archive -LiteralPath $published -DestinationPath "$work/previous"
    $reference = "$work/previous/Sandcastle-Modding-Ecosystem"
    $flags = @('-c','Release','--source','https://api.nuget.org/v3/index.json',"-p:BepInExRoot=$loader",'-p:DebugType=None')
    $contract = !$InteropRoot
    if ($contract) {
        $InteropRoot = Join-Path $work 'contract'
        Invoke-PreviewDotnet build tests/UiContract/Gui/Gui.csproj @flags -o $InteropRoot
    }
    $adapter = Join-Path $work 'adapter'
    Invoke-PreviewDotnet build src/SCSE.BepInEx @flags -o $adapter "-p:InteropRoot=$InteropRoot" "-p:ContractBuild=$contract" "-p:EnableReleaseRuntime=true" "-p:EnableUiPreview=true"
    Invoke-PreviewDotnet run --project tests/AdapterContract -c Release "--" "$reference/adapter/SCSE.BepInEx.dll" "$adapter/SCSE.BepInEx.dll"
    Invoke-PreviewDotnet build src/SCMM.Cli -c Release
    Invoke-PreviewDotnet run --project src/SCMM.Cli -c Release --no-build "--" stage-diagnostics $loaderZip $sha $adapter "$work/stage"
    Invoke-PreviewDotnet run --project src/SCMM.Cli -c Release --no-build "--" trial-rehearse-runtime "$work/stage"
    $hashes = @{
        'BepInEx.Core.dll' = '8C3FF9591881426EB4A271CDD1969EEC5B7E3F29F164EE070FBDDAED18A465AF'
        'BepInEx.Unity.IL2CPP.dll' = 'E46B8D51D34F09317897AD0797302055E193C5FDAD7DD2CAC8710C41C28A76B7'
    }
    foreach ($name in $hashes.Keys) {
        if ((Get-FileHash "$loader/BepInEx/core/$name").Hash -ne $hashes[$name]) { throw "Loader mismatch for $name" }
    }
    $addOn = 'Sandcastle-Vortex-Extension-v0.1.0.zip'
    Get-PreviewDependency "https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/download/v0.10.1-preview/$addOn" "$work/$addOn" 'fecf4706fd141f6adc9037bcfd610a13732c705371928fc0d3ee7fc643efda27'
    foreach ($channel in 'GitHub','Nexus') {
        $publish = @('-c','Release','--self-contained','false','-p:DebugType=None',"-p:Distribution=$channel")
        Invoke-PreviewDotnet publish src/SCMM.Cli @publish -o "$work/$channel/cli"
        Invoke-PreviewDotnet publish src/SCMM.Desktop @publish -o "$work/$channel/manager"
    }
    & python scripts/package_manager.py $work
    if ($LASTEXITCODE) { throw 'Packaging failed' }
    foreach ($channel in 'GitHub','Nexus') {
        & "$PSScriptRoot/Test-ManagerPackage.ps1" -Work $work -Channel $channel
    }
} finally { Pop-Location }
