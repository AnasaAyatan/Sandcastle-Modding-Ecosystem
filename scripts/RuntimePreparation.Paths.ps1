# Shared path safety check for runtime preparation (no writes).
function Check-LocalParent([string]$Path) {
    $dir = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    while ($null -ne $dir) {
        # Provider-added PSIsContainer is not guaranteed on DirectoryInfo.Parent.
        if ($dir -isnot [System.IO.DirectoryInfo] -or !$dir.Exists -or
            ($dir.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
            throw "Unsafe preparation directory: $($dir.FullName)"
        }
        if ($dir.Name -ieq 'steamapps' -or
            ($dir.Name -ieq 'Sandcastle' -and $null -ne $dir.Parent -and $dir.Parent.Name -ieq 'BubblebirdStudio') -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName 'Sandcastle.exe')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName 'UnityPlayer.dll')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName 'scmm-save.json')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName '.scmm-vault')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName '.scmm-lab')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName '.scmm-catalog')) -or
            (Test-Path -LiteralPath (Join-Path $dir.FullName 'deployment.json'))) {
            throw "Preparation must be outside protected folders: $($dir.FullName)"
        }
        $dir = $dir.Parent
    }
}
