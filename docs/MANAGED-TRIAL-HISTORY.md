# Managed plugin trial history

> These instructions describe earlier developer builds. In the [released preview](../README.md), F2 in the open panel stops the running profile. To author a plugin, use the [current guide](MANAGED-MODS.md).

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
