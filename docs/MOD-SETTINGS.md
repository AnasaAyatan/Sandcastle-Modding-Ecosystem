# Declarative offline mod settings (Phase 8)

Mod authors may add the optional UTF-8 file `payload/scmm.settings.json` to a
normal package ZIP. See [the original data-only example](../examples/settings/scmm.settings.json).
This is a configuration declaration, not a script, game hook or executable UI.
The manager validates it during archive inspection and dynamically creates
the appropriate editor in the desktop Mod settings tab.

## Schema 1

The root has exactly `schemaVersion: 1` and a `settings` array.
Each definition has `key`, `label`, `kind` and `default`:

| kind | Extra required fields | Value |
| --- | --- | --- |
| boolean | none | string "true" or "false" |
| integer | min, max (JSON integers) | canonical decimal string, inclusive bounds from -1000000 to 1000000 |
| choice | choices (array of distinct strings) | exact declared string |
| text | maxLength (integer, 1–128) | string, no control characters |

All defaults and overrides are strings, including boolean and integer values.
Keys match lowercase ASCII letter followed by up to 47 lowercase letters,
digits, periods, underscores or hyphens. Labels are nonblank, <= 80 characters.
Choices contain 1–24 distinct nonblank strings of <= 80 characters.
The declaration is limited to 32 KiB and 32 definitions; unknown/duplicate
properties, repeated keys, bad defaults, control characters and malformed
constraints are rejected. No scripts, links, or executable expressions are
evaluated. Packages without a declaration have no configurable values.

## CLI

After building the CLI, replace `local/vault` and `SHA256` with your existing
offline vault and installed package digest. The current active profile applies.

```powershell
dotnet run --project src/SCMM.Cli -c Release -- vault-settings local/vault SHA256
dotnet run --project src/SCMM.Cli -c Release -- vault-set-setting local/vault SHA256 limit 25
dotnet run --project src/SCMM.Cli -c Release -- vault-reset-settings local/vault SHA256
```

The desktop editor reads a locked revision and rejects stale writes. The CLI
operates on the active profile at the instant of its locked operation, so
check the active profile before making changes.

## Storage and compatibility

Schema 3 vaults persist non-default overrides per active profile, exact archive
SHA-256 and setting key. Settings for different profiles and versions are
independent. Cloning a profile copies its overrides; empty profiles begin with
defaults. Switching versions does not automatically migrate values to a new
digest. Disabling preserves settings; removal from the vault removes that
digest's overrides from all profiles. Reset clears overrides only for the
selected digest in the active profile. Selecting a default removes an override;
unchanged values do not advance revisions. There is a 4096-override total cap.
Whole-vault rollback restores the previous selection and configuration after
validating its archives and active plan.

Existing schema 1/2 vaults are read without changing their files. The first
successful mutation writes schema 3, retaining the previous file. Back up a
vault before upgrading if downgrading to an earlier manager may be necessary;
rollback does not downgrade the format. These settings are plain local data,
not encrypted storage: do not use them for credentials or secrets.

Selected archives are revalidated against their declaration when planning.
Stored values inconsistent with a valid package schema block planning rather
than silently falling back. Reset can remove invalid overrides whose structural
state is still readable. Runtime application, game-specific settings APIs,
save compatibility and in-game configuration remain unimplemented.
