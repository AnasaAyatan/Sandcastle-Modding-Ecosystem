# Save protection (Phase 9)

The preview backs up the observed Windows Unity save directory:
`%USERPROFILE%\AppData\LocalLow\BubblebirdStudio\Sandcastle`.
Select that folder itself, not its parent. The path guard also accepts a
relocated folder with the same BubblebirdStudio/Sandcastle naming convention,
including test fixtures. Other naming conventions are not supported yet.
This is a byte-copy backup of the entire directory, including preferences,
logs and Steam Cloud metadata. It does not identify or parse world formats.

## Workflow

1. Exit Sandcastle and wait for Steam Cloud synchronization to finish. Keep
   both the game and any other save writers closed throughout the operation.
2. Choose an existing local parent outside Steam, game data, saves and SCMM
   workspaces (for example Documents/Sandcastle-Save-Backups). Keep private
   save copies out of Git and public release archives.
3. Create a new snapshot directory. The source is scanned before and after
   copying; file paths, byte counts, SHA-256 and directories must agree.
   The copy is independently hashed and checked before it is published.
4. Verify snapshots before recovery. Recover to a newly created offline
   directory, never to the active save location. Inspect the recovered
   files; actual live-game restoration is not implemented.

## CLI

Build the CLI first, and create a dedicated parent in Documents.
These examples never overwrite the source, an existing snapshot or an
existing recovery target. Use a new GUID for each new directory.

```powershell
$save = "$env:USERPROFILE\AppData\LocalLow\BubblebirdStudio\Sandcastle"
$parent = "$env:USERPROFILE\Documents\Sandcastle-Save-Backups"
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$snapshot = Join-Path $parent "scmm-save-$([guid]::NewGuid().ToString('N'))"
$recovery = Join-Path $parent "scmm-recovered-$([guid]::NewGuid().ToString('N'))"

dotnet run --project src/SCMM.Cli -c Release -- save-backup "$save" "$snapshot"
dotnet run --project src/SCMM.Cli -c Release -- save-verify "$snapshot"
dotnet run --project src/SCMM.Cli -c Release -- save-recover "$snapshot" "$recovery"
```

To record an explicitly selected offline plan, supply an existing vault and
planning Steam build ID to save-backup. Compare the recorded context to the
current offline plan:

```powershell
$vault = "local/vault"
$build = "27471280"
$snapshot = Join-Path $parent "scmm-save-$([guid]::NewGuid().ToString('N'))"
dotnet run --project src/SCMM.Cli -c Release -- save-backup "$save" "$snapshot" "$vault" "$build"
dotnet run --project src/SCMM.Cli -c Release -- save-compare "$snapshot" "$vault" "$build"
```

A compare exit code of 2 indicates differing/unknown plans or another rejected
operation. A matching plan means **only** that planned Steam build, API,
selected load order, exact archive digests and hashes of effective settings
match the recorded offline context. It is not proof of actual saved-world
compatibility, game build provenance, loader status or previous runtime mods.
The snapshot manifest records the planning profile and revision but no raw
setting values. The profile name/revision alone do not determine compatibility.

## Copy boundaries and limits

- A snapshot contains strictly validated `scmm-save.json` and `files/`.
  Recovery checks the full tree, including empty directories and unlisted files.
- Up to 4096 combined entries, 16 nested directory levels, 1 GiB per file,
  4 GiB total and 4 MiB metadata. Reject reparse points, case collisions,
  invalid Windows path components and known protected destination ancestors.
- The requested destination must not exist, and must not overlap the source.
  Copy to a GUID-named partial sibling, then rename the verified directory.
  Failed or interrupted operations can leave an explicitly named
  `.scmm-save-partial-*` or `.scmm-recovery-partial-*` folder for manual
  inspection. They are not successful backups; no automatic deletion.
- Copies preserve file bytes, relative names and empty directories, not
  filesystem timestamps, ACLs, alternate streams, or other filesystem metadata.
- This is not a signed archive or a defense against a malicious local writer
  who can change both files and manifest. Use a dedicated trusted local disk,
  secure access permissions, a separate backup disk, and independent backups.
  The process-name guard and repeated hashes cannot provide a transactional
  filesystem snapshot or prevent Steam Cloud from modifying a folder.
- No automatic save parsing, metadata injection, cloud synchronization,
  live restoration, retention/deletion policy or runtime hooks at this phase.
  Snapshot and recovery data can contain personal information: never commit it.
