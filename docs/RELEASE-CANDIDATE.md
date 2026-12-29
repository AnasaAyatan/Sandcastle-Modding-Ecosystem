# Install and recover SCSE + SCMM 0.10.1 preview

This guide covers the **manual installation** on Windows x64. If Vortex owns your installation, use its [deployment and purge instructions](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/main/docs/VORTEX.md). Mixing both methods can cause conflicts.

## Prepare

1. Check that Sandcastle is the Steam version, build `27471280`. Close the game and let Steam finish any updates. Back up your saves and temporarily disable Steam Cloud for the first test.
2. Install the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). Download [BepInEx build 794](https://builds.bepinex.dev/projects/bepinex_be/794/). Choose `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip` and leave it zipped.
3. Download the combined ZIP and `SHA256SUMS.txt` from the [GitHub preview](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.10.1-preview). Verify its SHA-256 before extraction. For example, from your download directory run

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\Sandcastle-Modding-Ecosystem-v0.10.1-preview.zip'
Get-Content -LiteralPath '.\SHA256SUMS.txt'
```

Compare the hash with the line for the exact file you downloaded. Stop on any mismatch. Extract the framework to a new folder outside Steam. Keep the extracted folder for recovery.

## Upgrading from the first preview

The 0.10.1 package updates the desktop and command-line tools. Its in-game adapter, SDK and loader requirements are unchanged. To try the new manager with an existing installation, close the game, extract the full ZIP into a separate directory and open its manager. Keep the previous installation directory and journal. Do not run a second installer over an existing deployment.

## Install

Open Windows PowerShell in the folder containing `Install.ps1`. Paste the full path to the loader ZIP when prompted, without surrounding quotes.

```powershell
$loader = Read-Host 'Full path to the BepInEx IL2CPP win-x64 build 794 ZIP'
powershell.exe -NoProfile -File .\Install.ps1 -LoaderZip "$loader"
```

The default game folder is `C:\Program Files (x86)\Steam\steamapps\common\Sandcastle`. For a custom Steam library, add `-GameDirectory "D:\SteamLibrary\steamapps\common\Sandcastle" -WorkParent "D:\SCMM"` to the installer command, substituting your paths. Choose an existing work folder on the game drive outside the game and save directories.

The installer checks the loader checksum and file collisions, takes a save snapshot and records what it adds. **Keep the printed recovery session path, stage and backup.** If installation fails, keep the working directory and investigate before launching. Never overwrite an existing loader installation.

## First launch and profile approval

1. Start Sandcastle through Steam. At the title screen, press **F9**. With no approved plugins, the managed runtime can be disabled while the manager is visible.
2. Exit the game and open `manager\SCMM.Desktop.exe`. Use **Probe installation**, choose a vault outside Steam and import trusted SCSE archives. Select a profile, enable its dependencies and check the load plan.
3. Open **In-game drafts** and select **Approve runtime profile**. Inspect the exact DLLs before approving. A plugin runs with your Windows permissions. The manager cannot sandbox it.
4. Restart Sandcastle and open **F9** to check which mods are running. **F2** in the open panel stops the current session. To prevent activation at future launches, use **Disable runtime profile** in the desktop manager.

In-game edits are drafts. Close the game, review and apply the draft on the desktop, then approve the updated profile. Editing a vault alone leaves any previously approved snapshot independent of the edits.

## Recover a manual installation

Close Sandcastle. From the same extracted folder, supply the exact session path the installer printed.

```powershell
$session = Read-Host 'Full path printed after RECOVERY SESSION'
powershell.exe -NoProfile -File .\Install.ps1 -Action Recover -Session "$session"
```

Recovery moves recorded installation additions to quarantine. Your live saves stay in place. Keep your verified backup separate. If recovery reports a conflict, keep the journal and both copies until you understand the difference.

Testing covered the title screen, managed plugin lifecycle and recovery. Existing saved worlds and construction physics remain untested. Unknown game fingerprints block managed activation.
