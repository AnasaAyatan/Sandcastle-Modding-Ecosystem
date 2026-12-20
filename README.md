# Sandcastle Modding Ecosystem (SCSE + SCMM)

**Version 0.1.0 — Phase 1 offline development prototype. Not an installable game mod.**

One independent project and one future mod distribution containing two coordinated components:

* **SCSE** — Sandcastle-specific plugin/API and compatibility layer, intended to sit on an established Unity IL2CPP loader.
* **SCMM** — integrated mod management, intended to share SCSE's compatibility policy, profile data and version.

This source milestone implements a strict mod manifest reader, deterministic dependency and conflict planner, offline compatibility catalog/audit comparison, CLI and executable regression tests. It neither loads nor changes the game. The actual BepInEx runtime adapter, SDK lifecycle, UI, asset installation, save backup, recovery and signed update service are future work. No proprietary game files are included.

## Target installation observed

Steam 3216520; build 27471280; Unity 6000.4.10f1; Windows x64; IL2CPP. Fingerprints are in `compatibility/builds.json`. Matching them is not runtime verification.

## Build and run (Windows PowerShell)

Use .NET SDK 10.0.404 or a compatible patch in that feature band. The core targets .NET Standard 2.1 to reduce coupling to the standalone manager; future loader targets will be selected after native runtime validation.

```powershell
dotnet build tests/SCSE.Tests/SCSE.Tests.csproj -c Release
dotnet run --project tests/SCSE.Tests/SCSE.Tests.csproj -c Release --no-build
dotnet build src/SCMM.Cli/SCMM.Cli.csproj -c Release
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- plan 27471280 examples/manifests
```

Audit comparison, using the report already created on your own machine:

```powershell
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- verify-audit "C:\path\to\Sandcastle-Audit.json" compatibility/builds.json
```

A valid plan only means the manifest set is coherent. Runtime is always disabled in this prototype. The examples are metadata fixtures, not playable mods.

See [compatibility and update policy](docs/COMPATIBILITY.md), [release policy](docs/RELEASE.md), and [manifest format](docs/MANIFEST.md).

## Project status

Unofficial project. Game-specific runtime authorization and public distribution/licensing review remain pending. The initial source package is not publicly published and is not intended for Nexus installation. A public source license must be selected by the project owner before public release.
