# Draft SDK and mod profiles

SCSE 0.11.0 keeps plugin API 0.1.0 and adds the optional frame callback described below. Build against the included SCSE.Sdk.dll. Plugins using the new interface require SCSE 0.11 or later.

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
