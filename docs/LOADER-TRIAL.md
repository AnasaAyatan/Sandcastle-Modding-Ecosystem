# Developer-only first live loader trial (0.10.0 candidate)

This is not a release installer. It installs only the verified observed
BepInEx loader from a private Phase 10 stage; no SCSE assemblies, other
plugins, gameplay hooks or save changes are requested. It never starts a game.
The candidate version stays at 0.10.0 to reuse the verified Phase 10 stage.

Prerequisites: independently check applicable game and platform terms, finish
Steam Cloud sync and disable Cloud for this game until rollback, ensure Steam
is not downloading/updating the game, close Sandcastle, and keep it closed
during operations. Avoid loading any world. Main-menu-only launches can still
change settings or saves; a snapshot is not protection against all game or
loader bugs and installation byte inventories are not full backups.

Run the Phase 10 preparation script first. Keep the resulting stage, inventory,
and verified save snapshot private and unchanged. Capture a new snapshot if
the live save tree no longer matches the prepared snapshot. Use a dedicated
new session under the repository's ignored local/ folder on the same volume as
the Steam installation. Do not move, edit, delete or commit the session.

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-rehearse-loader "$stage"
dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-install-loader "$gameDir" compatibility/builds.json "$stage" "$inventory" "$saveDir" "$snapshot" "$session" --confirm-loader-only
```

The explicit flag is intended for individually approved developer testing,
not general distribution. The install checks the observed stage and the full
inventory, root collisions, closed game process, local session and live save
snapshot. It creates and verifies a private loader-only payload and flushes
the recovery journal before moving root entries. Each move refuses an existing
destination; the proxy DLL is moved last. Do not start the game after a partial
failure. No existing game entry is intentionally overwritten.

After a successful install, launch normally through Steam, wait for the title
menu only, then close without opening or creating a world. The first IL2CPP
bootstrap may take longer than usual. Do not force a launch if Steam has
updated the build. Report visible menu or failure and relevant local
BepInEx/LogOutput.log lines; no proprietary assemblies or save data.

To recover after installation or interruption, close the game and run:

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-recover "$session"
```

The journal, unmodified stage and baseline are required. Recovery quarantines
successfully moved roots (including generated loader data); it never deletes
or overwrites files. Pending payload roots and previously quarantined roots
are not touched. A final full installation diff reports changes outside the
owned roots or any updated original files; investigate these separately,
never delete them blindly. Missing/corrupt journal or redirected roots stop
recovery and need individual review. Private session integrity and no
concurrent Steam/game writes are assumptions, not enforced OS security
boundaries. Steam verification may be needed if originals differ. Do not
enable Cloud until original game state and local saves have been reviewed.

## Observed results and upstream candidate investigation (2026-12-21)

On Steam build 27471280 (Unity 6000.4.10f1, Windows x64, IL2CPP metadata
v39), two real installation/recovery trials of official BepInEx
6.0.0-be.793 succeeded in restoring the complete original game inventory.
The second trial completed interop generation but failed before plugins
loaded: chainloader setup reported FileNotFoundException for
UnityEngine.CoreModule. Neither trial established runtime support.
The first trial's save inventory comparison found changes to Unity log
files only. No diagnostic plugin or third-party mod was installed.

Upstream Il2CppInterop [PR 266](https://github.com/BepInEx/Il2CppInterop/pull/266)
documents a matching symptom on Unity 6.4+, caused in that reproduction
by duplicate generated types, and was merged as 455c42a. This is a
credible hypothesis, not yet a direct diagnosis of Sandcastle's generated
metadata. The official build 793 project pins Il2CppInterop 1.5.3.
Official [BepInBuilds](https://builds.bepinex.dev/projects/bepinex_be)
build 794 (54792c7) updates Il2CppInterop to CI.1191 and Cpp2IL to CI.1772.
Prefer a new official candidate trial over modifying generated DLLs.
The initial CI observation job only downloaded and hashed build 794; this
did not enable the candidate or authorize deployment. Require a
matching independently observed hash, reviewed candidate pin, actual
loader compilation and rehearsal before any further live test.


Build 794 was independently downloaded on the developer PC and Windows CI.
Both observations matched exactly: 40,460,870 bytes and SHA-256
`0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60`.
It supersedes 793 as the reviewed **test candidate**, not as proven runtime
support. The compiled `loader-candidate` descriptor now supplies the
archive name, URL, byte count and digest to both preparation and CI.
A fresh preparation and adapter compilation are required; do not reuse
an old 793 stage for installation. Recovery still accepts an intact
already-recorded 793 journal and stage. The product version remains
0.10.0 while the actual runtime remains unverified.

## Loader-only trial 003 and diagnostic-only trial 004

On developer Steam build 27471280, official BepInEx 794 completed fresh
interop generation and reported **Chainloader startup complete** with zero
plugins. The developer confirmed that the normal main menu appeared. The
post-launch full byte/directory inventory compared unchanged after journal
recovery. This verifies loader startup and main-menu appearance on the
observed installation only; it does not verify gameplay, save compatibility,
or callback stability. The prior missing-CoreModule error did not recur.
The exact upstream cause is still not proven for this game.

The next separate trial uses the same reviewed stage containing the actual
compiled SCSE diagnostic adapter and the three explicitly allowed diagnostic
assemblies. Use a new session with a fresh verified save snapshot and compare
against the pre-003 snapshot (allow only Player.log and Player-prev.log
changes). The game and Steam update activity must be stopped during
installation/recovery, Steam Cloud disabled, and no world opened.

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-rehearse-diagnostic "$stage"
dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-install-diagnostic "$gameDir" compatibility/builds.json "$stage" "$inventory" "$saveDir" "$snapshot" "$session" --confirm-diagnostic-only
```

The diagnostic trial uses journal schema 2 (schema 1 remains recoverable).
All three diagnostics are included in the private payload and verified
against the stage before moving any root. No new game roots are introduced;
the BepInEx root contains both the loader and the diagnostic assemblies. No
Unity or construction hook, mod lifecycle, custom UI, save write, or third
party plugin is activated by the SCSE adapter. It emits a single structured
preflight record and logs its disabled status. All loader-generated data and
SCSE files are quarantined using the same recovery command after the trial.

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- trial-recover "$session"
$log = Join-Path $session 'quarantine/BepInEx/LogOutput.log'
dotnet run --project src/SCMM.Cli -c Release --no-build -- verify-runtime-evidence "$stage" "$gameDir" compatibility/builds.json "$log"
```

Verify the log from this single launch, the full installation comparison,
menu appearance, and any non-log save differences. A matching diagnostic
record does not enable runtime features. Keep the journal, stage, backups,
and generated game assemblies private.

### Observed result: diagnostic trial 004

On the same observed Steam build 27471280, BepInEx 794 reported one
plugin and loaded SCSE & SCMM Diagnostics 0.10.0. The diagnostic v2
record matched all five staged assembly fingerprints; CLI verification
reported `EvidenceMatched: true`, empty issues, and disabled runtime.
The developer confirmed that the normal main menu appeared. Journal
recovery reported an unchanged full original game inventory. The test
procedure requested no world loading. Post-trial local save comparison passed: all six files were
backed up and verified, with only the two Unity log files changed,
and the directory structure unchanged.

This is evidence of the diagnostic entrypoint and title-menu startup,
not permission to enable gameplay hooks or compatibility with saved worlds.
