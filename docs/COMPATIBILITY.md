# Compatibility and updates

## Check for a framework update

These instructions apply to the GitHub distribution. The Nexus review build supports local imports only. Both require a matching Steam build and catalog fingerprint, the observed loader libraries and a current desktop approval before loading managed plugins. A new approval restores the desktop selections and settings.

In the desktop manager, use **Compatibility → Check for updates**. From the extracted package, run the equivalent PowerShell command.

```powershell
dotnet .\cli\SCMM.Cli.dll check-updates
```

The check reads up to 30 releases from this project's public GitHub API over HTTPS. It compares three-part numeric tags and recognizes both stable and preview releases. A stable build supersedes a preview at the same version. Only an uploaded combined ZIP with the expected repository URL, file name and SHA-256 qualifies. GitHub supplies the digest. A digest helps you compare download bytes and does not authenticate the author.

The manager does not poll at startup. It sends no token, local paths, plugin inventory, save data or game fingerprint. GitHub receives ordinary connection details such as the source IP and the fixed application name. The request times out after 15 seconds and rejects redirects and responses over 2 MiB. A failed check leaves all local tools available.

Release checks are independent of the signed game catalog. A newer framework release cannot approve a mod profile or unlock an unverified Steam build.

## Observed baseline

Steam app 3216520, initial read-only audit 2026-12-20. The engine, platform, build
and five SHA-256 fingerprints form the observed entry. No game binaries, saves,
or account information belong in this catalog. Matching an old audit does not
prove current live integrity. The catalog alone cannot enable the runtime. The [public preview](PUBLIC-PREVIEW.md) can start a separately approved managed profile on the verified build.

## Phase 4: signed metadata protocol

The original `compatibility/builds.json` is unsigned and is an observation only.
The new signed path accepts a JSON envelope with exactly five fields:

- `schemaVersion`: integer 1
- `keyId`: uppercase SHA-256 of DER SubjectPublicKeyInfo of an explicitly pinned public key
- `algorithm`: ECDSA-P256-SHA256-P1363
- `payload`: canonical base64 of strict UTF-8 JSON payload
- `signature`: canonical base64, 64-byte IEEE P1363 signature over the bytes
  `SCMM-CATALOG-V1` + zero byte + exact decoded payload, using ECDSA P-256 and SHA-256

The payload contains schemaVersion 1, feedId "sandcastle.compatibility",
steamAppId "3216520", positive integer sequence, issuedAtUtc and expiresAtUtc
in exact UTC `yyyy-MM-ddTHH:mm:ssZ` format, and a builds array. Each build has
the same five fields and exactly five fingerprint entries as builds.json.
Only Windows x64 and status "observed-unverified" are permitted. Duplicate
or unknown fields, duplicate build IDs, invalid signatures, expiration, issue
time more than five minutes in the future and validity periods longer than
30 days are rejected. Zero builds is valid (withdraw all observations).

The cache initializes only in an empty dedicated directory outside recognized
game/Steam and package vault locations. The explicit pinned key must match
on every operation. The cache stores the signed envelope, verifies it on
every read, and rejects older or conflicting same-sequence content. The
previous envelope can be historically verified even after expiry to maintain
the monotonic barrier. Fresh reads require valid dates. Imports serialize
cooperating processes and atomically replace the envelope. Invalid or missing
state blocks updates; there is no silent reset. A failed network update
does not alter the cache.

This is local rollback resistance, **not** a tamper-proof security boundary:
hostile local writers, loss/reset of cache, rollback of the entire directory,
clock manipulation, filesystem failures, key compromise, or arbitrary initial
trust selection are outside the protection. Expired data is never treated as
fresh. No actual runtime support is implied, and there is no automatic key
rotation or revocation protocol yet.

## Commands (after building CLI)

All commands below are offline except catalog-fetch, which is explicit,
HTTPS-only (port 443), 15-second timeout, no redirects, no cookies, no default
credentials, no query or fragment, no compression, and bounded at 2 MiB.
The signed payload is bounded at 1 MiB. The downloader only returns metadata;
the verifier validates it before the cache changes. It never loads code.

```powershell
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- catalog-demo "local/catalog-demo-$([guid]::NewGuid())" compatibility/builds.json
```

The demo generates an ephemeral in-memory signing key and verifies two
successive sequences, rejecting a replay. The resulting cache is a test fixture
only: the demo key is not persisted. No network or game directory involved.

For eventual production, the following commands expect a separately authenticated
publisher public PEM, reviewed signed envelope, and explicit HTTPS endpoint.
There is no production key or live feed supplied in Phase 4.

```powershell
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- catalog-init local/catalog trusted-public-key.pem
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- catalog-import local/catalog trusted-public-key.pem signed-envelope.json
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- catalog-status local/catalog trusted-public-key.pem
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- catalog-fetch local/catalog trusted-public-key.pem https://example.invalid/catalog.json
dotnet run --project src/SCMM.Cli/SCMM.Cli.csproj -c Release --no-build -- catalog-check-audit local/catalog trusted-public-key.pem "C:\path\to\Sandcastle-Audit.json"
```

The example endpoint is intentionally nonfunctional. Never put private keys
in the repo, cache, mod distribution or game. The project owner must establish
secure publisher key storage, an authenticated initial pin distribution,
key rotation/revocation and a maintained production publishing process before
public releases.

## Planned runtime update process

1. At bootstrap, inspect the live Steam manifest and hash the necessary game
   files. If updating or unknown, leave the game vanilla before installing hooks.
2. Optionally retrieve signed metadata with explicit consent. Fail safely if
   unavailable/expired or untrusted. Phase 4 implements metadata verification,
   offline cache and explicit retrieval; launch integration is future work.
3. Separate game-version adapters from the public API. Validate required types,
   methods and capabilities before activating; disable unsupported capabilities.
4. Check SCSE/SCMM shared version, mod API, builds, integrity and dependencies.
5. Stage code updates outside the game with consent and package verification.
   Do not automatically execute newly downloaded code.
6. Test each new game build with actual construction simulation, isolated saves
   and reviewed runtime verification. A metadata update cannot fix broken hooks.

Automatic detection and safe disabling are design goals. Automatic repair of
arbitrary game changes, guaranteed zero downtime, and perfect save compatibility
are not realistic guarantees. Runtime adapter and save testing remain pending.

Phase 5 adds a current-installation read-only observation probe and a
compile-only BepInEx diagnostic entrypoint candidate. See [runtime notes](RUNTIME.md).
No live hook activation or production signed feed is supplied.
