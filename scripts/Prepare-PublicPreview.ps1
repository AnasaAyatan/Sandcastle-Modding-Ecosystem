# Packaging only: preserve the exact verified executable and SDK bytes.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$FrameworkZip,
    [Parameter(Mandatory=$true)][string]$ExtensionZip,
    [Parameter(Mandatory=$true)][string]$Destination,
    [string]$HostNoticeDirectory
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Split-Path -Parent $PSScriptRoot
$frameworkHash='654E76B967ECD1B98668A1FC4ABADC2EC2E11C602C16B12943D1A6D4489836B4'
$extensionHash='FD25FEA51E9D2B13878B51EE81AA5A73CF90971E093E24B1272BB6248A5E880B'
$utf8=[Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
. (Join-Path $PSScriptRoot 'Resolve-AppHostNotices.ps1')

function Get-ArchiveHashes([string]$Path) {
    $result=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $archive=[IO.Compression.ZipFile]::OpenRead($Path)
    $sha=[Security.Cryptography.SHA256]::Create()
    try {
        foreach ($entry in $archive.Entries) {
            $name=$entry.FullName.Replace('\','/')
            if ($name.EndsWith('/')) { continue }
            if (!$seen.Add($name)) { throw "Duplicate archive entry: $name" }
            $stream=$entry.Open()
            try { $result.Add($name,[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')) }
            finally { $stream.Dispose() }
        }
    } finally { $sha.Dispose(); $archive.Dispose() }
    return ,$result
}
function Read-EntryText($Entry) {
    if ($null -eq $Entry) { throw 'Missing ZIP entry.' }
    $reader=[IO.StreamReader]::new($Entry.Open())
    try { $reader.ReadToEnd() } finally { $reader.Dispose() }
}
function Write-EntryText($Archive,[string]$Name,[string]$Body) {
    $entry=$Archive.GetEntry($Name)
    if ($null -ne $entry) { $entry.Delete() }
    $writer=[IO.StreamWriter]::new($Archive.CreateEntry($Name).Open(),$utf8)
    try { $writer.Write($Body) } finally { $writer.Dispose() }
}
function Confirm-UnchangedEntries($Before,$After,[string[]]$Edited,[string[]]$Added) {
    foreach ($name in $Before.Keys) {
        if (!$After.ContainsKey($name)) { throw "Missing repackaged entry: $name" }
        if ($name -cnotin $Edited -and $Before[$name] -cne $After[$name]) { throw "Changed payload: $name" }
    }
    foreach ($name in $After.Keys) {
        if (!$Before.ContainsKey($name) -and $name -cnotin $Added) { throw "Unexpected entry: $name" }
    }
    foreach ($name in $Added) { if (!$After.ContainsKey($name)) { throw "Missing new entry: $name" } }
}
function Read-ValidatedManifest($Archive,$Hashes,[string]$Prefix) {
    $matchesEntry=@($Archive.Entries | Where-Object { $_.FullName.Replace('\','/') -ceq ($Prefix+'SHA256SUMS.txt') })
    if ($matchesEntry.Count -ne 1) { throw 'Ambiguous checksum entry.' }
    $manifest=Read-EntryText $matchesEntry[0]
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($line in ($manifest -split '\r?\n')) {
        if (!$line) { continue }
        if ($line -cnotmatch '^([A-F0-9]{64})  (.+)$') { throw 'Invalid package checksum record.' }
        $hash=$Matches[1]
        $name=$Prefix+$Matches[2].Replace('\','/')
        if (!$seen.Add($name) -or $name -ceq ($Prefix+'SHA256SUMS.txt') -or
            !$Hashes.ContainsKey($name) -or $Hashes[$name] -cne $hash) { throw "Invalid package checksum: $name" }
    }
    if ($seen.Count -ne ($Hashes.Count-1)) { throw 'Incomplete checksum list.' }
}
if (Test-Path -LiteralPath $Destination) { throw 'Choose a fresh destination directory.' }
$FrameworkZip=(Get-Item -LiteralPath $FrameworkZip).FullName
$ExtensionZip=(Get-Item -LiteralPath $ExtensionZip).FullName
if ((Get-FileHash -LiteralPath $FrameworkZip -Algorithm SHA256).Hash -cne $frameworkHash) { throw 'Framework is not the exact tested candidate ZIP.' }
if ((Get-FileHash -LiteralPath $ExtensionZip -Algorithm SHA256).Hash -cne $extensionHash) { throw 'Extension is not the exact tested Vortex ZIP.' }

# Resolve the apphost pack selected by the installed SDK; verify it corresponds
# to the SDK used for the tested candidate before publication. Explicit override
# allows supplying the exact archived pack notices instead.
if (!$HostNoticeDirectory) {
    Push-Location $root
    try {
        $dotnet=(Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
        $sdk=(& $dotnet --version).Trim()
        if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve .NET SDK.' }
        $dotnetRoot=Split-Path -Parent $dotnet
        $props=Join-Path $dotnetRoot "sdk/$sdk/Microsoft.NETCoreSdk.BundledVersions.props"
        [xml]$xml=Get-Content -LiteralPath $props -Raw
        $versions=@($xml.SelectNodes("//*[local-name()='KnownAppHostPack' and @TargetFramework='net10.0']") |
            ForEach-Object { $_.GetAttribute('AppHostPackVersion') } | Where-Object { $_ } | Sort-Object -Unique)
        if ($versions.Count -ne 1) { throw 'Specify -HostNoticeDirectory for the exact Windows x64 .NET 10 apphost pack.' }
        $noticePair=Resolve-InstalledAppHostNotices -DotNetRoot $dotnetRoot -Version $versions[0]
        $noticeProvenance="Microsoft .NET SDK $sdk (Windows x64 apphost $($versions[0]))"
    } finally { Pop-Location }
}
if ($HostNoticeDirectory) {
    $noticePair=Find-AppHostNoticePair -Directory $HostNoticeDirectory
    if ($null -eq $noticePair) { throw 'The supplied host notice directory must contain a nonempty Microsoft license and third-party notice pair.' }
    $noticeProvenance='Operator-supplied matching Microsoft .NET host distribution'
}
$HostNoticeDirectory=$noticePair.Directory
$notices=@("Microsoft component notice source: $noticeProvenance")
foreach ($path in @($noticePair.License,$noticePair.ThirdParty)) {
    $notices+=("## Microsoft .NET apphost: "+[IO.Path]::GetFileName($path)+"`r`n`r`n"+[IO.File]::ReadAllText($path))
}
$license=[IO.File]::ReadAllText((Join-Path $root 'LICENSE'))
$readme=[IO.File]::ReadAllText((Join-Path $root 'docs/RELEASE-CANDIDATE.md'))
$releaseNotes=[IO.File]::ReadAllText((Join-Path $root 'docs/PUBLIC-PREVIEW.md'))
# Only original validated files are edited; Microsoft legal notices accompany
# their executable host in the README so the existing Vortex layout stays valid.
$Destination=[IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Path $Destination | Out-Null
$f=Join-Path $Destination 'Sandcastle-Modding-Ecosystem-v0.10.0-preview.zip'
$e=Join-Path $Destination 'Sandcastle-Vortex-Extension-v0.1.0.zip'
Copy-Item -LiteralPath $FrameworkZip -Destination $f
Copy-Item -LiteralPath $ExtensionZip -Destination $e
if ((Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash -cne $frameworkHash -or
    (Get-FileHash -LiteralPath $e -Algorithm SHA256).Hash -cne $extensionHash) { throw 'Source archive changed while copying.' }
$before=Get-ArchiveHashes $f
$extensionBefore=Get-ArchiveHashes $e
$prefix='Sandcastle-Modding-Ecosystem/'
$archive=[IO.Compression.ZipFile]::Open($f,[IO.Compression.ZipArchiveMode]::Update)
try {
    Read-ValidatedManifest $archive $before $prefix
    if (!$before.ContainsKey($prefix+'README.md')) { throw 'Expected package README missing.' }
    $body=$readme+"`r`n`r`n# Original project license`r`n`r`n"+$license+"`r`n`r`n"+($notices -join "`r`n`r`n")
    # Retain the ZIP entry's original name, regardless of separator encoding.
    $readmeEntry=@($archive.Entries | Where-Object { $_.FullName.Replace('\','/') -ceq ($prefix+'README.md') })
    if ($readmeEntry.Count -ne 1) { throw 'Ambiguous README entry.' }
    $name=$readmeEntry[0].FullName
    Write-EntryText $archive $name $body
} finally { $archive.Dispose() }
$mid=Get-ArchiveHashes $f
$archive=[IO.Compression.ZipFile]::Open($f,[IO.Compression.ZipArchiveMode]::Update)
try {
    $lines=@($mid.Keys | Sort-Object | Where-Object { $_ -cne ($prefix+'SHA256SUMS.txt') } |
        ForEach-Object {
            if (!$_.StartsWith($prefix,[StringComparison]::Ordinal)) { throw 'Unexpected package root.' }
            "$($mid[$_])  $($_.Substring($prefix.Length))"
        })
    $manifestEntry=@($archive.Entries | Where-Object { $_.FullName.Replace('\','/') -ceq ($prefix+'SHA256SUMS.txt') })
    if ($manifestEntry.Count -ne 1) { throw 'Ambiguous checksum entry.' }
    Write-EntryText $archive $manifestEntry[0].FullName (($lines -join "`r`n")+"`r`n")
} finally { $archive.Dispose() }
$after=Get-ArchiveHashes $f
Confirm-UnchangedEntries $before $after @(($prefix+'README.md'),($prefix+'SHA256SUMS.txt')) @()
$archive=[IO.Compression.ZipFile]::OpenRead($f)
try { Read-ValidatedManifest $archive $after $prefix } finally { $archive.Dispose() }

$archive=[IO.Compression.ZipFile]::Open($e,[IO.Compression.ZipArchiveMode]::Update)
try {
    if ($extensionBefore.ContainsKey('LICENSE')) { throw 'Unexpected existing extension license.' }
    Write-EntryText $archive 'LICENSE' $license
} finally { $archive.Dispose() }
$extensionAfter=Get-ArchiveHashes $e
Confirm-UnchangedEntries $extensionBefore $extensionAfter @() @('LICENSE')

Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $Destination 'LICENSE')
Copy-Item -LiteralPath (Join-Path $root 'docs/NEXUS-LISTING.md') -Destination (Join-Path $Destination 'NEXUS-LISTING.md')
[IO.File]::WriteAllText((Join-Path $Destination 'PUBLIC-PREVIEW.md'),$releaseNotes,$utf8)
$publishedHashes=@(@($f,$e) | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash)  $([IO.Path]::GetFileName($_))"
})
[IO.File]::WriteAllLines((Join-Path $Destination 'SHA256SUMS.txt'),[string[]]$publishedHashes,$utf8)
Write-Host 'PUBLIC PREVIEW STAGED - ORIGINAL PAYLOAD BYTE HASHES VERIFIED' -ForegroundColor Green
Write-Host "Framework unchanged payload entries: $($before.Count-2)"
Write-Host "Extension unchanged payload entries: $($extensionBefore.Count)"
Write-Host "Microsoft notices sourced from: $HostNoticeDirectory"
Get-Content -LiteralPath (Join-Path $Destination 'SHA256SUMS.txt')
Write-Host "Staging directory: $Destination"
Write-Host 'No game files, saves, Vortex settings, repository visibility or publication changed.'
