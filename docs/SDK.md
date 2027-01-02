# Draft SDK and mod profiles

SCSE 0.12.0 keeps plugin API 0.1.0 and the SDK assembly binding. Build against the included SCSE.Sdk.dll. Plugins referencing the new gameplay interface require SCSE 0.12 or later.

## Lifecycle contract

SCSE.Sdk targets .NET Standard 2.1. It exposes IModPlugin (Initialize, Start, Stop)
and IModContext (ID, API version and tagged logging). No Unity or game assemblies
are referenced. Initialize/Start are synchronous in the simulation. Stop must
tolerate partial initialization; it should release resources owned by a plugin.
The simulator requires an exact validated load plan and a set of trusted,
preconstructed plugin instances. It prevents duplicate instance reuse. It invokes
plugins in dependency order and always attempts reverse-order cleanup, including
one that throws while initializing or starting. A cleanup failure does not stop
later cleanup attempts. Simulation results never authorize actual runtime loading.

The built-in examples are not a security sandbox; arbitrary native or managed
plugins can run arbitrary code if invoked. Do not pass untrusted assemblies or
instances into this simulator. It cannot enforce a timeout, reverse arbitrary
side effects, or guarantee cleanup after process termination. Context logging is
intended for the synchronous lifecycle only, not background tasks. Simulation
records at most 100 log entries per context, each capped at 512 characters.

## Profiles

A profile is a local JSON object containing schemaVersion (1), id, and enabled
(array of unique mod IDs). ID naming follows manifest rules. Empty enabled means
vanilla. The planner selects only explicit IDs; it does not silently enable
dependencies or select among ambiguous installed versions. A missing dependency,
conflict, incompatible build/API or ambiguous selected version blocks the plan.
SCMM stores selections by archive digest. Editing a profile does not change a running session. Publish the game view and approve the selected snapshot in the desktop manager before restarting.

## Try the SDK

Read the [managed package guide](MANAGED-MODS.md) and [example source](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/main/examples/managed/ExamplePlugins.cs). From a Windows checkout, run the following command with the game closed to build the two sample packages and review their plan without executing the plugins.

```powershell
powershell.exe -NoProfile -File scripts/Exercise-ManagedMods.ps1 -PrepareOnly
```

The CLI exercises plugins in a separate .NET 10 process. In the released adapter, BepInEx hosts the managed session in the game. SCSE starts an explicitly approved profile after a matching game check and an observed scene. F2 in the open panel stops the session for that launch.

## Optional read-only scene observation

The experimental `IModSceneContext` capability extends `IModContext` without
requiring earlier plugins to implement a new method. Example:

```csharp
private IDisposable? observation;
public void Initialize(IModContext context)
{
    if (context is IModSceneContext scenes)
        observation = scenes.SubscribeSceneObserved(scene =>
            context.Log(ModLogLevel.Information, scene.SceneName));
}
public void Start() { }
public void Stop() => observation?.Dispose();
```

The released adapter observes the active scene on the UI thread after startup and again when the observed handle or name changes. This is a read-only snapshot. It exposes no Unity objects or writable game state. The offline simulator can supply synthetic observations. Dispose of subscriptions during cleanup.

## Gameplay observations in 0.12

Build with the 0.12 SDK, keep the manifest API at 0.1.0 and list SCSE 0.12 or later as a requirement. The desktop simulator can omit this capability. Register during Initialize or Start and dispose the returned token in Stop.

~~~csharp
private IDisposable? gameplay;
private string? lastTool;
public void Initialize(IModContext context)
{
    if (context is IModGameplayContext game)
        gameplay = game.SubscribeGameplay(state =>
        {
            string tool = state.ActiveItemType ?? "none";
            if (lastTool == tool) return;
            lastTool = tool;
            context.Log(ModLogLevel.Information, "Active item: " + tool);
        });
}
public void Start() { }
public void Stop() => gameplay?.Dispose();
~~~

GameplaySnapshot contains immutable copies of the observed values.

