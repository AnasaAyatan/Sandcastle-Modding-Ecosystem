# Read-only helpers for locating the license/notice pair distributed by .NET.
# The installed SDK distribution documents LICENSE.txt and ThirdPartyNotices.txt
# at dotnet_root even when individual installed packs omit these files.
function Find-AppHostNoticePair {
    param([Parameter(Mandatory=$true)][string]$Directory)
    if (!(Test-Path -LiteralPath $Directory -PathType Container)) { return }
    $license=Join-Path $Directory 'LICENSE.txt'
    if (!(Test-Path -LiteralPath $license -PathType Leaf)) { return }
    if ((Get-Item -LiteralPath $license).Length -eq 0) { return }
    foreach ($name in @('THIRD-PARTY-NOTICES.txt','ThirdPartyNotices.txt')) {
        $notice=Join-Path $Directory $name
        if ((Test-Path -LiteralPath $notice -PathType Leaf) -and
            (Get-Item -LiteralPath $notice).Length -gt 0) {
            return [pscustomobject]@{
                Directory=(Get-Item -LiteralPath $Directory).FullName
                License=(Get-Item -LiteralPath $license).FullName
                ThirdParty=(Get-Item -LiteralPath $notice).FullName
            }
        }
    }
}

function Resolve-InstalledAppHostNotices {
    param(
        [Parameter(Mandatory=$true)][string]$DotNetRoot,
        [Parameter(Mandatory=$true)][string]$Version
    )
    if ($Version -notmatch '^10\.0\.\d+$') { throw 'Expected a stable .NET 10 apphost version.' }
    $pack=Join-Path $DotNetRoot "packs/Microsoft.NETCore.App.Host.win-x64/$Version"
    $native=Join-Path $pack 'runtimes/win-x64/native'
    if (!(Test-Path -LiteralPath (Join-Path $native 'apphost.exe') -PathType Leaf)) {
        throw "Expected installed apphost not found: $native. Supply -HostNoticeDirectory for the exact host distribution."
    }
    foreach ($directory in @($pack,$native,$DotNetRoot)) {
        $pair=Find-AppHostNoticePair -Directory $directory
        if ($null -ne $pair) { return $pair }
    }
    throw "No complete license/third-party notice pair in the installed .NET $Version pack or SDK root. Supply -HostNoticeDirectory for the matching distribution."
}
