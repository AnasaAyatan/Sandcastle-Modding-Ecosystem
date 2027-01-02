# SCMM installation, CLI and recovery — v0.12.1 review build

Optional standalone command-line tools and the explicit manual installer.
Do not deploy this ZIP to Vortex or copy it into the game directory.
Install .NET 10 Desktop Runtime (Windows x64), then verify and extract this
package and the matching Runtime package to separate folders outside Steam.

For a manual deployment only, open PowerShell in the folder containing
Install.ps1. Close the game and back up your saves. Supply paths to the official
BepInEx 794 loader ZIP and the extracted runtime's adapter folder:

~~~powershell
$loader = Read-Host 'Full path to the original BepInEx 794 ZIP'
$adapter = Read-Host 'Full path to the extracted v0.12.1 runtime adapter folder'
powershell.exe -NoProfile -File .\Install.ps1 -LoaderZip "$loader" -AdapterRoot "$adapter"
~~~

The installer verifies the exact adapter DLLs against the matching build's
checksum list before staging. It requires explicit confirmation and records
the recovery session. Keep that session and the extracted recovery tools.
For installation owned by Vortex, use Vortex deployment and purge instead.
To recover your own manual installation, run:

~~~powershell
$session = Read-Host 'Full recorded recovery session path'
powershell.exe -NoProfile -File .\Install.ps1 -Action Recover -Session "$session"
~~~

To see the available CLI operations, use `dotnet .\cli\SCMM.Cli.dll`.
This tool package can back up and verify snapshots outside the live save
directory, review a load plan and approve a trusted profile without the
desktop manager. It retains the managed entry point rather than a redundant
standalone CLI launcher. No runtime or loader is bundled; a full bundle is
available as an alternative when all tools are needed together.

Source and guides:
https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem
