# Build and test on Windows

## Check the published 0.12.0 release with PowerShell

The following monitor is explicitly pinned to the published 0.12.0 release; it must not be used to judge a 0.12.1 review deployment. The standalone [live test](../scripts/Test-SandcastleLive.ps1) supports Windows PowerShell 5.1 and PowerShell 7. From a current checkout, use one of these modes.

~~~powershell
.\scripts\Test-SandcastleLive.ps1 -Mode Audit
.\scripts\Test-SandcastleLive.ps1 -Mode SelfTest
.\scripts\Test-SandcastleLive.ps1 -Mode Guide
.\scripts\Test-SandcastleLive.ps1 -Mode Restart
~~~

- **Audit** reads the installed loader and plugin file status. It can run while the game is open. A match covers the three SCSE and two BepInEx DLLs. It checks only presence for winhttp.dll and doorstop_config.ini.
- **SelfTest** uses a temporary directory and the pinned 0.12.0 ZIP. It runs a desktop startup check, verifies synthetic save copies and exercises the parser against valid, stale and failed logs. It never starts Steam.
- **Restart** tests three title-screen launches with the two reviewed sample plugins, including changes to next-launch selection and a declared greeting setting. Approving a sample profile replaces the previous approval; record custom choices first.
- **Guide** is the default. Close the game, wait for Steam to finish, pause Steam Cloud and use a test profile with only trusted plugins. The guide downloads the combined release, checks its checksum and the game fingerprints, and creates a new backup in Documents under Sandcastle-Save-Backups. Specify **-GameDirectory** for a custom Steam library or **-FrameworkZip** for a local copy of the original GitHub ZIP.

