# Execute path guard regression tests in a disposable synthetic tree only.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'RuntimePreparation.Paths.ps1')
$root = Join-Path ([IO.Path]::GetTempPath()) "scmm-path-test-$([guid]::NewGuid().ToString('N'))"
$passed = 0
function Assert-Rejected([string]$Path, [string]$Message) {
    $rejected = $false
    try { Check-LocalParent $Path } catch {
        if ($_.Exception.Message -notlike "*$Message*") { throw }
        $rejected = $true
    }
    if (!$rejected) { throw "Unsafe path accepted: $Path" }
}
function Pass([string]$Name) {
    $script:passed++
    Write-Host "[PASS] $Name"
}
$junction = Join-Path $root 'redirect'
try {
    $safe = Join-Path $root 'ordinary/nested'
    New-Item -ItemType Directory -Path $safe -Force | Out-Null
    Check-LocalParent $safe
    Pass 'ordinary nested directory and raw DirectoryInfo ancestors'
    $file = Join-Path $root 'ordinary/file.txt'
    Set-Content -LiteralPath $file -Value 'synthetic'
    Assert-Rejected $file 'Unsafe preparation directory'
    Pass 'regular file rejected'
    $steam = Join-Path $root 'steamapps/common/test-game'
    New-Item -ItemType Directory -Path $steam -Force | Out-Null
    Assert-Rejected $steam 'outside protected folders'
    Pass 'Steam ancestor rejected'
    $save = Join-Path $root 'BubblebirdStudio/Sandcastle/child'
    New-Item -ItemType Directory -Path $save -Force | Out-Null
    Assert-Rejected $save 'outside protected folders'
    Pass 'known save ancestor rejected'
    foreach ($marker in @('Sandcastle.exe','UnityPlayer.dll','scmm-save.json','.scmm-vault','.scmm-lab','.scmm-catalog','deployment.json')) {
        $parent = Join-Path $root "protected-$([guid]::NewGuid().ToString('N'))"
        $child = Join-Path $parent 'child'
        New-Item -ItemType Directory -Path $child -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $parent $marker) -Value 'synthetic'
        Assert-Rejected $child 'outside protected folders'
        Pass "protected marker ancestor rejected ($marker)"
    }
    New-Item -ItemType Junction -Path $junction -Target (Join-Path $root 'ordinary') | Out-Null
    Assert-Rejected $junction 'Unsafe preparation directory'
    Pass 'junction rejected'
    Assert-Rejected (Join-Path $junction 'nested') 'Unsafe preparation directory'
    Pass 'junction ancestor rejected'
    if ($passed -ne 13) { throw "Unexpected test count: $passed" }
    Write-Host "PREPARATION PATH TESTS: $passed passed, 0 failed" -ForegroundColor Green
} finally {
    # Remove the test junction itself, not the target tree through the junction.
    if (Test-Path -LiteralPath $junction) { [IO.Directory]::Delete($junction) }
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
