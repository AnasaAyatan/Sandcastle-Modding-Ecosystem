# Install and recover SCSE + SCMM 0.12.1 review build

This guide covers the **manual installation** on Windows x64. If Vortex owns your installation, use its [deployment and purge instructions](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/main/docs/VORTEX.md). Mixing both methods can cause conflicts.

## Prepare

1. Check that Sandcastle is the Steam version, build `27471280`. Close the game and let Steam finish any updates. Back up your saves and temporarily disable Steam Cloud for the first test.
2. Install the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). Download [BepInEx build 794](https://builds.bepinex.dev/projects/bepinex_be/794/). Choose `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip` and leave it zipped.
3. Download the combined ZIP and `SHA256SUMS.txt` from the matching reviewed build. Verify its SHA-256 before extraction. For example, from your download directory run

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\Sandcastle-Modding-Ecosystem-v0.12.1.zip'
Get-Content -LiteralPath '.\SHA256SUMS.txt'
```

Compare the hash with the line for the exact file you downloaded. Stop on any mismatch. Extract the framework to a new folder outside Steam. Keep the extracted folder for recovery.

## Upgrading from 0.10.x, 0.11.x or 0.12.0

Close the game. Disable the runtime profile in the previous desktop manager and back up the vault and saves. Keep the old extracted directory and recovery journal. For a manual installation, run the **old** installer's Recover action first. For Vortex, disable the previous framework and purge the deployment before replacing it. Never deploy over unresolved conflicts.

Install the 0.12.1 build in a fresh folder. Never enable both the old and new runtime or the modular and complete archives. The adapter changed. Reopen your vault, check the load plan and approve it again. A fresh approval resets all F1 choices to the approved desktop profile.

## Install

These commands apply to the complete bundle. For the separate modules use the matching Recovery package and its instructions. For a manual install, open PowerShell in the extracted folder containing `Install.ps1` and the `cli`, `adapter` and `compatibility` folders. Paste the two commands below. When prompted, enter the full path to the loader ZIP without surrounding quotes.

```powershell
$loader = Read-Host 'Full path to the BepInEx IL2CPP win-x64 build 794 ZIP'
powershell.exe -NoProfile -File .\Install.ps1 -LoaderZip "$loader"
```

If PowerShell reports an empty `Path` at `Join-Path`, the installer may have been pasted into the console. Running the file with `-File` gives PowerShell the script directory it needs to find the CLI. If Vortex already manages Sandcastle, skip the installer. For a restart test, follow the [three-launch instructions](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/main/docs/IN-GAME-UI.md#check-persistence-separately).

The default game folder is `C:\Program Files (x86)\Steam\steamapps\common\Sandcastle`. For a custom Steam library, add `-GameDirectory "D:\SteamLibrary\steamapps\common\Sandcastle" -WorkParent "D:\SCMM"` to the installer command, substituting your paths. Choose an existing work folder on the game drive outside the game and save directories.

The installer checks the loader checksum and file collisions, takes a save snapshot and records what it adds. **Keep the printed recovery session path, stage and backup.** If installation fails, keep the working directory and investigate before launching. Never overwrite an existing loader installation.

## Gameplay observations in 0.12

Open **F9 → F8** at the title screen to see the sampled phase, pause flag and active item type. This works with an empty profile. The first reading depends on the local game wrappers. If unavailable, look for `scse.gameplay.unavailable` in the BepInEx log. The manager remains available. Test tool pickup and release only on a new disposable beach.

## First launch and profile approval

1. Start Sandcastle through Steam. At the title screen, press **F9**. With no approved plugins, the managed runtime can be disabled while the manager is visible.
2. Exit the game and open `manager\SCMM.Desktop.exe`. Use **Probe installation**, choose a vault outside Steam and import trusted SCSE archives. Select a profile, enable its dependencies and check the load plan.
3. Open **In-game drafts** and select **Approve runtime profile**. Inspect the exact DLLs before approving. A plugin runs with your Windows permissions. The manager cannot sandbox it.
4. Restart Sandcastle and open **F9** to check which mods are running. **F2** in the open panel stops the current session. To prevent activation at future launches, use **Disable runtime profile** in the desktop manager.

## Next launch

Press **F9** and then **F1**. Click an approved row or use **F3/F4**. Press **F10** to turn the plugin on or off for the next launch. Keep dependencies enabled or disable their dependents too. A broken selection cannot be saved. Turning everything off is allowed.

Click a setting name to cycle between settings. Use **− / +** for integers, choices and switches. For text, choose the declared default or the desktop value. Enter new text in the desktop manager and approve the updated profile.

**F5** discards edits since the last save. **Desktop defaults** proposes the full approved set with the approved settings. Press **F11** once to review the count and again to save. Restart the game. Changes do not hot-load code. If the game rejects the selection, close it and review the profile in the desktop manager.

**F6 Library** and **F7 Profiles** can propose changes beyond the approved set. F11 on those pages stages a draft. Review and apply it on the desktop before approving the new profile. F8 shows compatibility. F2 stops the current session without changing next launch preferences.

## Check a save before changing mods

Close the game. Open your vault and probe the installation. In **Save protection**, choose the observed save folder and select **Use approved next launch**. Create a snapshot before changing mods. After changing the F1 selection, close the game, choose the same snapshot and compare with that box checked. The report compares build, plugin order, package versions, archives and setting fingerprints. A matching plan cannot establish which plugins wrote a world or guarantee that a world will load.

From the extracted folder, the equivalent commands are

~~~powershell
$vault = Read-Host 'Full path of your approved vault'
$source = "$env:USERPROFILE\AppData\LocalLow\BubblebirdStudio\Sandcastle"
$backup = Join-Path "$env:USERPROFILE\Documents" ("SCMM-before-" + [guid]::NewGuid().ToString("N"))
dotnet .\cli\SCMM.Cli.dll save-backup-launch "$source" "$backup" "$vault" 27471280
if ($LASTEXITCODE) { throw "Snapshot failed. Stop before changing mods." }
Write-Host "Keep this snapshot path for comparison and recovery" $backup
~~~

After making the changes and closing the game, run

~~~powershell
$backup = Read-Host 'Snapshot path'
$vault = Read-Host 'Approved vault path'
dotnet .\cli\SCMM.Cli.dll save-compare-launch "$backup" "$vault" 27471280
if ($LASTEXITCODE) { throw "Review the differences before opening any world." }
~~~

Keep old worlds closed. For a first test, create a disposable world, build a small structure, save, exit normally and reload just that world with the same profile. Check the shape and stability. Keep the pre-test snapshot. If anything changes unexpectedly, exit and recover a copy to a separate folder for inspection.

## Recover a manual installation

Close Sandcastle. From the same extracted folder, supply the exact session path the installer printed.

```powershell
$session = Read-Host 'Full path printed after RECOVERY SESSION'
powershell.exe -NoProfile -File .\Install.ps1 -Action Recover -Session "$session"
```

Recovery moves recorded installation additions to quarantine. Your live saves stay in place. Keep your verified backup separate. If recovery reports a conflict, keep the journal and both copies until you understand the difference.

Earlier builds reached the title screen and ran two managed plugins. A tester reported successful menu navigation in 0.11. Persistence after restarting the game still needs a separate check. Existing saved worlds and construction physics remain untested. Unknown game fingerprints block managed activation.
