# Runtime diagnostic preparation (Phase 10, v0.10.0)

Phase 10 preparation remains **non-installing and runtime-disabled**. The original
diagnostic adapter now emits a single structured v2 entrypoint record, with
a random run ID, UTC, Windows/CPU information, selected product/API versions,
read-only game probe result and SHA-256 of the files corresponding to five
loaded assemblies. No game hooks, Unity gameplay calls, save writes, third-party
mod loads, or in-game UI are made by SCSE. BepInEx itself is not constrained by
SCSE and may generate files or fail before this entrypoint.

## Prepare on Windows

Close Sandcastle, finish Steam Cloud transfers, ensure Steam is not updating
the game, and keep the game closed. Use the current reviewed official BepInEx archive reported by the CLI
(794 as of the December 21 trial investigation). The pinned size and digest
were independently observed on the developer PC and GitHub CI, not signed
by the publisher. The script obtains this single reviewed descriptor using
`loader-candidate`; earlier build 793 is retired for new live trials.
The script writes only inside an ignored local/ preparation directory and,
if explicitly requested, to a new copy in a separate backup parent.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Prepare-RuntimeDiagnostic.ps1 -GameDirectory "C:\Program Files (x86)\Steam\steamapps\common\Sandcastle" -DownloadLoader
```

Alternatively pass `-LoaderZip "C:\path\to\official.zip"` instead of
`-DownloadLoader`. To additionally create and verify a new save snapshot, pass
`-BackupSaveDirectory` with the observed save directory and `-BackupParent`
with an existing trusted backup parent outside Steam and saves.
This is a new private copy, not a live-save restore.

The script checks the current observed installation, obtains/copies and hashes
the pinned archive before extraction, compiles the actual IL2CPP adapter with
the locally extracted references, creates and inspects a separated loader/
diagnostic stage, checks game target collisions and runs the persistent
synthetic install/recovery lab. It captures a full private installation file
and directory inventory twice and rechecks the observation and collision
plan before publishing the inventory file. It then compares the inventory
with the current installation and optionally verifies the save snapshot.
No loader or plugin is copied into Steam by this script.

Whole-install scanning reads ordinary file bytes, relative names and directory
structure; limit 20,000 entries, 24 nested directory levels, 64 GiB total.
No timestamps/ACLs/alternate streams are preserved or compared, and hashes
do not prevent concurrent changes. Archive contents, compilation outputs,
local inventory and save data must stay private. Do not commit the baseline
or distribute game files. The five-file catalog remains observational.

## After an independently approved test (not performed by this phase)

Read-only comparison can report created, removed and changed files or
directories, even after an observed-build mismatch, provided the Steam
manifest is readable. It never deletes or repairs anything.

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- runtime-inventory-compare "$gameDir" compatibility/builds.json "$inventory"
dotnet run --project src/SCMM.Cli -c Release --no-build -- verify-runtime-evidence "$stage" "$gameDir" compatibility/builds.json "$log"
```

Use the actual retained preparation stage and a fresh single-launch log from
the test. A v2 evidence match is a correlation of local self-reported data,
not cryptographic attestation. Old/multiple events, changed assemblies,
different candidate version or loader archive, wrong architecture, changed
game observations or runtime-enabled claims are rejected. No matching
record can authorize runtime use or prove that a world loaded successfully.

## In-place test gate

If a separate installation/Windows environment is unavailable, do not blindly
copy loader files into the only installation. Before running anything,
confirm applicable terms, check a recent verified save backup, finish cloud
sync, plan how to avoid cloud overwriting during the test, confirm the private
full installation inventory and review a real-target install/rollback
procedure that accounts for loader-generated files. Separate vanilla,
loader-only and diagnostic-only launches with verification between stages.
A byte inventory is not a complete installation backup or an uninstall
journal. Restoring overwritten files may require Steam's Verify integrity;
it does not guarantee removal of additional files. Do not test with valuable
worlds; actual save format and mod compatibility remain unknown.

A separate, explicitly consented developer-only [loader trial](LOADER-TRIAL.md)
provides a journaled additive deployment and quarantine recovery for this candidate.
