# SCMM offline package vault (phase 3)

This is not a game installer and it does not load code. The vault stores original ZIP
archives under their SHA-256 digests, and manages a persisted selection outside
Steam. It neither extracts payloads nor writes to a game installation.

## Package format

ZIP format: exactly one root manifest.json (manifest v1) and at least one regular
file under payload/. Forward slash paths only, portable ASCII components, no
relative traversal, absolute paths, device names, case collisions, conflicting
directory/file paths, symbolic links, reparse entries or unexpected root entries.
ZIP size <= 256 MiB; decompressed total <= 256 MiB; <= 512 entries; individual
file <= 64 MiB and the manifest <= 64 KiB. The reader checks expanded byte counts
while streaming. Package manifests must be structurally valid, including game
build declarations and dependency ranges. Dependencies need not be installed
until the user enables a package.

The expected SHA-256 must come from a trusted independent source. Hashes verify
bytes, not authorship, safety or authorization. A hash computed from an untrusted
download alone does not establish trust. Signed releases and trust policy are
future work. Untrusted native/managed payloads remain unexecuted.

An optional data-only settings declaration is supported at the canonical path
`payload/scmm.settings.json`. See [mod settings](MOD-SETTINGS.md).

## CLI (after building)

Replace the paths and digest with your own archive and independently obtained hash.
Keep the dedicated vault outside Steam and game folders; initialize only a fresh
or empty directory. The project-local `local/` directory is ignored by Git.

```powershell
dotnet run --project src/SCMM.Cli -c Release -- vault-init local/vault
dotnet run --project src/SCMM.Cli -c Release -- vault-install local/vault "C:\path\mod.zip" SHA256
dotnet run --project src/SCMM.Cli -c Release -- vault-list local/vault
dotnet run --project src/SCMM.Cli -c Release -- vault-enable local/vault SHA256 27471280
dotnet run --project src/SCMM.Cli -c Release -- vault-plan local/vault 27471280
dotnet run --project src/SCMM.Cli -c Release -- vault-disable local/vault SHA256 27471280
dotnet run --project src/SCMM.Cli -c Release -- vault-uninstall local/vault SHA256
dotnet run --project src/SCMM.Cli -c Release -- vault-rollback local/vault 27471280
```

Install is disabled by default. Selecting a version re-verifies archive contents and
runs the dependency/conflict/API/build planner for the selected archive digests.
Incompatible or ambiguous selections leave existing state unchanged. A dependency
must be explicitly enabled first; disable dependents before their dependencies.
Disable-all clears the enabled set even if an earlier package is corrupted.
The product still reports runtimeEnabled=false. An old audit or a supplied build ID
does not authorize live game hooks.

Each successful state change advances a revision and atomically replaces state.json,
retaining previous.json. Rollback restores one previous successful state at a new
revision after validating its archives and selected package plan. Rolling back twice
toggles between the recent states. A corrupt prior archive blocks rollback.
Uninstall removes only the inventory reference; archives are intentionally retained.
A failed commit may leave a harmless unreferenced validated archive; no automatic
pruning is done.

The lock serializes cooperative SCMM processes. Use a dedicated, trusted, local
filesystem directory; this is not a defense against a malicious concurrent writer
with filesystem access, storage failure or power loss. No guarantee is made about
full crash durability or rollback of arbitrary game effects. Future work includes
signatures, transactional deployment into the game,
game-save backup and recovery, and retained archive cleanup with explicit consent.
