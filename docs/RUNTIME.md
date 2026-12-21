# Phase 5: runtime diagnostic candidate (v0.5.0)

## Architecture choice

Audit: Steam 3216520, build 27471280, Unity 6000.4.10f1, IL2CPP, Windows AMD64.
Use BepInEx 6 Unity IL2CPP x64 as the candidate loader rather than inventing a
native injector. The official IL2CPP installation guide identifies Windows x64
as the correct download variant. Current IL2CPP BasePlugin and project source
show an entry point Load() and net6.0 target. One external Sandcastle MCP project
reports testing BE build 793 with the Windows game under Proton; that is
community evidence, not proof of our Windows installation's compatibility or
permission to redistribute. BepInBuilds also lists newer build 794; newer is not
automatically safer.

References:
- https://docs.bepinex.dev/master/articles/user_guide/installation/unity_il2cpp.html
- https://docs.bepinex.dev/master/articles/dev_guide/plugin_tutorial/2_plugin_start.html
- https://builds.bepinex.dev/projects/bepinex_be
- https://github.com/BepInEx/BepInEx/blob/master/Runtimes/Unity/BepInEx.Unity.IL2CPP/BasePlugin.cs
- https://github.com/BepInEx/BepInEx/blob/master/Runtimes/Unity/BepInEx.Unity.IL2CPP/BepInEx.Unity.IL2CPP.csproj
- https://github.com/lawless-m/Sandcastle-mcp

The SCSE.Runtime library targets netstandard2.1. It is shared by the .NET 10
CLI and the optional .NET 6 diagnostic adapter. The adapter references only
locally obtained BepInEx assemblies and the original SCSE library/SDK, no
proprietary Unity or Sandcastle interop files. The .NET 6 target is selected
for host compatibility, not a requirement to downgrade the project's .NET 10
SDK. .NET 6 is out of support; do not depend on it as a standalone security-
supported environment. The loader owns its CLR, and future loader target changes
require a new build validation.

## Read-only current installation preflight

An old audit may no longer match reality. Run against the current game files
while the game is closed and Steam is idle:

```powershell
$gameDir = Read-Host "Full path to the Sandcastle game folder"
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- probe-installation "$gameDir" compatibility/builds.json
```

This requires the game below steamapps/common, reads appmanifest_3216520.acf
with bounded strict ACF parsing, checks app ID, install name, installed flags,
target build and progress fields if present. It hashes five fixed files, verifies
AMD64 PE32+ headers for the three executables/libraries, rejects reparse paths,
and rereads the manifest. It does not modify files, follow paths embedded in
the manifest, use the network, inspect saves, or load any game binaries.
Files are opened read-only; normal Windows sharing can temporarily block or
fail when a concurrent updater has opened them. The probe is observational,
not an atomic snapshot, and does not block all possible concurrent filesystem
changes. It cannot verify arbitrary local files or detect all third-party
modified assets; changes outside the five fingerprints are not checked.

Successful match: BaselineMatches=true, Status="disabled-unverified",
RuntimeEnabled=false. A mismatch or unavailable path returns exit 2 and
does not enable runtime. Unknown builds are expected after Steam updates.

A separately authenticated Phase 4 catalog can be used with
`probe-installation-signed <game-directory> <cache-directory> <trusted-public-key.pem>`.
All signed and unsigned observation paths remain runtime-disabled. No production
key or feed is provisioned. The in-game candidate intentionally uses only the
embedded observed baseline in this phase; live signed catalog enforcement is
future work.

## Optional local compilation (NOT installation)

Do not extract BepInEx into Steam yet. Obtain the official candidate archive
`BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip` from BepInBuilds.
Keep it in the ignored local/ folder. We do not yet have a publisher-provided
checksum pinned in this project; recording a local SHA-256 makes subsequent
comparisons reproducible, not proof of authenticity.

```powershell
$zip = Read-Host "Full path to the official build 793 ZIP"
Get-FileHash -LiteralPath $zip -Algorithm SHA256
$loaderRoot = Join-Path (Get-Location) "local/bepinex-be793-$([guid]::NewGuid())"
Expand-Archive -LiteralPath $zip -DestinationPath $loaderRoot
dotnet build src/SCSE.BepInEx/SCSE.BepInEx.csproj -c Release --source https://api.nuget.org/v3/index.json "-p:BepInExRoot=$loaderRoot"
```

The .NET 10 SDK may restore Microsoft's .NET 6 targeting packs from the explicit
NuGet source if missing. No game files copied, no executable started, no mod
installed. Only use the official loader archive, not an arbitrary ZIP. Do not
copy build outputs into the installed game yet. CI tests the shared preflight
using synthetic installation fixtures; compile against actual BepInEx assemblies
and isolated launch compatibility must be verified separately.

The candidate plugin has only a BepInEx diagnostic entrypoint. Its Load()
logs a structured result from the same read-only probe with an embedded
observed catalog. It never installs Harmony patches, calls Unity gameplay
types, registers components, reads/writes saves, or loads third-party mods.
Its own successful invocation would demonstrate only that the entrypoint ran.

## Phase 10: evidence and preparation

See [runtime preparation](RUNTIME-PREPARATION.md) for the current build and
stage workflow, private installation inventory, and v2 diagnostic evidence.
The earlier event schema is not accepted by the new evidence verifier.

## Required next gate

Before actual game launch, confirm the developer/publisher's applicable modding
terms and permissions, establish a test installation and save isolation, validate
the exact loader archive and plugin build, and plan clean rollback. A loader can
initialize before SCSE runs and may itself crash or create files; SCSE cannot
prevent or repair that. Confirm ordinary vanilla launch, BepInEx-only launch and
diagnostic-only launch separately. Do not declare compatibility based on logged
hashes alone. The live game API, save protection, UI and mod activation remain
disabled.
