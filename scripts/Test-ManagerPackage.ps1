# Exercise only a freshly extracted package and throwaway data, never a Steam library.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Work, [ValidateSet('GitHub','Nexus')][string]$Channel)
$ErrorActionPreference = 'Stop'
$folder = Join-Path $Work "verify/$Channel"
$package = Join-Path $folder 'Sandcastle-Modding-Ecosystem'
$cli = Join-Path $package 'cli/SCMM.Cli.dll'
# Independently verify the extracted package inventory and every payload digest.
function Assert-PackageInventory([string]$package,[string]$PackageName) {
    $manifest = Join-Path $package 'SHA256SUMS.txt'
    $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($line in Get-Content -LiteralPath $manifest) {
        $entry = [regex]::Match($line, '^([A-F0-9]{64})  ([A-Za-z0-9._/-]+)$')
        if (!$entry.Success) { throw "Invalid package checksum line" }
        $hash = $entry.Groups[1].Value
        $name = $entry.Groups[2].Value
        if ($name.StartsWith('/') -or ($name.Split('/') | Where-Object { $_ -in @('', '.', '..') }) -or !$seen.Add($name)) {
            throw "Invalid or duplicate package path: $name"
        }
        $file = Join-Path $package $name
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -cne $hash) {
            throw "Package checksum mismatch: $name"
        }
    }
    foreach ($file in Get-ChildItem -LiteralPath $package -Recurse -File -Force) {
        $name = [IO.Path]::GetRelativePath($package, $file.FullName).Replace('\', '/')
        if ($name -ne 'SHA256SUMS.txt' -and !$seen.Contains($name)) { throw "Unlisted package file: $name" }
    }
    Write-Host "$Channel $PackageName checksum inventory verified ($($seen.Count) payload files)"
}
Assert-PackageInventory $package 'Complete'
$modules = @{}
foreach ($module in 'Runtime','Desktop','SDK','Recovery','Player') {
    $modules[$module] = Join-Path $Work "verify-modules/$Channel/$module/Sandcastle-Modding-Ecosystem"
    Assert-PackageInventory $modules[$module] $module
}
$runtime = $modules['Runtime']
$desktop = $modules['Desktop']
$sdk = $modules['SDK']
$recovery = $modules['Recovery']
function Assert-IdenticalFile($a,$b) {
    if ((Get-FileHash -LiteralPath $a -Algorithm SHA256).Hash -cne
        (Get-FileHash -LiteralPath $b -Algorithm SHA256).Hash) { throw "Module payload differs: $a" }
}
$player = $modules['Player']
$runtimeExpected = @('adapter/SCSE.BepInEx.dll','adapter/SCSE.Runtime.dll','adapter/SCSE.Sdk.dll','README.md','LICENSE','SHA256SUMS.txt')
$runtimeActual = @(Get-ChildItem -LiteralPath $runtime -Recurse -File -Force | ForEach-Object {
    [IO.Path]::GetRelativePath($runtime, $_.FullName).Replace('\','/')
})
if ($runtimeActual.Count -ne $runtimeExpected.Count -or @($runtimeExpected | Where-Object { $_ -cnotin $runtimeActual }).Count) {
    throw 'Incorrect runtime-only inventory'
}
foreach ($name in $runtimeExpected | Where-Object { $_.StartsWith('adapter/') }) {
    Assert-IdenticalFile (Join-Path $runtime $name) (Join-Path $package $name)
}
Assert-IdenticalFile "$sdk/sdk/SCSE.Sdk.dll" "$runtime/adapter/SCSE.Sdk.dll"
foreach ($module in 'Desktop','SDK','Recovery') {
    $moduleRoot = $modules[$module]
    $prefix = switch ($module) { 'Desktop' { 'manager' }; 'SDK' { 'sdk' }; 'Recovery' { 'cli' } }
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $moduleRoot $prefix) -Recurse -File) {
        $name=[IO.Path]::GetRelativePath($moduleRoot,$file.FullName)
        Assert-IdenticalFile $file.FullName (Join-Path $package $name)
    }
}
Assert-IdenticalFile "$recovery/Install.ps1" "$package/Install.ps1"
Assert-IdenticalFile "$recovery/compatibility/builds.json" "$package/compatibility/builds.json"
if (Test-Path -LiteralPath "$recovery/cli/SCMM.Cli.exe") { throw 'Unneeded standalone recovery launcher shipped' }
& node tests/vortex/check-package.js (Split-Path -Parent $runtime)
if ($LASTEXITCODE) { throw 'Runtime-only Vortex mapping failed' }
$playerNames = @(Get-ChildItem -LiteralPath $player -Recurse -File | ForEach-Object {
    [IO.Path]::GetRelativePath($player,$_.FullName).Replace('\','/')
})
$desktopNames = @(Get-ChildItem -LiteralPath $desktop -Recurse -File | ForEach-Object {
    [IO.Path]::GetRelativePath($desktop,$_.FullName).Replace('\','/')
})
$playerExpected = @($runtimeExpected + $desktopNames | Sort-Object -Unique)
if ($playerNames.Count -ne $playerExpected.Count -or @($playerExpected | Where-Object { $_ -cnotin $playerNames }).Count) {
    throw 'Incorrect player inventory'
}
foreach ($name in $playerNames | Where-Object { $_ -like 'adapter/*' -or $_ -like 'manager/*' }) {
    Assert-IdenticalFile (Join-Path $player $name) (Join-Path $package $name)
}
& node tests/vortex/check-package.js (Split-Path -Parent $player)
if ($LASTEXITCODE) { throw 'Player Vortex mapping failed' }
& dotnet "$player/manager/SCMM.Desktop.dll" --self-test
if ($LASTEXITCODE) { throw 'Player desktop startup failed' }
# Both launchers must work in isolation, with no neighboring complete package.
& dotnet "$desktop/manager/SCMM.Desktop.dll" --self-test
if ($LASTEXITCODE) { throw 'Standalone desktop startup failed' }
if ($env:GITHUB_ACTIONS -eq 'true') {
    & "$PSScriptRoot/Test-Desktop.ps1" -PackageRoot $desktop -Channel $Channel
}
& dotnet "$recovery/cli/SCMM.Cli.dll" plan 27471280 examples/manifests
if ($LASTEXITCODE) { throw 'Standalone recovery CLI failed' }
function Assert-InstallerStops([string]$Adapter,[string]$Expected) {
    try { & "$recovery/Install.ps1" -AdapterRoot $Adapter }
    catch {
        if (!$_.Exception.Message.StartsWith($Expected)) { throw }
        return
    }
    throw 'Installer did not stop at preflight'
}
# No loader or game is accessed. Correct bytes get past the independent
# adapter validation; missing adapter and corrupt bytes stop earlier.
Assert-InstallerStops "$runtime/missing" 'Provide the extracted matching runtime'
Assert-InstallerStops "$runtime/adapter" 'Provide the reviewed official BepInEx'
$corrupt = Join-Path $Work "corrupt-$Channel"
Copy-Item -LiteralPath "$runtime/adapter" -Destination $corrupt -Recurse
[IO.File]::WriteAllText((Join-Path $corrupt 'SCSE.Sdk.dll'), 'synthetic corrupt fixture')
Assert-InstallerStops $corrupt 'Runtime adapter checksum mismatch'
Write-Host "$Channel standalone modules and recovery adapter checks passed"
function Invoke-PackageCommand {
    & dotnet "$cli" @args
    if ($LASTEXITCODE) { throw "Failure in $Channel CLI command $($args[0])" }
}
$usage = (Invoke-PackageCommand) -join ' '
$online = $Channel -eq 'GitHub'
if (($usage.Contains('check-updates') -ne $online) -or ($usage.Contains('catalog-fetch') -ne $online) -or !$usage.Contains('catalog-import')) {
    throw 'Incorrect distribution features'
}
if ($online -and $env:GITHUB_ACTIONS -eq 'true') {
    # Before the first regular release, the online API may contain only previews.
    # The regular client must reject those, not report a preview as an update.
    $PSNativeCommandUseErrorActionPreference = $false
    $raw = & dotnet "$cli" check-updates 2>&1
    $code = $LASTEXITCODE
    $body = ($raw | ForEach-Object { "$_" }) -join "`n"
    if ($env:SCMM_FIRST_REGULAR_RELEASE -eq 'true' -and $code -eq 2 -and $body.Trim() -ceq 'ERROR: No matching SCSE + SCMM release with a SHA-256 was found.') {
        Write-Host 'No qualifying regular release yet; first-release update filtering verified.'
    } elseif ($code -ne 0) {
        throw "GitHub metadata check failed: $body"
    } else {
        $release = $body | ConvertFrom-Json
        if ($release.InstalledTag -ne 'v0.12.1' -or $release.Sha256 -notmatch '^[A-F0-9]{64}$' -or $release.LatestTag.EndsWith('-preview')) {
            throw 'Invalid online release check response'
        }
        Write-Host "GitHub metadata check passed for $($release.LatestTag)"
    }
}
Invoke-PackageCommand plan 27471280 examples/manifests
& dotnet "$package/manager/SCMM.Desktop.dll" --self-test
if ($LASTEXITCODE) { throw "$Channel manager startup failed" }
if ($env:GITHUB_ACTIONS -eq 'true') {
    & "$PSScriptRoot/Test-Desktop.ps1" -PackageRoot $package -Channel $Channel
}
& node tests/vortex/check-package.js $folder
if ($LASTEXITCODE) { throw "$Channel Vortex mapping failed" }
$root = Join-Path $Work "scratch-$Channel"
$source = Join-Path $root 'sample/BubblebirdStudio/Sandcastle'
$backup = Join-Path $root 'backup'
$recovered = Join-Path $root 'recovered'
New-Item -ItemType Directory -Path "$source/worlds/empty" | Out-Null
[IO.File]::WriteAllBytes("$source/worlds/example.dat", [byte[]](0,1,2,128,255))
[IO.File]::WriteAllText("$source/Game.profile", 'synthetic fixture')
$cli = Join-Path $recovery 'cli/SCMM.Cli.dll'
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
