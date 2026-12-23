# Draft SDK and mod profiles

The unified product is 0.10.0; the provisional API remains 0.1.0. Both SCSE and SCMM
share the product version. API versions describe the contract independently.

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
Profiles do not yet apply changes to a live game. The phase 3 vault persists an
explicit digest-based enabled selection, using the same dependency planner.
A later SCMM UI and game installer will share these models.

## Next boundaries

Game-version-specific adapters will implement capabilities behind the SDK rather
than exposing brittle internal types. Live compatibility gates must bind current
game fingerprints, approved adapter identity, package content hashes, verified
manifests and user-selected profile. The diagnostic-only adapter in Phase 5 can compare current files against an observed baseline but never activates gameplay. Runtime hook installation, game events,
discovery/activation of trusted third-party assemblies and save-backed validation
are not implemented in this phase. Do not designate any build as runtime-supported
yet.

## Managed developer exercise (next SDK milestone)

The original instance simulator is now also used by an actual, explicit
offline managed assembly exercise. See [managed mods](MANAGED-MODS.md)
for the new package descriptor, original source examples, configuration
interface, exact review digest and execution restrictions. This exercise
does not run inside Sandcastle and is not a security sandbox. Native game
capabilities and loader CLR integration remain separate.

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

Capability availability is explicit. No retained native game references,
automatic scene-change events or construction modifications are provided.
The synchronous dispatcher invokes subscribers only after startup succeeds,
rejects late registration and foreign-thread operations, and always releases
handlers at cleanup. See [managed mods](MANAGED-MODS.md) for limitations and
the title-screen-only F1/F2 developer trial.
