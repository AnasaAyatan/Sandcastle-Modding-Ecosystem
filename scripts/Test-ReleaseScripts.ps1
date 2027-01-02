# Windows PowerShell regression checks. Fake publish output is used solely to
# exercise the ZIP layout; no real game, loader, mod loading or publication.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Split-Path -Parent $PSScriptRoot
foreach ($file in @('Test-ReleaseCandidate.ps1','New-ReleaseCandidate.ps1','Install-ReleaseCandidate.ps1','Invoke-UiTrial.ps1','Prepare-UiPreview.ps1','Exercise-ManagedMods.ps1','New-VortexExtension.ps1','Test-VortexTrial.ps1','Prepare-PublicPreview.ps1','Resolve-AppHostNotices.ps1')) {
    $tokens=$null; $errors=$null
    $ast=[System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $file),[ref]$tokens,[ref]$errors)
    if ($errors.Count -ne 0) { throw "Parse error in $file : $errors" }
    $defs=$ast.FindAll({param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst]},$true)
    foreach($def in $defs) {
        if (Get-Alias -Name $def.Name -ErrorAction SilentlyContinue) { throw "Alias shadows function $($def.Name) in $file" }
    }
    Write-Host "[PASS] $file parses and no function aliases collide"
}
$temp=Join-Path ([IO.Path]::GetTempPath()) ('scmm-package-layout-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    . (Join-Path $PSScriptRoot 'Resolve-AppHostNotices.ps1')
    $fakeDotNet=Join-Path $temp 'dotnet'
    $fakePack=Join-Path $fakeDotNet 'packs/Microsoft.NETCore.App.Host.win-x64/10.0.15'
    $fakeNative=Join-Path $fakePack 'runtimes/win-x64/native'
    New-Item -ItemType Directory -Path $fakeNative -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $fakeNative 'apphost.exe') -Value 'inert fixture'
    Set-Content -LiteralPath (Join-Path $fakeDotNet 'LICENSE.txt') -Value 'synthetic license'
    Set-Content -LiteralPath (Join-Path $fakeDotNet 'ThirdPartyNotices.txt') -Value 'synthetic notices'
    $pair=Resolve-InstalledAppHostNotices -DotNetRoot $fakeDotNet -Version '10.0.15'
    if ($pair.Directory -ne $fakeDotNet) { throw 'SDK root notice fallback failed.' }
    Write-Host '[PASS] installed SDK root license and camel-case third-party notices resolved'
    Set-Content -LiteralPath (Join-Path $fakePack 'LICENSE.txt') -Value 'synthetic pack license'
    Set-Content -LiteralPath (Join-Path $fakePack 'THIRD-PARTY-NOTICES.txt') -Value 'synthetic pack notices'
    $pair=Resolve-InstalledAppHostNotices -DotNetRoot $fakeDotNet -Version '10.0.15'
    if ($pair.Directory -ne $fakePack) { throw 'Exact pack notices should take priority.' }
    Write-Host '[PASS] matching pack-specific notices take priority'
    $rejected=$false
    try { Resolve-InstalledAppHostNotices -DotNetRoot $fakeDotNet -Version '10.0.16' | Out-Null } catch { $rejected=$true }
    if (!$rejected) { throw 'Missing exact apphost pack was accepted.' }
    Write-Host '[PASS] missing matching apphost fails closed'
    Remove-Item -LiteralPath (Join-Path $fakePack 'THIRD-PARTY-NOTICES.txt')
    Remove-Item -LiteralPath (Join-Path $fakeDotNet 'ThirdPartyNotices.txt')
    $rejected=$false
    try { Resolve-InstalledAppHostNotices -DotNetRoot $fakeDotNet -Version '10.0.15' | Out-Null } catch { $rejected=$true }
    if (!$rejected) { throw 'Incomplete notice pair accepted.' }
    Write-Host '[PASS] incomplete notice pair fails closed'

    $prep=Join-Path $temp 'prep'
    $adapter=Join-Path $prep 'stage/diagnostic/BepInEx/plugins/SCSE'
    New-Item -ItemType Directory -Path $adapter -Force | Out-Null
    foreach ($name in @('SCSE.BepInEx.dll','SCSE.Runtime.dll','SCSE.Sdk.dll')) {
        Set-Content -LiteralPath (Join-Path $adapter $name) -Value 'synthetic fixture, not executable'
    }

    # The builder invokes the real dotnet executable normally. In this isolated
    # test only, a function provides inert fixture outputs for publish.
    function dotnet {
        $global:LASTEXITCODE=0
        if ($args[0] -eq 'build' -or $args[0] -eq 'run') { return }
        if ($args[0] -ne 'publish') { throw 'Unexpected mock dotnet command.' }
        $outIndex=[Array]::IndexOf($args,'-o')
        if ($outIndex -lt 0 -or $outIndex+1 -ge $args.Count) { throw 'Missing output directory.' }
        $output=[string]$args[$outIndex+1]
        if (![IO.Path]::GetFullPath($output).StartsWith($temp+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {
            throw 'Mock publish must remain under temporary fixture root.'
        }
        $name=if ($args[1] -eq 'src/SCMM.Desktop') {'SCMM.Desktop'} elseif ($args[1] -eq 'src/SCMM.Cli') {'SCMM.Cli'} else {throw 'Unexpected project.'}
        foreach($ext in @('exe','dll','runtimeconfig.json')) {
            Set-Content -LiteralPath (Join-Path $output ($name+'.'+$ext)) -Value 'synthetic fixture, not executable'
        }
    }

    $dest=Join-Path $temp 'out'
    & (Join-Path $PSScriptRoot 'New-ReleaseCandidate.ps1') -Preparation $prep -Destination $dest
    $zip=Join-Path $dest 'Sandcastle-Modding-Ecosystem-v0.12.0-candidate.zip'
    $expanded=Join-Path $temp 'expanded'
    Expand-Archive -LiteralPath $zip -DestinationPath $expanded
    $package=Join-Path $expanded 'Sandcastle-Modding-Ecosystem'
    $manifest=Join-Path $package 'SHA256SUMS.txt'
    foreach($line in Get-Content -LiteralPath $manifest) {
        if ($line -notmatch '^([A-F0-9]{64})  (.+)$') { throw 'Invalid checksum record.' }
        $hash=$Matches[1]; $relative=$Matches[2]
        if ((Get-FileHash -LiteralPath (Join-Path $package $relative) -Algorithm SHA256).Hash -ne $hash) { throw "ZIP checksum mismatch: $relative" }
    }
    foreach ($name in @('adapter/SCSE.BepInEx.dll','manager/SCMM.Desktop.exe','cli/SCMM.Cli.dll','sdk/SCSE.Sdk.dll','compatibility/builds.json','README.md','Install.ps1','SHA256SUMS.txt')) {
        if (!(Test-Path -LiteralPath (Join-Path $package $name) -PathType Leaf)) { throw "ZIP layout missing: $name" }
    }
    Write-Host '[PASS] synthetic release ZIP contains expected layout and matching hashes'

    # Exercise the packaged entry point from a different directory. Omitting
    # the recovery session stops even a valid package before any CLI operation.
    $installer=Join-Path $package 'Install.ps1'
    $standalone=Join-Path $temp 'Install.ps1'
    Copy-Item -LiteralPath $installer -Destination $standalone
    $pasted=[scriptblock]::Create((Get-Content -LiteralPath $installer -Raw))
    function Assert-ScmmInstallerMessage($EntryPoint,[string]$Expected) {
        try { & $EntryPoint -Action Recover }
        catch {
            if (!$_.Exception.Message.StartsWith($Expected)) { throw }
            return
        }
        throw "Expected the installer to stop with '$Expected'."
    }
    Assert-ScmmInstallerMessage $pasted 'Run Install.ps1 as a file'
    Assert-ScmmInstallerMessage $standalone 'Missing cli\SCMM.Cli.dll'
    Assert-ScmmInstallerMessage $installer 'Provide the exact session path'
    Write-Host '[PASS] pasted installer, detached installer and full release from another folder'
} finally { Remove-Item -LiteralPath $temp -Recurse -Force }
