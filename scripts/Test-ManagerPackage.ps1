# Exercise only a freshly extracted package and throwaway data, never a Steam library.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Work, [ValidateSet('GitHub','Nexus')][string]$Channel)
$ErrorActionPreference = 'Stop'
$folder = Join-Path $Work "verify/$Channel"
$package = Join-Path $folder 'Sandcastle-Modding-Ecosystem'
$cli = Join-Path $package 'cli/SCMM.Cli.dll'
# Independently verify the extracted package inventory and every payload digest.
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
Write-Host "$Channel package checksum inventory verified ($($seen.Count) payload files)"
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
        if ($release.InstalledTag -ne 'v0.12.0' -or $release.Sha256 -notmatch '^[A-F0-9]{64}$' -or $release.LatestTag.EndsWith('-preview')) {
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
