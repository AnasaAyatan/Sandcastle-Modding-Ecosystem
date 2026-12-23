# SCSE managed plugin developer exercise

This milestone is an actual managed assembly loader for trusted, original
SCSE developer plugins. It is **not yet an in-game runtime**, does not
install anything into Steam, and never authorizes gameplay. Sandcastle
does not need to be running. The exercise host targets .NET 10, while
the sample mod and shared SDK target .NET Standard 2.1. Porting the
host to the loader's CLR and validating game capabilities are separate
milestones.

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
See [the runnable original examples](../examples/managed/ExamplePlugins.cs).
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
code you authored or independently trust. No automatic execution of
downloads, no running in the desktop manager, and no in-game assembly
loading are provided. Constructors cannot be rolled back if they have
side effects; callbacks cannot be forcibly timed out or reliably unloaded.
Run this short-lived CLI separately from the game, not as a daemon.

## Next adapter milestones

1. Validate the .NET 6 BepInEx host compatibility without changing
   the public SDK contract, and build a separate verified capability gate.
2. Bind Unity main-thread lifecycle safely and verify game scene/menu
   transition events; do not infer a gameplay hook from a diagnostic log.
3. Implement versioned game-specific construction and asset capabilities,
   with read-only discovery first, explicit compatibility checks, and
   disposable-world regression trials before exposing mutations.
4. Integrate user-approved mod activation, save guards, recovery and the
   SCMM UI. Native game hooks and third-party in-game execution remain disabled.

The existing in-game draft preview and desktop inbox are independent of
this offline host. The previous milestone was locally verified with 226
core checks and 62 desktop checks; new managed host tests require Windows
verification of this commit.

## CLR 6 embedded sample preview

The explicit `EnableManagedPreview=true` developer build links the same
managed host and dependency/lifecycle sources into the existing BepInEx
adapter; it adds no new staged DLLs. It includes only the original locally
compiled sample resource. The separate CLR 6 build also validates shared
source compatibility; neither compile establishes live game compatibility.

This mode cannot be installed by the ordinary UI-preview trial command.
The special trial verifies the adapter mode, extracts the embedded
resource via read-only PE metadata, checks both entry-point metadata
records, and compares the exact resource hash with the locally built
source sample. The normal three-assembly stage/recovery inventory and
save snapshot gates still apply. There is no vault access or external
package path in the game adapter.

Prepare only after verifying the previous trial has been recovered:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Prepare-UiPreview.ps1 -GameDirectory "$gameDir" -PriorStage "$priorStage" -PriorTrial "$priorTrial" -LoaderZip "$zip" -ManagedPreview
```

Use the printed **Preparation** directory, a known offline UI demo vault
and the last verified pre/post-trial save snapshot. The existing trial
script accepts an explicit managed mode:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Invoke-UiTrial.ps1 -Action Start -SessionName managed-preview-trial-010 -Preparation "$prep" -Vault "$vault" -BaselineSnapshot "$previous" -ManagedPreview
# After READY, launch via Steam; remain at the title screen. F9 opens SCMM.
# Press F2 once inside the open panel; confirm the sample completion label.
# Close Sandcastle normally.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Invoke-UiTrial.ps1 -Action Finish -SessionName managed-preview-trial-010 -Preparation "$prep" -Vault "$vault" -ManagedPreview
```

The explicit key-release route uses the already tested Unity IMGUI
callback. The two original samples initialize, run, stop and request
unload synchronously within that callback; settings are fixed developer
sample values. It does not install game hooks, observe or mutate
construction state, persist plugins across frames, or activate external
mods. A second F2 press does not execute them again. The mode requires
the existing observed game fingerprint match, Windows x64, and CLR 6.

Finish first recovers the additive trial payload and verifies original
installation and non-log save bytes. The verifier correlates a single
structured sample record with the preflight run ID, staged adapter and
sample hashes, CLR major version, explicit trigger, exact ordered
lifecycle events, and absence of activation claims/errors. It never
loads the adapter or sample, and matching self-reported evidence is not
proof of general gameplay compatibility. Missing or failed evidence is
reported as a failure; all original trial artifacts remain available.

Phase 20 was verified locally: 237 core and 62 desktop checks, plus both
actual original managed assemblies executed successfully in the .NET 10
CLI. The CLR 6 managed preview is a **new developer trial candidate**;
compile, launch, F2 input, main menu, recovery and save comparison must
be checked on the actual Windows installation before promoting this
milestone. No public installation or arbitrary mod activation is authorized.

## Read-only scene observation (Phase 22 candidate)

The optional SDK interface `IModSceneContext` lets a trusted plugin register an
`Action<SceneObservation>` during Initialize or Start. Data consists of a
sequence, scene handle, name and origin (Synthetic or UnityGui). No Unity
object, pointer, writable property or construction API is exposed.

The dispatcher freezes registration when all selected plugins start, delivers
the observations on the owner thread in dependency order (registration order
within one plugin), and attempts reverse-order cleanup after an error.
Subscription tokens cancel future calls; all handlers are released on shutdown.
Each exercise is limited to 16 observations and eight subscriptions per mod,
with a 256-subscription global limit. Ordinary lifecycle exercises do not
advertise the scene capability. As with the managed host, this is a trusted
code contract, not a sandbox or general-purpose fault isolation.

The separate explicit managed preview now offers F1 and F2. In a fresh
`managed-preview-trial-011`, open the title-screen panel with F9, press F2 once
for the established sample lifecycle, then F1 once. F1 obtains the active
Unity scene's name and handle inside the observed IMGUI callback and invokes
the same original sample types with a single read-only observation. This is
a manually requested snapshot, **not** an automatic scene-loaded event.
No persistent mod, native method patch, gameplay or save write is enabled.

Finish using the same script and mode as Start. New managed-preview stages
advertise the additional bridge through metadata; the CLI then requires one
`scse.scene-observation.v1` log record, matching the existing preflight and
F2 evidence, adapter and sample hashes, CLR, sequence, exact events, and
scene payload. Old phase 21 stages do not require this new record. Finish
recovers the installation before checking evidence; matching evidence is
not attestation or permission to activate gameplay mods. Compile, actual
F1/F2 input, scene payload, recovery and save verification remain required
on the Windows test installation.
