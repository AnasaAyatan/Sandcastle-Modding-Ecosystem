# Sandcastle Modding Ecosystem (SCSE + SCMM)

## Version 0.10.0 — combined framework preview

SCSE and SCMM are one unofficial project: a managed plugin SDK and runtime,
an F9 in-game manager, and a standalone package/profile/settings manager.
The Windows title-screen managed runtime and optional Vortex 2.11.0 deployment
and purge trials are complete for Steam build 27471280 and BepInEx 794.

* **SCSE:** dependency-ordered initialization/start, reverse cleanup, read-only
  scene observation, logging and validated configuration for trusted plugins.
* **SCMM:** archive vault, named profiles, dependency/conflict planning, settings,
  in-game drafts, offline review/approval and save snapshot/recovery tooling.
* **Optional Vortex support:** game discovery, loader/framework installation
  and purge; Vortex owns deployment, SCMM owns runtime mod approval.

Unknown or changed game builds block managed activation. Native construction
hooks, custom assets/maps and Nexus API installation are not implemented.
See [public preview preparation](docs/PUBLIC-PREVIEW.md),
[installation/recovery](docs/RELEASE-CANDIDATE.md),
[SDK](docs/SDK.md) and [Vortex](docs/VORTEX.md).
Original source is MIT-licensed; public distribution review remains pending.

## Standalone SCMM preview

```powershell
dotnet build src/SCMM.Desktop/SCMM.Desktop.csproj -c Release
dotnet run --project src/SCMM.Desktop/SCMM.Desktop.csproj -c Release --no-build
```

Run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Verify-Development.ps1` for the complete offline development checks, including the desktop graphical event suite. Add `-GameDirectory "C:\path\to\Sandcastle"` to also perform the read-only observed-build probe.

See [runtime preparation](docs/RUNTIME-PREPARATION.md), [save protection](docs/SAVE-PROTECTION.md), [mod settings](docs/MOD-SETTINGS.md) and [desktop preview](docs/DESKTOP.md) for the local verification walkthrough.
This desktop app writes only to explicitly chosen offline vaults, synthetic labs or fresh save-copy destinations.
It never launches Sandcastle or enables runtime mods.

## Target installation observed

Steam 3216520; build 27471280; Unity 6000.4.10f1; Windows x64; IL2CPP. Fingerprints are in `compatibility/builds.json`. A fingerprint match alone is not runtime verification; live support was observed for the explicitly approved test profile on the stated build.

## Build and run (Windows PowerShell)

Use .NET SDK 10.0.404 or a compatible patch in that feature band. The core targets .NET Standard 2.1; the runtime adapter targets .NET 6 for the reviewed BepInEx IL2CPP host; the standalone tools target .NET 10.

```powershell
dotnet build tests/SCSE.Tests/SCSE.Tests.csproj -c Release
dotnet run --project tests/SCSE.Tests/SCSE.Tests.csproj -c Release --no-build
dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- plan 27471280 examples/manifests
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- plan-profile 27471280 examples/manifests examples/profiles/default.json
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- simulate-example 27471280 examples/manifests
```

Audit comparison, using the report already created on your own machine:

```powershell
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- verify-audit "C:\path\to\Sandcastle-Audit.json" compatibility/builds.json
```

A valid offline plan only means the manifest set is coherent. Live activation also requires matching fingerprints and explicit runtime approval. The example manifests and built-in lifecycle simulation are development fixtures, not playable mods.

Try the local, non-game package workflow after building the CLI:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Exercise-OfflineVault.ps1
```

Try the signed catalog demonstration using an ephemeral key (no network or game access; use a new cache directory for each run):

```powershell
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- catalog-demo "local/catalog-demo-$([guid]::NewGuid())" compatibility/builds.json
```

Use Steam's Browse local files option to identify the folder, close Sandcastle, ensure Steam is not updating it, then run the current installation probe:

```powershell
$gameDir = Read-Host "Full path to the Sandcastle game folder"
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- probe-installation "$gameDir" compatibility/builds.json
```

Local deployment staging and synthetic rollback are described in [deployment rehearsal](docs/DEPLOYMENT.md). The combined candidate has an additive installer and recovery journal.

See [runtime diagnostic and local dependency build](docs/RUNTIME.md), [offline package vault](docs/PACKAGES.md), [compatibility and update policy](docs/COMPATIBILITY.md), [release policy](docs/RELEASE.md), [manifest format](docs/MANIFEST.md), and [draft SDK and profiles](docs/SDK.md).

## License and status

Original project source and documentation are available under the
[MIT License](LICENSE). Game and dependencies retain their own terms.
This is an independent, unofficial project; public distribution review
remains pending. The developer trial documentation is retained for audit
history. A standalone offline tool is not evidence of live gameplay support.
