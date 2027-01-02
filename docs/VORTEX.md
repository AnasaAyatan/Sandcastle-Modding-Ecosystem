# Optional Vortex support — 0.2.1 review build

The Player, Runtime or complete SCSE + SCMM bundle may be deployed; enable exactly one. The separately installed
Vortex game extension is optional. It registers Sandcastle (Steam 3216520,
Nexus domain `sandcastle`), detects the Windows Steam installation, and maps the
player, runtime-only or combined release archive and the exact official BepInEx 794 archive. The standalone Desktop, Recovery and SDK archives are not game mods.
It is an unofficial game extension, not a Nexus service or a replacement for SCMM.

## Install with Vortex

For upgrades, disable the old runtime profile, back up your saves and vault, then disable the previous framework and purge before deploying the replacement. Never enable both framework versions. Reapprove your trusted plugins in 0.12. Automated checks cover the new ZIP mapping. The owner also verified a 0.12.0-preview deployment and two active managed plugins. The regular 0.12.0 package is a rebrand of that release; repeat deployment checks when replacing it. The detailed purge record below applies to the earlier version.

1. Back up your saves, close Sandcastle and pause Steam Cloud for the first test. Use a clean Steam installation of build `27471280` and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) for Windows x64.
2. Get the matching Player (or Runtime or complete bundle) and Vortex extension from the verified review build. Check them against the published `SHA256SUMS.txt`. Obtain [BepInEx build 794](https://builds.bepinex.dev/projects/bepinex_be/794/) separately. Select **Unity.IL2CPP-win-x64** with commit **54792c7**.
3. In Vortex, use **Extensions** to install `Sandcastle-Vortex-Extension-v0.2.1.zip`. Restart Vortex, find **Sandcastle** and select **Manage**.
4. In **Mods**, install the original loader ZIP and the Player, Runtime or complete framework ZIP separately. Enable both and select **Deploy Mods**. Stop if Vortex reports unexpected conflicts. Do not run the manual installer.
5. Launch through Steam and press **F9** at the title screen. Close Sandcastle before importing plugins. For Runtime-only deployments, extract the matching stand-alone Desktop outside Steam and run manager/SCMM.Desktop.exe; the Player and complete bundles retain their deployed tool path. See [profile approval](RELEASE-CANDIDATE.md#first-launch-and-profile-approval).

To remove this deployment, close the game, disable both packages and choose **Purge Mods** for Sandcastle. Purge affects the game's other deployed mods too. Generated libraries, logs, configuration and Vortex bookkeeping may remain. Keep backups and avoid deleting unknown files.

## Ownership and compatibility

- Vortex owns its deployed loader and framework files. SCMM manages approved
  third-party SCSE packages, dependency order, profile settings and F9.
  Vortex does not enable SCSE code or sync its own profiles to SCMM.
- The extension checks every loader file against the SHA-256 inventory generated
  from the separately obtained official 794 archive (pinned original ZIP hash);
  it checks the player, runtime-only or combined ZIP's complete file list and checksum list. A checksum
  is an integrity check, not an author signature. Import only trusted archives.
- Vortex places the three adapter DLLs in `BepInEx/plugins/SCSE` and the
  standalone tools and SDK in `SCMM-Vortex/Framework`. It relocates the loader
  notices so they cannot replace a game-root README or LICENSE. Manual installer
  and its original-layout checksum file are deliberately excluded from deployment.
- The default deployment path is `SCMM-Vortex-Inbox`, an inert folder. Ordinary
  SCSE mod ZIPs are imported through SCMM, not through Vortex. This initial
  extension does not install arbitrary BepInEx plugins or custom assets.
- Never mix the manual `Install.ps1` installation and Vortex deployments.
  The existing runtime adapter still checks the Steam game build and exact game
  binary fingerprints. Unknown builds fail closed; do not assume Vortex can
  make a new game or loader version compatible.

## Maintainer test procedure

The remaining sections document the original acceptance test. Players can skip them. The historical test ZIPs have different hashes from the [published archives](PUBLIC-PREVIEW.md).

### Prepare

Requires Windows, Steam, the tested build 27471280, Vortex and .NET 10 Desktop
Runtime. Get the official IL2CPP win-x64 BepInEx 6.0.0-be.794 ZIP from
https://builds.bepinex.dev/projects/bepinex_be/794/ and retain the already verified
combined SCSE/SCMM candidate ZIP. Close both game and Vortex, verify there are no
active manual trials, and temporarily disable Steam Cloud for the test.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-VortexTrial.ps1 -Action Prepare -Session "local/vortex-trial-001" -LoaderZip "PATH-TO-OFFICIAL-794-ZIP" -FrameworkZip "PATH-TO-COMBINED-CANDIDATE-ZIP"
```

This reads/hashes the original Steam files, verifies the build, creates a fresh
save backup, and builds a small extension ZIP. The extension contains only
original JavaScript, original game-tile artwork, metadata, and loader file
hashes. It does not contain any game or loader binaries. The numerical Nexus
game ID is looked up from Nexus's public games list; if the lookup fails, verify
the ID using Nexus's documented games list and pass `-NexusGameId <number>`.
Never use the Steam app ID as the Nexus numeric ID.

### Test deployment and purge

1. In Vortex, open Extensions and install
   `local/vortex-trial-001/extension/Sandcastle-Vortex-Extension-v0.1.0.zip`
   using the local extension installer (drag/drop where offered), then restart
   Vortex. Locate and manage **Sandcastle** in Games. Do not select Daymare.
2. In the Mods view, **Install From File** the original official loader ZIP and
   the original combined SCSE/SCMM ZIP, separately. Both should be assigned the
   **Sandcastle reviewed framework / loader** mod type. If Vortex shows a
   different deployment path or installer, stop; don't override it manually.
   Enable both and deploy. Do not accept file overwrite/conflict prompts.
3. **Before launching**, close Vortex and run:

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-VortexTrial.ps1 -Action Verify -Session "local/vortex-trial-001"
   ```

   This verifies every mapped file and the original game files. Only launch when
   it passes. The standalone manager is at
   `<Sandcastle>/SCMM-Vortex/Framework/manager/SCMM.Desktop.exe`. Start with
   runtime disabled or vanilla; approve original sample mods in SCMM if needed.
   Launch via Steam, check F9, then F2 if mods are active. Do not open a saved world.
4. Exit Sandcastle; use Vortex to disable and purge both packages. Do not run the
   manual recovery script. Then close Vortex and run:

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-VortexTrial.ps1 -Action Finish -Session "local/vortex-trial-001"
   ```

   Verify originals, absence of mapped files and unchanged non-log save data.
   Vortex purge may leave generated BepInEx interop, configs, logs and its own
   bookkeeping. The checker reports residual files without deleting them.
   Preserve the journal/snapshots and do not use Steam repair or manual removal
   as a substitute for diagnosing an unexpected change.

## Windows acceptance result (2026-12-26)

The owner completed the live title-screen trial using Vortex 2.11.0, Windows
x64, Steam build 27471280, the reviewed BepInEx 794 loader (229 files), and
SCSE/SCMM v0.10.0. The Nexus games listing resolved the Sandcastle numeric ID
to 11675. Local archive import, game discovery, deployment, Steam startup,
F9 library access, disabling and purge were observed. The two existing SDK
examples were selected but not active, as intended after the earlier runtime
test. No existing saved world was opened.

- Deployment verifier: all mapped files matched; original game files unchanged.
- Purge verifier: all expected deployed files absent; original game files and
  non-log save bytes unchanged. Generated BepInEx interop, Unity libraries,
  logs, configs and Vortex bookkeeping remained and were reported, not deleted.
- GitHub Actions passed for the tested [source revision `34802d3`](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/commit/34802d309ef7ec03271328ed224d03ab88b55c5b).
- Combined ZIP SHA-256: `654E76B967ECD1B98668A1FC4ABADC2EC2E11C602C16B12943D1A6D4489836B4`.
- Tested extension ZIP SHA-256: `FD25FEA51E9D2B13878B51EE81AA5A73CF90971E093E24B1272BB6248A5E880B`.

This establishes local Vortex deployment and removal compatibility for the exact
tested combination, not arbitrary third-party mods, other Vortex/game versions,
a fully clean directory after purge, or live construction/save compatibility.
The [public preview record](PUBLIC-PREVIEW.md) lists the final checksums.

## Release policy and known limitations

The extension has passed a live Windows deployment and purge trial.
Automated Node tests cover scope, path mapping, checksum/file-list validation,
collision rejection, archive traversal and root-type classification. Vortex
itself controls staging, conflicts, hardlink deployment, updates and purge;
the mock tests alone are not evidence of live deployment. The compatibility claim covers the tested versions only. No automatic loader downloads,
game-file replacement, Nexus API installation or silent runtime approval.
Keep this optional game-extension ZIP separate from the same main framework ZIP.