| Member | Meaning |
| --- | --- |
| Phase, IsPaused | Game phase label and pause flag, including title-screen observations. |
| ActiveItemType | Type name reported by the held item, or null when unavailable. |
| ActionPhase, DragPhase | Current interaction phase labels. Both can be null while controls are unavailable. |
| CursorPosition | Nullable System.Numerics.Vector3 copied from the game's cursor position. Missing or nonfinite values produce null. |

The adapter reads public members from the local generated wrappers on the Unity thread up to ten times per second, only while F8 is visible or a plugin subscribes. It sends the first sample and subsequent changes in dependency order. Short actions can fall between samples. Cursor movement alone can trigger delivery. A sample does not confirm that a construction operation succeeded.

Each plugin may register eight gameplay callbacks within the session limit of 256. A throwing callback stops the managed session and triggers reverse cleanup. An unavailable game binding disables the feed for the launch and records scse.gameplay.unavailable in the BepInEx log. The first successful reading records scse.gameplay.ready. Check F9 then F8 to see the latest state.

## Interaction transitions (development branch; not in 0.12.0)

The optional `IModInteractionContext` is an additive capability for new plugins built against this development SDK. Require a release containing it before redistribution. The SDK assembly identity and manifest API remain unchanged.

~~~csharp
private IDisposable? interaction;
public void Initialize(IModContext context)
{
    if (context is IModInteractionContext events)
        interaction = events.SubscribeInteraction(change =>
        {
            if ((change.Changes & GameplayChangeKind.ActionPhase) != 0)
                context.Log(ModLogLevel.Information,
                    "Observed action phase: " + change.Current?.ActionPhase);
        });
}
public void Start() { }
public void Stop() => interaction?.Dispose();
~~~

- The first sample is `Available`; loss of the observed game, scene change or a binding failure invalidates the previous sample with `Unavailable` when there was a previous sample. A restored feed begins with a fresh baseline.
- Subsequent transitions combine flags for changed phase, pause, active item, action phase and drag phase. Cursor-only updates stay on the existing raw gameplay feed. Previous includes the most recent raw sample, not just the previous transition.
- Callbacks run synchronously on the owner thread in dependency order within each feed (raw callbacks before transition callbacks). Registration is limited to eight per plugin and 256 for this feed. Dispose the token to cancel it.
- For live discovery, open F9 → F8 in a disposable world. The adapter records up to 100 `scse.gameplay.transition` lines per launch (labels and pause state only, no coordinates or save data). Closing F8 resets the diagnostic baseline, not the plugin feed. The log is evidence of observed labels, never proof of a successful placement.
- This is observation, not a synchronous game hook or proof of successful placement. Do not interpret a drag/action label as a completed build, or use the cursor to infer a constructed object. Fast changes can be missed between samples. No item, asset, physics or world mutation is exposed.

## Per-frame updates in 0.11

The live host offers an optional capability through the existing plugin context.
Keep a token field in your plugin. Register once during Initialize or Start.

```csharp
private IDisposable? updates;
public void Initialize(IModContext context)
{
    if (context is IModFrameContext frames)
        updates = frames.SubscribeFrame(frame =>
        {
            if (frame.Sequence == 1)
                context.Log(ModLogLevel.Information, "First update received.");
        });
}
public void Start() { }
public void Stop() => updates?.Dispose();
```

Each Unity Update after startup sends one immutable value. Sequence starts at
one. Elapsed is zero on the first frame and then measures wall time between
callbacks. It can include pauses. It is unsuitable for physics integration.
The event also runs at the title screen and with F9 closed. Dispatch is
synchronous on the Unity thread in dependency order. Each plugin can register
up to eight callbacks. Keep them short. Exceptions stop the session in reverse
dependency order. Disposal cancels a callback. The offline simulator may omit
this capability.

The SDK assembly binding stays at 0.10.0.0 for existing binaries. Compile
plugins that reference IModFrameContext with the 0.11 SDK and distribute them
only to users of that version or later. API 0.1.0 remains the manifest baseline.
