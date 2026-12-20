# Compatibility and updates

## Observed baseline

The initial read-only audit was captured 2026-12-20. Its engine, platform, build
and five SHA-256 file fingerprints form the initial observed catalog entry.
The catalog contains no binaries, saved worlds, or account information.

The CLI compares a report against the catalog. A matching old audit is not
proof of current live installation integrity. Runtime remains disabled even
after a successful match. The catalog is currently local, unsigned and does
not authorize any runtime actions.

## Planned dynamic update process

1. On each launch, inspect the current Steam app manifest and hash the required
   game files. If a game update is in progress or the fingerprint is unknown,
   use vanilla/safe mode before applying any hooks.
2. Retrieve an optional signed compatibility catalog from a pinned, documented
   project distribution endpoint, with user consent; verify schema, signature,
   expiry and monotonically increasing version. Retain a last-known-good
   catalog and permit offline operation on the exact previously verified build.
3. Separate game-version adapters from the public API. Verify required types,
   method signatures and fingerprints before activating a compatible adapter.
   If a capability fails validation, disable it; never guess addresses.
4. Keep SCSE and SCMM on one shared product version. Check mod API constraints,
   build compatibility, package integrity, dependencies and conflicts.
5. Stage updates outside the game, show changes and request consent before
   executing packages. Verify signatures and hashes; avoid unattended execution
   of newly downloaded code. Journal installations and support rollback.
6. Developers test each new game build against representative saves and actual
   construction simulation; only an explicitly reviewed verification result
   may promote a build from observed to supported.

Automatic detection and safe disabling are deterministic goals. Automatic repair
of arbitrary game changes, guaranteed zero downtime and perfect save compatibility
are not realistic promises. An incompatible patch requires adapter maintenance
and real game testing. The network, signing and runtime portions are not yet
implemented.
