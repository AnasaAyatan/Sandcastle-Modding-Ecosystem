# Sandcastle Modding Ecosystem (SCSE + SCMM)

## Unified runtime release candidate

The first practical release combines the SCSE managed plugin SDK and SCMM's
in-game library with a standalone archive/profile/settings manager. A newly
approved immutable profile can run managed plugins across the game session,
with scene observations, dependency-ordered startup and reverse cleanup.
The compatibility gate fails closed on unknown game binaries. Building-piece
APIs, asset injection, native hooks and Nexus integration are deferred beyond
this first scoped candidate. See [combined release candidate](docs/RELEASE-CANDIDATE.md)
for installation, recovery and current limitations. **The owner completed the Windows title-screen runtime trial. Public release
remains pending distribution and licensing approval.** The legacy developer trials below remain
available as diagnostics rather than prerequisites for new features.


**Version 0.10.0 — Developer preview: offline manager, diagnostic loader and in-game draft workflows. Not a public installable game mod.**

One independent project and one future mod distribution containing two coordinated components:

* **SCSE** — Sandcastle-specific plugin/API and compatibility layer, intended to sit on an established Unity IL2CPP loader.
* **SCMM** — integrated mod management, intended to share SCSE's compatibility policy, profile data and version.

This source milestone implements a strict mod manifest reader, deterministic dependency and conflict planner, offline compatibility catalog/audit comparison, CLI, draft SDK contracts, trusted-instance lifecycle simulation, explicit mod profiles, a content-addressed offline ZIP package vault, signed compatibility catalog verification, rollback-resistant local caching, an explicit bounded HTTPS metadata downloader, and executable regression tests. Subsequent developer trials exercised BepInEx 794, the diagnostic plugin, and an F9 in-game preview with keyboard navigation. New proposal workflows support offline review and explicit application via the CLI or the desktop draft inbox; trial verification is still required. See [in-game UI](docs/IN-GAME-UI.md). Phase 5 adds a read-only current-installation probe and the source for a diagnostic-only BepInEx 6 IL2CPP adapter. No game hooks or mods are activated. The optional adapter has been compiled against a real loader locally, but remains pending isolated runtime validation. Phases 5.1–5.2 add local staging and a persistent synthetic deployment/rollback laboratory. Phases 6–10 add a Windows standalone interface with automated verification, named profiles, and explicit atomic version replacement and validated, per-profile configuration, verified save-folder snapshots and recovery to fresh offline folders, and runtime-evidence correlation; game events, public deployment, live save integration and production update publishing remain future work. No proprietary game files are included.

## Managed SCSE developer exercise

The toolkit now includes an explicit offline managed-plugin host using
real local DLLs, verified package review, dependency-ordered lifecycle
and validated configuration. It is not a sandbox or a live game loader.
A distinct opt-in CLR 6 embedded sample preview is now available for local
developer validation through BepInEx; it does not load external packages.
See [managed mods and instructions](docs/MANAGED-MODS.md). Run only original
or independently trusted code while Sandcastle is closed.

## Optional Vortex support candidate

See [Vortex integration](docs/VORTEX.md) for the separate, locally built game
extension, exact-loader dependency and deployment/purge acceptance test. The
main combined framework archive is unchanged. Native Vortex 2.11.0 deployment,
F9 startup and purge were verified on Steam build 27471280; generated loader
files remain after purge. See the linked acceptance result for exact limits.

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

Steam 3216520; build 27471280; Unity 6000.4.10f1; Windows x64; IL2CPP. Fingerprints are in `compatibility/builds.json`. Matching them is not runtime verification.

## Build and run (Windows PowerShell)

Use .NET SDK 10.0.404 or a compatible patch in that feature band. The core targets .NET Standard 2.1 to reduce coupling to the standalone manager; future loader targets will be selected after native runtime validation.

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

A valid plan only means the manifest set is coherent. Runtime is always disabled in this prototype. The example manifests and built-in lifecycle simulation are development fixtures, not playable mods.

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

Local deployment staging and synthetic rollback are described in [deployment rehearsal](docs/DEPLOYMENT.md). No actual installer is provided.

See [runtime diagnostic and local dependency build](docs/RUNTIME.md), [offline package vault](docs/PACKAGES.md), [compatibility and update policy](docs/COMPATIBILITY.md), [release policy](docs/RELEASE.md), [manifest format](docs/MANIFEST.md), and [draft SDK and profiles](docs/SDK.md).

## Project status

Unofficial project. Game-specific runtime authorization and public distribution/licensing review remain pending. The source repository is private and is not intended for Nexus installation. A public source license must be selected by the project owner before public release.
