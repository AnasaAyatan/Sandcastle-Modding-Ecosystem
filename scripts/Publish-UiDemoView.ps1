# Creates only an isolated demo mod vault plus an explicit display-only view.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'RuntimePreparation.Paths.ps1')
Check-LocalParent $root
$local = Join-Path $root 'local'
if (!(Test-Path -LiteralPath $local)) { New-Item -ItemType Directory -Path $local | Out-Null }
Check-LocalParent $local
$demo = Join-Path $local ('ui-library-demo-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $demo | Out-Null
$vault = Join-Path $demo 'vault'
function Invoke-Cli([string[]]$ArgsList) {
    & dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- @ArgsList
    if ($LASTEXITCODE -ne 0) { throw "CLI failed: $($ArgsList[0])" }
}
Push-Location $root
try {
    Add-Type -AssemblyName System.IO.Compression
    Invoke-Cli @('vault-init', $vault)
    foreach ($name in @('example.core', 'example.decorations')) {
        $zipPath = Join-Path $demo ($name + '.zip')
        $stream = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew)
        try {
            $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
            try {
                foreach ($item in @('manifest.json','payload/README.txt')) {
                    $entry = $zip.CreateEntry($item)
                    $writer = [IO.StreamWriter]::new($entry.Open(), [Text.UTF8Encoding]::new($false))
                    try {
                        if ($item -eq 'manifest.json') {
                            $writer.Write([IO.File]::ReadAllText((Join-Path $root ('examples/manifests/' + $name + '.json'))))
                        } else { $writer.Write('SCMM offline sample metadata only; does not run game code.') }
                    } finally { $writer.Dispose() }
                }
            } finally { $zip.Dispose() }
        } finally { $stream.Dispose() }
        $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
        Invoke-Cli @('vault-install',$vault,$zipPath,$hash)
        Invoke-Cli @('vault-enable',$vault,$hash,'27471280')
    }
    Invoke-Cli @('vault-create-profile',$vault,'vanilla','empty')
    Invoke-Cli @('vault-export-ui-view',$vault,'27471280')
    Write-Host "SCMM OFFLINE DEMO VIEW PUBLISHED: $demo" -ForegroundColor Green
} finally { Pop-Location }
