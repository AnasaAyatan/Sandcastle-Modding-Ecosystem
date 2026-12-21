# Phase 5.1: diagnostic deployment rehearsal

The first real BepInEx/SCSE compilation and current-file probe succeeded for
the observed Sandcastle build 27471280. There has not been a game launch
with BepInEx or SCSE. The independently observed BepInEx archive SHA-256
from two local downloads is:

5B63D7D0E92A2448CCD13B738FF95FF1CC1026C6D718555D4DF8E6C824953AC4

This is a local observation, not a publisher-signed digest or proof of
authenticity. The official build listing was identified in Phase 5; no
third-party archive or proprietary game data is committed to source control.

## Local stage only

After rebuilding the CLI and optional plugin against the verified local
loader dependencies, create an entirely new stage outside Steam. The
command uses the original archive, not an arbitrary pre-extracted loader
directory. It checks the archive SHA-256, limits count and expanded size,
rejects paths outside reviewed BepInEx/dotnet and root loader paths,
links, duplicates, traversal, case collisions, unrelated plugins and
file-directory collisions. Only three explicitly named SCSE build outputs
are staged. No provenance of the caller's local plugin DLLs is inferred
from their filenames; build them from the reviewed source first.

Stage includes `loader/` and `diagnostic/` payload trees and a final
`deployment.json` listing every file, phase, path, length and digest.
The two phases are separated so a future loader-only smoke test does not
implicitly deploy SCSE. Rechecking verifies all recorded files and rejects
unlisted files, altered bytes, malformed metadata and links. A failed
stage may leave an incomplete local folder; never reuse it. Inspect
requires the current product version.

```powershell
$hash = "5B63D7D0E92A2448CCD13B738FF95FF1CC1026C6D718555D4DF8E6C824953AC4"
$zip = Read-Host "Path to the previously downloaded official archive"
$stage = "local/stage-$([guid]::NewGuid())"
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- stage-diagnostics "$zip" $hash src/SCSE.BepInEx/bin/Release/net6.0 "$stage"
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- inspect-stage "$stage"
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- rehearse-stage "$stage"
$gameDir = Read-Host "Steam game folder (read-only plan)"
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- plan-deployment "$stage" "$gameDir"
```

The stage's parent directory must already exist. If an unreviewed path is
reported, stop and review the real archive structure before expanding the
allowlist. The plan is a conservative collision scan: it rejects any
existing top-level target name that the staged payload would occupy,
including an existing BepInEx or dotnet tree. It does not authenticate a
target or revalidate the Steam build; run the read-only game probe separately.
No collisions means only that the current names appear unoccupied,
not that install is authorized or that game launch is safe.

Rehearsal uses a fresh temporary directory with a synthetic original file.
It copies the stage into that directory without executing any bytes,
checks each added file, removes them, and verifies the original survives
unchanged. Temporary test data is removed at the end. It does NOT implement
actual installation, crash recovery, or rollback of generated BepInEx
files in a real game directory. The local manifest is not signed and
does not protect against a hostile local writer. The stage is local-only,
ignored by Git, and not suitable as a release artifact.

## Gates before installation

- Applicable modding permissions and terms confirmed.
- Game closed and Steam Cloud save protection verified; full backup retained.
- Current installation preflight repeated and collision scan clean.
- Reviewed actual loader layout and trusted archive/build inputs.
- Real-game installation and rollback journal designed and exercised
  against interrupted transactions, unknown generated files and updates.
- Vanilla, BepInEx-only and diagnostic-only launch tested independently.

No game launch, download, actual game installation, game assets, or
runtime activation occurs during these commands.
