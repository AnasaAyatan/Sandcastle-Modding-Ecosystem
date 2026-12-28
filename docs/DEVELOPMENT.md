# Build and test on Windows

Use this guide when developing SCSE or SCMM. To play with the packaged preview, use the [installation guide](RELEASE-CANDIDATE.md).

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

Local deployment staging and synthetic rollback are described in [deployment rehearsal](DEPLOYMENT.md). The combined preview has an additive installer and recovery journal.

See [runtime diagnostic and local dependency build](RUNTIME.md), [offline package vault](PACKAGES.md), [compatibility and update policy](COMPATIBILITY.md), [release policy](RELEASE.md), [manifest format](MANIFEST.md), and [draft SDK and profiles](SDK.md).

## Windows trial history

[UI trials](IN-GAME-UI.md), [runtime preparation](RUNTIME-PREPARATION.md), [loader trials](LOADER-TRIAL.md) and the [Vortex test record](VORTEX.md) document earlier development stages. Trial hotkeys and sample packages can differ from the released build.

For the original pre-release workflow, see [the tagged candidate procedure](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.10.0-preview/docs/RELEASE-CANDIDATE.md#developer-verification-and-packaging). It interacts with a real Steam installation and requires the corresponding private trial state. Use the offline checks above for routine changes.
