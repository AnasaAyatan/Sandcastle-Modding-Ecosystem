# Building a managed SCSE plugin

Use the .NET Standard 2.1 SDK for plugin code. The offline exercise runs in the .NET 10 CLI with the game closed. The public preview loads explicitly approved profiles through the BepInEx adapter on the tested Steam build. A successful CLI run alone cannot verify in-game behavior.

## Quick exercise

Close the game. In the repository, run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Verify-Development.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Exercise-ManagedMods.ps1
```

The script compiles original local sample code, creates a fresh offline
vault and two ZIPs, enables the core and dependent extension, sets an
example greeting, reviews the exact plan, and asks you to explicitly
approve execution with RUN. `-PrepareOnly` builds and reviews without loading
any code. No existing vault is overwritten. The two samples log start and
stop messages; the core reads its validated text setting. The result
reports runtime disabled because no plugin is loaded into Sandcastle.

## Managed package schema 1

Use the existing archive and manifest rules. For the initial offline
exercise, each selected package must contain:

```text
manifest.json
payload/
  scse-plugin.json
  plugin.dll
  scmm.settings.json   (optional)
  README.txt           (optional)
```

The descriptor is deliberately strict and limited to an exact managed
entry type:

```json
{
  "schemaVersion": 1,
  "entryType": "MyCompany.MyMod.Plugin"
}
```

The DLL is a regular portable IL assembly with a public, concrete,
non-generic top-level entry type directly implementing `IModPlugin`,
a public zero-argument constructor, and a reference to the matching
`SCSE.Sdk`. Build a .NET Standard 2.1 project referencing the SDK.
See [the example plugins](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/main/examples/managed/ExamplePlugins.cs).
Do not bundle SCSE.Sdk, BepInEx, Unity, other game files, or additional
DLLs in a package. The initial host supports one entry DLL per mod and
SDK/framework references only. Native imports, module initializers,
additional DLLs, multi-module assemblies and native/mixed-mode assemblies
are rejected. Assets may be archived, but are not loaded by this exercise.
Constructors must be side-effect free; reserve setup for Initialize.

```csharp
using Sandcastle.Mods.Sdk;

namespace MyCompany.MyMod;

public sealed class Plugin : IModPlugin
{
    private IModContext? context;
    public void Initialize(IModContext value)
    {
        context = value;
        if (value is IModConfigurationContext settings &&
            settings.TryGetSetting("greeting", out var greeting))
            value.Log(ModLogLevel.Information, "Greeting: " + greeting);
    }
    public void Start() => context?.Log(ModLogLevel.Information, "Started.");
    public void Stop() => context?.Log(ModLogLevel.Information, "Stopped.");
}
```

The optional additive configuration interface provides an immutable snapshot
of validated effective settings for that plugin only. Existing plugins
using the original IModContext contract remain source compatible.
Stop must tolerate partially initialized plugins, and all callbacks
and context logging must remain synchronous in this host.

## Review and execution

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- managed-review "$vault" 27471280
# Only after reviewing the exact locally trusted plan:
dotnet run --project src/SCMM.Cli -c Release --no-build -- managed-exercise "$vault" 27471280 "$reviewedSha256" --confirm-trusted-code
```

Review never loads a plugin assembly. It captures a bounded byte snapshot
of each selected archive while the vault is locked, verifies the archive
SHA-256 and the existing manifest, dependency and configuration policy,
inspects managed PE metadata, and binds the review digest to the exact
host/SDK/core/infrastructure hashes, .NET runtime version, vault key,
profile revision, target build, ordered archives, entry assemblies, and
effective settings digests. Settings plaintext is not included in the
review output. The host supports 1–32 managed packages, a 16 MiB archive
limit per package, 4 MiB DLL limit and 32 MiB total DLL limit. Use a
dedicated offline profile; a mixed data-only and managed selection is
rejected in this initial exercise.

Execution requires the same review digest, a fresh independent capture
with identical evidence, the explicit trusted-code flag and a closed
game. Each assembly loads from verified memory bytes in a separate
collectible AssemblyLoadContext; the matching SDK is shared and only the
framework's own assembly directory is used for framework reference
resolution. The host validates all entry types before constructing
plugins. Lifecycle calls follow dependency order and Stop runs in reverse
order even after initialization/start errors. Collectible contexts request
unload; arbitrary plugin code can prevent actual collection. No vault
locks are held while invoking code. A successful exercise is not proof of
live game compatibility. It makes no changes to the selected vault.

**Trust boundary:** managed plugins are arbitrary programs running with the
CLI user's privileges. Metadata checks, separate load contexts, an exact
hash and reviewed plan are not a security sandbox. Code can still call
framework APIs, write files, access the network, execute native code through
other mechanisms, start threads or terminate the process. Only execute
code you authored or independently trust. Review the DLLs and approve the snapshot in the desktop manager. The game loads that snapshot on a subsequent matching launch. Keep constructors free of side effects and make Stop safe after partial initialization.

## Scene observations

Register through `IModSceneContext` during Initialize or Start when the capability is available. The [SDK guide](SDK.md) demonstrates subscription and cleanup. The original [developer trial procedures](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/main/docs/MANAGED-TRIAL-HISTORY.md) are preserved for reference.
