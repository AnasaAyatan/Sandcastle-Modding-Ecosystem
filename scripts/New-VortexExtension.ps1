# Build an optional LOCAL extension from original source and an exact official
# BepInEx archive. The package contains only hashes of loader files, no loader DLLs.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$LoaderZip,
    [Parameter(Mandatory=$true)][string]$Destination,
    [int]$NexusGameId = 0
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$expectedHash = '0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60'
$archive = Get-Item -LiteralPath $LoaderZip
if ($archive.PSIsContainer -or ($archive.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
    $archive.Length -ne 40460870 -or (Get-FileHash -LiteralPath $archive.FullName -Algorithm SHA256).Hash -cne $expectedHash) {
    throw 'Use the exact, previously reviewed official BepInEx 6.0.0-be.794 win-x64 IL2CPP ZIP.'
}
if (Test-Path -LiteralPath $Destination) { throw 'Use a new output directory.' }
if ($NexusGameId -eq 0) {
    # Nexus numerical game ID is not Steam app ID. Look up the exact domain.
    $games = Invoke-RestMethod -Uri 'https://data.nexusmods.com/file/nexus-data/games.json' -TimeoutSec 60
    $match = @($games | Where-Object { $_.domain_name -ceq 'sandcastle' -and $_.name -ceq 'Sandcastle' })
    if ($match.Count -ne 1) { throw 'Could not resolve the exact Nexus Mods game ID. Verify it and pass -NexusGameId.' }
    $NexusGameId = [int]$match[0].id
}
if ($NexusGameId -le 0 -or $NexusGameId -eq 3216520) { throw 'Use the verified numerical Nexus game ID, NOT the Steam app ID.' }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stream = [IO.File]::Open($archive.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
try {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        # Bind the inventory to the exact bytes held open, not merely a prior hash.
        $lockedHash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')
        if ($lockedHash -cne $expectedHash) { throw 'Loader ZIP changed.' }
        $stream.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read, $true)
        try {
            $files = @()
            foreach ($entry in $zip.Entries) {
                if ($entry.FullName.EndsWith('/')) { continue }
                if ($entry.Length -gt 134217728 -or $entry.Length -lt 0) { throw 'Loader file exceeds limit.' }
                $inputStream = $entry.Open()
                try { $hash = [BitConverter]::ToString($sha.ComputeHash($inputStream)).Replace('-','') }
                finally { $inputStream.Dispose() }
                $files += [ordered]@{path=$entry.FullName;bytes=$entry.Length;sha256=$hash}
            }
            if ($files.Count -lt 4 -or $files.Count -gt 4096) { throw 'Unexpected loader inventory.' }
        } finally { $zip.Dispose() }
    } finally { $sha.Dispose() }
} finally { $stream.Dispose() }
$Destination = [IO.Path]::GetFullPath($Destination)
$package = Join-Path $Destination 'game-sandcastle'
New-Item -ItemType Directory -Path $package | Out-Null
$utf8 = [Text.UTF8Encoding]::new($false)
$inventory = [ordered]@{schemaVersion=1;loaderSha256=$expectedHash;files=$files}
[IO.File]::WriteAllText((Join-Path $package 'loader-inventory.json'), ($inventory | ConvertTo-Json -Depth 5), $utf8)
$gamesMeta = [ordered]@{sandcastle=[ordered]@{name='Sandcastle';nexusGameId=$NexusGameId}}
$info = [ordered]@{
    name='Sandcastle';author='AnasaAyatan';version='0.2.1'
    description='Unofficial Sandcastle Windows Steam support for the SCSE/SCMM player, runtime and combined framework and reviewed BepInEx loader.'
    gameId=$NexusGameId;contributes=[ordered]@{games=$gamesMeta}
}
[IO.File]::WriteAllText((Join-Path $package 'info.json'), ($info | ConvertTo-Json -Depth 6), $utf8)
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $package 'LICENSE')
Copy-Item -LiteralPath (Join-Path $root 'vortex/index.js') -Destination (Join-Path $package 'index.js')
[IO.File]::WriteAllBytes((Join-Path $package 'gameart.png'), [Convert]::FromBase64String(
    [IO.File]::ReadAllText((Join-Path $root 'vortex/gameart.base64'))))
# Verify generated data against the actual JS validator when Node is available.
if (Get-Command node -ErrorAction SilentlyContinue) {
    & node (Join-Path $root "vortex/verify-inventory.js") "$package"
    if ($LASTEXITCODE -ne 0) { throw 'Generated loader inventory failed extension validation.' }
}
$extensionZip = Join-Path $Destination 'Sandcastle-Vortex-Extension-v0.2.1.zip'
Compress-Archive -Path (Join-Path $package '*') -DestinationPath $extensionZip
Get-FileHash -LiteralPath $extensionZip -Algorithm SHA256
Write-Host "VORTEX EXTENSION READY: $extensionZip" -ForegroundColor Green
Write-Host "Nexus game ID: $NexusGameId; loader files reviewed: $($files.Count)"
Write-Host 'No game installation, saves or Vortex settings were modified.'
