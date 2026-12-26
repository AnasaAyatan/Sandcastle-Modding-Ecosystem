# Optional Vortex support — 0.1.0 developer candidate

One combined SCSE + SCMM release remains the main mod. The separately installed
Vortex game extension is optional. It registers Sandcastle (Steam 3216520,
Nexus domain `sandcastle`), detects the Windows Steam installation, and maps the
existing combined release archive and the exact official BepInEx 794 archive.
It is an unofficial game extension, not a Nexus service or a replacement for SCMM.

## Ownership and compatibility

- Vortex owns its deployed loader and framework files. SCMM manages approved
  third-party SCSE packages, dependency order, profile settings and F9.
  Vortex does not enable SCSE code or sync its own profiles to SCMM.
- The extension checks every loader file against the SHA-256 inventory generated
  from the separately obtained official 794 archive (pinned original ZIP hash);
  it checks the combined ZIP's complete file list and checksum list. A checksum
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

## Prepare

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

## Vortex install / deployment / purge acceptance test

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

## Release policy and known limitations

This is a source/test candidate; no live Vortex run has yet been verified.
Automated Node tests cover scope, path mapping, checksum/file-list validation,
collision rejection, archive traversal and root-type classification. Vortex
itself controls staging, conflicts, hardlink deployment, updates and purge;
the mock tests aren't evidence that the current client has deployed successfully.
Don't publish the extension or label the framework Vortex-compatible until the
Windows deployment, startup and purge test passes. No automatic loader downloads,
game-file replacement, Nexus API installation or silent runtime approval.
Keep this optional game-extension ZIP separate from the same main framework ZIP.