If the deployed adapter is missing or outdated, follow the [Vortex upgrade steps](VORTEX.md#install-with-vortex) or the [manual recovery procedure](RELEASE-CANDIDATE.md#upgrading-from-010x-011x-or-0120) for the installer that owns it. The guide never deploys or purges mods. In Vortex leave only the correct loader and one framework version enabled. Keep the verified before snapshot.

Type PLAY only after deployment finishes. At the title screen press **F9, F7, F8, F6, F1, F9** one key at a time. Exit normally. No need to open a saved world, approve a plugin or change settings for this navigation test. Share only the final summary. The script makes no uploads and never restores, deletes or edits your live saves. The game itself may write preferences, its profile and logs.

**NavigationPassed** checks live UI events for that process, start time, build and assembly set. It cannot verify visual layout, gameplay or save compatibility. A missing approval can produce **RuntimeBlockedOrFailed** while navigation works. **StopObserved** can occur on exit. **SelectionSaved** means a save was logged, and a separate restart is necessary to confirm persistence. If the log is missing, the outcome is inconclusive. Review unexpected changes privately before another launch.

## Build the 0.12.1 modular distributions on Windows

From a clean checkout, use Windows x64, PowerShell 7, .NET SDK 10.0.404, Python 3.12 and Node 22. Start in the repository root.

~~~powershell
$work = Join-Path $PWD ("local/preview-" + [guid]::NewGuid().ToString("N"))
./scripts/Build-ManagerPreview.ps1 -Destination "$work"
if ($?) { Get-ChildItem -Recurse -File -LiteralPath "$work/output" }
~~~

The script downloads the pinned loader, previous combined package and uses the exact reviewed loader inventory to build Vortex extension 0.2.1. It verifies SHA-256 and reads the previous package for its layout, two framework-dependent executable hosts, license notices and tested adapter signatures. It rebuilds the managed binaries and bundles the SDK source example. Archive ordering, timestamps and compression settings are fixed. Compare digests using the same SDK and checkout settings. The script never installs files in the game.

The default build uses minimal, compile-only declarations for previously exercised Unity members. A metadata comparison rejects new Unity calls. Those declarations and the BepInEx files stay out of the ZIP. Pass *-InteropRoot* with a private matching BepInEx interop directory for a local build against real generated references. Never commit or redistribute that directory. Neither approach proves that Unity will dispatch a callback or accept input. Test F9, F1, restart persistence and F2 on the target game before claiming live support.

The Windows job checks the extracted CLI and desktop tools, Vortex mappings, save snapshots and recovery using temporary files. The regular test workflow also runs dependency, lifecycle, UI navigation, settings, compatibility and WinForms tests. Keep both checks green before promotion. The workflow builds review-only artifacts and does not publish to either platform. The Player bundle, modular downloads and complete bundle are independently tested; use a separate live test path for this candidate. The published 0.12.0 release is unchanged.


Use this guide when developing SCSE or SCMM. To play with the packaged release, use the [installation guide](RELEASE-CANDIDATE.md).

Use .NET SDK 10.0.404 or a compatible patch in that feature band. Run commands from the repository root. The standalone tools target .NET 10. The BepInEx adapter targets .NET 6 and the SDK targets .NET Standard 2.1.

## Development checks

```powershell
powershell.exe -NoProfile -File scripts/Verify-Development.ps1
node --test tests/vortex/extension.test.js
powershell.exe -NoProfile -File scripts/Test-ReleaseScripts.ps1
```

The Windows script builds the tools and runs the core and desktop checks. Add `-GameDirectory "C:\path\to\Sandcastle"` to include a read-only installation probe. The Vortex tests require Node.js. Use the [desktop testing guide](DESKTOP.md) to run the manager separately.

```powershell
dotnet run --project src/SCMM.Desktop -c Release
```

## CLI exercises

```powershell
dotnet build tests/SCSE.Tests/SCSE.Tests.csproj -c Release
dotnet run --project tests/SCSE.Tests/SCSE.Tests.csproj -c Release --no-build
dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- plan 27471280 examples/manifests
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- plan-profile 27471280 examples/manifests examples/profiles/default.json
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- simulate-example 27471280 examples/manifests
```

If you have a local audit report, compare it with the catalog.

```powershell
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- verify-audit "C:\path\to\Sandcastle-Audit.json" compatibility/builds.json
```

A valid offline plan only means the manifest set is coherent. Live activation also requires matching fingerprints and explicit runtime approval. The example manifests and built-in lifecycle simulation are development fixtures, not playable mods.

After building the CLI, run the local package exercise.

```powershell
powershell.exe -NoProfile -File scripts/Exercise-OfflineVault.ps1
```

Try the signed catalog locally with a temporary key and a new cache directory.

```powershell
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- catalog-demo "local/catalog-demo-$([guid]::NewGuid())" compatibility/builds.json
```

Use Steam's Browse local files option to identify the folder, close Sandcastle, ensure Steam is not updating it, then run the read-only installation probe.

```powershell
$gameDir = Read-Host "Full path to the Sandcastle game folder"
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- probe-installation "$gameDir" compatibility/builds.json
```

Local deployment staging and synthetic rollback are described in [deployment rehearsal](DEPLOYMENT.md). The combined release has an additive installer and recovery journal.

See [runtime diagnostic and local dependency build](RUNTIME.md), [offline package vault](PACKAGES.md), [compatibility and update policy](COMPATIBILITY.md), [release policy](RELEASE.md), [manifest format](MANIFEST.md), and [draft SDK and profiles](SDK.md).

## Windows trial history

[UI trials](IN-GAME-UI.md), [runtime preparation](RUNTIME-PREPARATION.md), [loader trials](LOADER-TRIAL.md) and the [Vortex test record](VORTEX.md) document earlier development stages. Trial hotkeys and sample packages can differ from the released build.

For the original pre-release workflow, see [the tagged candidate procedure](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.10.0-preview/docs/RELEASE-CANDIDATE.md#developer-verification-and-packaging). It interacts with a real Steam installation and requires the corresponding private trial state. Use the offline checks above for routine changes.
