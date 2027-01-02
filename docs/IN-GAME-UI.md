# In-game SCMM development history

> Use the [current controls](RELEASE-CANDIDATE.md#next-launch) for current builds. These notes cover past test builds. In the [public preview](../README.md), F9 toggles the manager and F2 stops the running session while the panel is visible.

## 0.12 gameplay preview

Start at the title screen on Steam build 27471280 with BepInEx 794. F9 then F8 displays the sampled phase, pause flag and held item type even with an empty profile. A successful first sample writes **scse.gameplay.ready**. If a public game binding has changed, **scse.gameplay.unavailable** records the exception category and the reader stops for that launch.

For a separate gameplay check, back up your saves and use a new disposable beach. Pick up a tool, put it down, then pause and resume. Check how the displayed item and pause flag change. With the newly compiled managed sample approved, the extension also logs item changes. The automatic Windows tests use simulated objects. Confirm these readings on the target installation before relying on them.

## 0.11 preview navigation

The tester reported that the guided title-screen test worked. The requested sequence was **F9** to open SCMM, **F7** for Profiles, **F8** for Compatibility, **F6** for Library, **F1** for Next launch and **F9** to close. This is a manual report. The session summary was unavailable for independent checks of deployment, runtime activity and save changes.

### Check persistence separately

From a current checkout on Windows, close Sandcastle and run the monitor. It checks the deployed 0.12.0 GitHub release and BepInEx 794, backs up the save folder, and guides three title-screen launches. Keep existing worlds closed.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-SandcastleLive.ps1 -Mode Restart
```

| Launch | What SCSE should start | Action in SCMM |
| --- | --- | --- |
| 1 | Both samples, with the desktop greeting | Open F9 then F1. Select the core and click **Default** under Greeting. Select the extension, press **F10** to turn it off, then **F11** twice. Quit normally. |
| 2 | Core only, with its default greeting | Open F9 then F1, click **Desktop defaults**, press **F11** twice and quit. |
| 3 | Both samples, with the original greeting | Open F9 then F6 and check the Library. Quit normally. |

The monitor compares the saved choices with startup records from three distinct game processes. A pass requires the expected mod IDs in dependency order, the greeting actually read by the core, and the same desktop approval throughout. The private `restart-summary.json` includes save comparisons for each exit. A change to world files or the directory list stops the test. Preferences and profile changes appear separately.

If the approved profile differs, the monitor offers **SAMPLES** to build a separate test vault using the .NET 10 SDK. The desktop then shows the DLLs for approval. Approving the test vault replaces the current runtime approval and resets its next-launch overrides. Record any custom choices first. After testing, you can reapprove your usual vault and reapply those choices. For an interrupted test using the sample approval, **Desktop defaults** and **F11** twice restore the initial sample selection for the next launch.

## Earlier development trials

The first live SCSE diagnostic trial on Steam build 27471280 succeeded.
The UI is the next independently tested capability. Do not copy Sandcastle
art, assets, scenes or menu layouts. Build an original SCMM interface and
use only technically justified integration points. No construction, physics,
input interception, save writes or gameplay hooks are required for the
initial title-menu preview.

## Read-only discovery

Unity has multiple UI frameworks; select a compatible surface only after
examining the actual generated interop metadata rather than assuming that
particular Unity APIs survived stripping. The Windows CLI can inspect local
quarantined generated references without loading the code:

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- inspect-ui-interop "$PWD\local\diagnostic-trial-004\quarantine\BepInEx\interop"
```

The report lists a fixed set of Unity modules and type/method-name checks,
plus up to 60 candidate menu type names from Assembly-CSharp if available.
Method names are not validated signatures; the report cannot prove that an
API is callable or that a scene contains those types. Missing modules or
types are reported, malformed managed metadata is rejected, and game files
are not modified. Keep the full generated assemblies private; do not commit
the interop directory or use it as a redistributable dependency.

A likely first proof is a self-contained Unity UI preview limited to the
confirmed menu context. Test component registration and rendering
independently, with a close control and no game input interception or
persistent changes. Choose a native Unity UI or UI Toolkit approach for
the finished manager if supported; immediate-mode GUI is an optional
developer preview only, not the final design. Verify the exact API and
scene before installing it; unknown game builds must not activate
game-dependent UI features. Retain the separate offline recovery manager.

## Local developer visual prototype

The actual metadata audit found all nine reviewed Unity modules and three
menu candidate type names. The verified first SCSE launch preserved all
non-log save files. The new visual prototype is an explicit build mode
(`EnableUiPreview=true`), compiled locally against the private generated
interop DLLs from trial 004. The default adapter remains diagnostic-only.
BepInEx registers an injected MonoBehaviour; IMGUI renders a small Mods
launcher and a read-only Overview/Compatibility panel with Close and
Hide controls. No game-specific class references or Harmony patches,
cursor changes, input hooks, world operations or vault writes are made.

This is a developer test, not verified title-scene integration. The launcher
may be visible during startup scenes and in other scenes until activated,
so test only at the title menu and never load a world. After the operator
opens the panel, any active scene-handle change permanently dismisses it.
The preview is gated at initialization on the exact observed game build,
Windows x64, and successful preflight. Game updates remain fail-closed.
No proprietary assemblies are committed or included in release artifacts.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Prepare-UiPreview.ps1 -GameDirectory "$gameDir" -PriorStage "$stage" -PriorTrial "$priorTrial" -LoaderZip "$zip"
```

The preparation script repeats the previous diagnostic evidence verification,
verifies the loader ZIP fingerprint, compiles using genuine local references,
creates a separated stage, rehearses root movement/quarantine, and takes a
fresh installation inventory. It never installs or starts the game. The
ordinary CI build does not have the proprietary generated Unity references;
CI tests the read-only navigation model and normal adapter, while actual
preview compilation and runtime must be checked on the developer PC.

The preview-specific trial command requires a freshly verified save snapshot,
a new local session, an unchanged inventory, and the explicit confirmation
flag. It checks the managed adapter metadata for the preview behaviour
before moving any file. The normal diagnostic trial rejects a preview
adapter and the preview trial rejects a normal diagnostic adapter. Journal
schema 3 records the preview trial. Full root quarantine recovery remains
available for all three trial types.

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-install-ui-preview "$gameDir" compatibility/builds.json "$previewStage" "$inventory" "$saveDir" "$snapshot" "$session" --confirm-ui-preview-only
dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-recover "$session"
```

A fresh single-launch log should include registration, GUI callback and
open/close events. Verify a visible Mods launcher, overview and compatibility
navigation, closing, title-menu functionality, full recovery, and save bytes.
Only after the visual test succeeds should SCMM attach to an actual
menu lifecycle or expose the configured mod library. No gameplay mods,
profiles or package installation are enabled by this UI preview.

### Preview compile fix: CLR nullable attributes

The first genuine-local-reference preview build passed 205 offline tests
but failed with CS0656 for the compiler-required NullableAttribute and
NullableContextAttribute constructors. No trial was installed. Generated
Unity assemblies now use an explicit compile-time alias, and the optional
adapter supplies local CLR-compatible nullable metadata attributes. Nullable
analysis stays enabled; neither the original loader nor generated game DLLs
are modified. CI builds an inert synthetic conflicting-attribute fixture
against the exact same shim and alias pattern. This is a regression build,
not a substitute for compiling and launching against the actual game.

### Trial 005 result and native menu discovery

On observed Steam build 27471280, the developer's screenshot and runtime
log confirm registration of the preview component, OnGUI invocation and
opening of the SCMM panel in scene Beach. The five-file diagnostic evidence
matched, and journal recovery reported the original installation inventory
unchanged. The screenshot shows an undersized, translucent panel requiring
larger responsive typography and a more opaque background. The provided
log contains no close event; closing/reopening is not yet established. The subsequent verified save snapshot comparison found all non-log save files and directories unchanged. This is not proof of native menu lifecycle detection.

Before attaching a player-facing menu to the game, inspect just the two
observed candidates and their local base-class chain using the private
quarantined interop metadata:

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- inspect-menu-interop "$PWD\local\ui-preview-trial-005\quarantine\BepInEx\interop"
```

This read-only report identifies relevant member signatures (including
overloads and static/instance access), candidate UI fields and available
scaling/appearance API method names. No game method bodies are inspected,
and no managed game assembly is loaded or redistributed. The report is
bounded, so absence of a member from the report is not proof of absence
from the entire game. The Beach scene alone is not a verified title-menu
gate. Prefer confirming a real menu lifecycle/component over using a
scene-name heuristic. Keep all gameplay hooks, mod activation and
save-changing features disabled while this work is in progress.


### Scaled library preview

The follow-up audit found LayoutMainMenu has no verified menu lifecycle and
MainMenuTools inherits Item. Do not patch those candidates or assume Beach is
a title-only scene. The bounded inspect-menu-owners command lists signatures
with MainMenu or TitleScreen in their names for further local review.

The revised developer preview uses a responsive virtual canvas and opaque
panel, with Library, Profiles and Compatibility pages. The Library and
Profiles pages show the actual metadata snapshot of a selected offline vault,
not live mods. Compatibility includes the first three load-order entries or
plan issues. A larger plan is available from the standalone manager.

The explicit CLI command vault-export-ui-view takes one coherent vault
snapshot under its lock, then publishes a size-bounded JSON display contract
to the dedicated marked folder under LocalApplicationData/SandcastleModdingEcosystem.
The preview only reads that view on opening or refreshing. The view contains
archive identities, selected flags, profile counts and the offline plan;
it contains no executable paths and is never runtime authorization. Missing,
malformed or incompatible views are not displayed. This developer preview
cannot alter profile selection, install packages, activate mods or write saves.

To test without using an existing vault, build the CLI and run
scripts/Publish-UiDemoView.ps1. It creates two inert example packages in a
fresh ignored local vault, selects them offline, creates an empty vanilla
profile and publishes the demo display snapshot. It does not install anything
in the Steam directory. The standalone UI integration, native title-only
guard and live preview close/reopen test remain separate milestones.


### Actual interop build follow-up

The Windows developer reported 214 passing offline tests and successful
publication of the two-package demo view. The actual Unity compilation
stopped at CS1503: the generated GUIStyle reference has no copy constructor
accepting GUIStyle. No trial was staged or installed. This revision uses
the same default GUI.Label overload already exercised by the first preview;
the virtual canvas controls scaling, and no shared GUI.skin style is
modified. A new build against the private local references is still needed.

The menu-owner report identified two public instance methods:
Game.MainMenu() and GameMenu.MainMenu(). The focused menu metadata report
now includes these two owner types, in addition to the original candidates.
Neither method is hooked: the signatures establish candidates only, not
when the game is at its title menu or when it leaves that menu.


### Trial 006 navigation follow-up

The corrected preview built against actual Unity references; 214 offline
tests passed and the staged 232-file payload recovered in rehearsal.
The developer screenshot confirmed rendering, scaling, the opaque panel,
and the actual two-package offline view. The quarantined runtime log
confirmed registration, opening and closing, but contained no Profiles,
Compatibility or Refresh activation; tab interaction was reported broken.
The exact native input failure remains unverified.

The revised preview shares virtual tab rectangles between drawing and
hit testing. OnGUI reads only left mouse press/release events in the open
preview, in an unscaled coordinate frame, and consumes only presses on
its own navigation controls and matched releases. Already consumed events
are not acted upon. The existing GUI.Button controls provide a fallback;
the log records at most 32 left-button events while the panel is open,
including in-window coordinates, event type and hit target, not user content. No global input hooks or native game menu patches are installed.
Column headers now use the same coordinates as the rows. Test with the
updated build in a separate trial after verifying the previous recovery
and save snapshot. Actual input interop compilation and behavior still
require local verification.


### Trial 007 aborted; keyboard-access follow-up

The developer reported 216 passing tests, successful Event metadata and
actual Unity compilation, and a recovered stage rehearsal. The trial
installation command stopped with "Close Sandcastle before trial changes"
after the save snapshot was made. Consequently, the missing Mods launcher
in the subsequent screenshot is not valid evidence of a tested adapter
regression. Inspect/recover any stopped session and verify the installation
inventory and saves before preparing another trial.

The developer requested an F9 toggle. The preview now supports F9 to open
or close, plus F6/F7/F8 to select Library/Profiles/Compatibility while the
panel is open. Routes use only unconsumed Unity IMGUI key-release events
in the focused game, not system-wide hooks. No key works after permanent
dismissal. The optional keyboard and pointer routes fail independently so
an unavailable wrapper does not disable the native GUI.Button launcher.
Actual interop compilation and focused game input behavior still require
verification. This remains a developer-only, title-menu test, not a
verified native title-only lifecycle gate; no gameplay mods are enabled.


### Trial 008: keyboard success; offline edit drafts

Reported runtime logs confirm opening and closing via F9 and selecting all
three pages via F6/F7/F8. The screenshots confirm readable library rendering
and aligned headings. Mouse navigation has not been demonstrated; the log
has no pointer activation records. Post-trial inventory recovery and
non-log save comparison must be completed before the next live trial.

The next preview is an editable, in-memory draft rather than a live vault
writer. Export a new schema-2 view of a known offline vault (schema 1 remains
readable). The view contains a digest of the normalized vault path, not the
path itself. The editor changes the active profile selection or proposes
switching to an existing profile, but cannot combine the two operations
in one draft. F3/F4 select a row, F10 edits, F5 discards pending edits,
F11 writes a uniquely named bounded JSON proposal into the recognized
AppData view folder. Closing/reopening or refreshing discards unstaged
changes. A saved proposal is immutable and retained for review.
Compatibility shows the published plan, not a result calculated from
unstaged edits. F6/F7/F8/F9 remain available.

The game adapter never opens the vault, installs assets, starts another
process or writes game/saved-world files. A draft is not executable or
authorization. Offline review and apply recompute its source view under
the existing exclusive vault lock. A stale revision, different vault,
different build, absent package or mismatched profile is rejected. A
dependency-invalid proposal can be reviewed but never applied. The CLI
requires the reviewed draft digest, explicit confirmation flag, and the
game closed before committing a validated change atomically. Existing
vault rollback remains available. This is not live mod activation;
in-game settings editing and native mouse controls remain separate work.

Example, after a successful trial and recovery:

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- vault-review-ui-draft "$vault" 27471280 "$id"
# Review must return a valid plan; copy its exact Sha256 before applying.
dotnet run --project src/SCMM.Cli -c Release --no-build -- vault-apply-ui-draft "$vault" 27471280 "$id" "$digest" --confirm-offline
dotnet run --project src/SCMM.Cli -c Release --no-build -- vault-export-ui-view "$vault" 27471280
```

A different published vault requires a new draft, and apply invalidates
other drafts from the previous revision. No background worker automatically
applies drafts. Avoid sharing the AppData view/draft directory publicly.

## Integrated offline review and consolidated trial workflow

The Windows desktop manager now has an **In-game drafts** page. Open the
same offline vault used in the preview and set the planning build on Mod
library. Publish game view while the game is closed, or use the start
command below. After staging a proposal in the game and closing it, select
Refresh inbox, choose an ID, and Review draft. The complete digest, source
revision, proposed profile, selected archive hashes, load order, and
validation findings are displayed. Apply reviewed draft requires explicit
confirmation, a closed game, unchanged draft bytes, and an unchanged valid
source view. Applying one proposal makes siblings from that revision stale.
The Mod library and Profiles panels refresh after apply; Publish game view
is a separate action. Existing offline rollback remains available. Proposals
are not deleted, auto-applied, or treated as trusted code.

The CLI uses the same inbox:
`vault-list-ui-drafts`, `vault-review-ui-draft`, and
`vault-apply-ui-draft`. The inbox uses the recognized user AppData folder,
lists at most 1000 exact proposal IDs without parsing them, and rechecks a
selected file on review and apply. Old or malformed proposals can remain in
the inbox without automatically mutating the vault. Review/apply never
writes to Steam or saves.

For developer trials, replace repeated manual installation/recovery blocks
with `scripts/Invoke-UiTrial.ps1`. Build and verify development first.
Supply the exact prepared stage parent (not the stage itself), demo vault,
and previous verified save snapshot. The session name must be new for Start.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Invoke-UiTrial.ps1 -Action Start -SessionName ui-preview-trial-009 -Preparation "$prep" -Vault "$vault" -BaselineSnapshot "$previous"
# Launch manually through Steam, test F6/F7/F8/F9 and F3/F4/F5/F10/F11 at the title menu, then close normally.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Invoke-UiTrial.ps1 -Action Finish -SessionName ui-preview-trial-009 -Preparation "$prep" -Vault "$vault"
```

Start verifies the prepared inventory, stage and previous backup, confirms
a fresh backup and non-log byte equality, and requires explicit approval
before temporary additive installation. Finish quarantines the trial,
verifies original installation and non-log save bytes, checks diagnostic
evidence and prints review results for logged proposal IDs. It does not
apply a proposal or restore a save. If the script is interrupted, close
the game and invoke `trial-recover` on the exact existing session with the
CLI; never manually overwrite game files. Never launch if Start failed.
Steam Cloud/update state must be checked by the developer.
Actual game trial and Windows verification still required for this milestone.

### Embedded sample preview mode

A separate developer-only managed build adds F2 within the open F9 panel.
This executes only the two original embedded SCSE sample entry types,
once, and immediately runs reverse-order cleanup. See
[CLR 6 embedded sample preview](MANAGED-TRIAL-HISTORY.md#clr-6-embedded-sample-preview)
for dedicated stage, installation, evidence and recovery commands. A normal
UI-preview stage or trial never executes sample code; the managed mode
requires a distinct compile and explicit trial confirmation. The test does
not validate the title-only game lifecycle, arbitrary mod execution,
native game hooks or saved-world compatibility.

### Phase 22 read-only scene exercise

The new managed developer preview retains F9 and F2; after F2, press F1
inside the open panel to observe the active scene once. This routes a small
immutable snapshot to the two original sample plugins and performs immediate
cleanup. It is not an automatic scene transition hook or mod enablement.
Use a fresh trial session and Finish to verify both structured records,
recover the installation, and compare non-log save bytes.


## 0.12 live acceptance

On January 1–2, 2027 (Halifax), the owner verified Steam build 27471280 on Windows x64 with Vortex 2.11.0, BepInEx 794 and the published 0.12.0-preview package. Installation file and adapter checksums matched. The F9 interface opened; the desktop compatibility probe matched the catalog. The owner encountered difficulty selecting a vault using the desktop folder picker (a Steam path was rejected by the workspace safety guard). The existing sample vault passed CLI managed review; a dedicated copy outside Steam was reviewed, approved and verified by CLI. The F9 library displayed both sample plugins Running, and F8 showed Stop then Play with two active mods; the owner reported basic construction without issues and a Steam restart with both approved mods active. The Library reset cleared a pending draft. Screenshots showed both plugins still on, so individual disable/re-enable overrides, tool identification and settings delivery were not independently demonstrated. Existing saves, full physics behavior and regular distribution live deployment remain to be verified. No build-support catalog or loader fingerprint was changed.
