# Sandcastle Script Extender + Mod Manager — unified candidate

SCSE and SCMM are one product. The first candidate focuses on the managed plugin
SDK, a trusted-code runtime, package/profile management and recovery. Building
pieces, custom maps, native construction hooks, asset injection, and Nexus API
integration are future extensions, not prerequisites for the first release.

## Installation (verified limited-scope candidate)

Requires Windows x64, the reviewed Sandcastle Steam build 27471280 and
BepInEx IL2CPP 6.0.0-be.794, and the .NET 10 Desktop Runtime. Obtain the loader
ZIP separately from its official distribution; the install script verifies its
exact SHA-256. No proprietary game assets, Unity interop DLLs, or loader
redistribution are included.

Close the game, ensure Steam Cloud is disabled for the first trial, and run
`powershell.exe -NoProfile -ExecutionPolicy Bypass -File Install.ps1 -LoaderZip "PATH-TO-OFFICIAL-ZIP"`
from the extracted package. The script stages the loader and original adapter,
checks collisions, snapshots saves and records an additive installation journal.
Retain the printed session directory and original stage for rollback. If any
check fails, do not launch. This candidate does not replace a previous loader
installation.

Launch via Steam. F9 opens the in-game manager. Start with a vanilla profile.
Close the game and open `manager/SCMM.Desktop.exe` to create/open a vault, import
SCSE mod archives and manage settings, versions, dependencies and profiles.
Probe the installed game to select the build. In the In-game drafts tab,
choose Approve runtime profile and explicitly review the selected DLLs.
On the next matching launch, the loader runs that immutable approved snapshot
on the Unity UI owner thread. F2 stops the current session; restart to load again.
The SDK exposes initialization/start/stop, logging, immutable settings and
read-only active-scene observations. Code runs with your Windows permissions;
only approve mods from trusted sources. SCSE is not a security sandbox.
In-game profile and package selection edits are proposals to be applied offline
and re-approved before the next launch. SCMM never silently executes new code.

The approved snapshot is independent of edits made later in the offline vault:
publish a fresh view to invalidate stale approvals, or use Disable runtime
profile in the manager to stop future activation. Changes require restart.
An unknown or changed game fingerprint blocks activation; only verified
versions can be supported, not automatic guarantees for future patches.

To recover, close Sandcastle and run
`powershell.exe -NoProfile -ExecutionPolicy Bypass -File Install.ps1 -Action Recover -Session "EXACT-SESSION"`.
No original game files should change. Recovery moves only recorded additive
roots to quarantine; it does not overwrite or restore live saves. Preserve the
verified backup and compare post-trial save data before loading real worlds.

The Windows title-screen runtime and optional Vortex deployment/purge trials
were completed on the stated build. No existing saved world was opened.
See the public preview preparation notes for remaining distribution review
and release packaging. This is not proof of arbitrary mod or world compatibility.

## Developer verification and packaging

Use `scripts/Test-ReleaseCandidate.ps1 -Action Start -PriorStage ... -PriorTrial ...
-LoaderZip ...` in the repository. It checks the development suite, identifies
and explicitly recovers a previous trial (with its verified backup), creates
the two original sample packages in a fresh vault, requests approval, and
prepares/install the runtime candidate. Open F9 at the title screen; confirm
both plugins show Running, press F2 to stop, and close the game normally.
Run `scripts/Test-ReleaseCandidate.ps1 -Action Finish` to recover original
installation, compare non-log save data and build the ZIP with checksums.
The script deliberately does not publish anything. If recovery or a test fails,
stop and preserve the trial journal. A title-only sample trial is not a proof of
world/physics compatibility or unrestricted third-party plugin safety.
