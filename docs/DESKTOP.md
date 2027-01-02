# SCMM desktop manager for Windows — v0.12.1 review

SCMM.Desktop is an original WinForms application targeting .NET 10 on Windows.
It calls the same offline package, compatibility and recovery services as the
CLI; there is no second dependency planner or alternative mod loading path.

In Save protection, select **Use approved next launch** to record or compare the F1 selection and its effective settings. Choose **Record current offline profile** instead to back up the desktop selection. See the [save comparison instructions](RELEASE-CANDIDATE.md#check-a-save-before-changing-mods).

## Build and open

For the standalone module, see [desktop package instructions](PACKAGE-DESKTOP.md). For the complete application, see [installation and recovery](RELEASE-CANDIDATE.md). For a source build, use the SDK in the [development guide](DEVELOPMENT.md).

```powershell
dotnet build src/SCMM.Desktop/SCMM.Desktop.csproj -c Release
dotnet run --project src/SCMM.Desktop/SCMM.Desktop.csproj -c Release --no-build -- --self-test
dotnet run --project src/SCMM.Desktop/SCMM.Desktop.csproj -c Release --no-build
```

Self-test constructs the window without displaying it and checks the eight
tabs, bundled baseline and initial empty state. It does not test appearance,
interactive events or screen scaling. The repository also supplies a
scripted WinForms event suite. Run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Desktop.ps1
```

This starts the actual window and drives 69 checks (66 in the offline distribution) in the WinForms message
loop with programmatic button clicks, using scripted answers in place of native
dialogs and real backend services. It creates only a fresh GUID-named
temporary workspace with a fictional Steam installation, an original fixture
ZIP, an ephemeral signing key, and a synthetic recovery lab. It reports
per-check outcomes and the workspace path, and fails on missing or invalid
report, nonzero exit, or timeout. The real installation, saves, existing vaults,
and actual loader are not used. No physical mouse or keyboard input, native
dialog appearance, high-DPI layout, or accessibility is verified.

## Online release checks

Choose **Compatibility → Check for updates**. The manager displays the installed distribution, the newest recognized release and a copyable SHA-256 for the corresponding framework ZIP. Select **View release on GitHub** to open the official release page in your browser. Review the ZIP and checksum yourself. If a check fails, the link clears and local operations stay available. This action has no effect on the game build, profile approval or saved worlds.

## Compatibility

Select the actual Steam game directory. The bundled catalog is observational;
a file match does not authorize or enable a runtime. You can choose a local
observation JSON or authenticate an already imported signed cache using an
explicitly trusted public key. Catalog download and trusted-key provisioning
remain separate CLI operations; no production key or feed is bundled.
A matching probe fills the planning build ID, and a failed/mismatched probe
clears it. A manually entered ID is for hypothetical offline planning only.

## Mod library

Paste the full path of an existing SCMM vault and choose **Open typed path**, or browse using **Open vault…**. The read-only active vault field identifies the actual open vault. Create a dedicated new child directory in a
selected parent outside Steam and known game saves. The path guard also refuses nested SCMM workspaces. It is not discovery of arbitrary relocated saves. To rehearse with an original fixture, run
`scripts/Exercise-OfflineVault.ps1` as documented in the [development guide](DEVELOPMENT.md). The script
creates a new local demo archive and vault. The ZIP is a non-executable fixture.

Open that vault or a new one, enter the target build ID, and paste the expected
SHA-256 for the fixture (for example from Get-FileHash). Import ZIP stores
the archive in the vault without extracting or executing it. Select a row
and use Enable/Disable to change the offline selection, Check load plan
to show deterministic dependency order and errors, Remove to remove from
inventory (retained locally for rollback), Disable all for a clean selection,
or Rollback vault for the preceding successful state. Inventory and load
plan are read from the same locked revision.

Changing build ID invalidates the displayed plan until checked again.
These operations do not install, remove or enable a mod in Sandcastle.
The input digest is not proof of publisher authenticity; use a trusted
independent digest and source. Import is local only.

## Profiles and versions

Select the Profiles & versions tab. Enter a unique lowercase name, choose
Create empty or Clone active, then choose the desired profile and Switch profile.
A profile switch is validated for the planning build ID on the Mod library tab.
Only the active profile is edited by Enable, Disable and Disable all.
An inactive non-default profile can be deleted after confirmation. A package
pinned by any profile cannot be removed from the vault.

Import another version of the same mod into the library with its trusted digest. The replacement list shows only versions of the selected source mod.
In Profiles & versions choose the enabled source and installed disabled
replacement, then Switch version. The complete dependency plan must remain
valid before a single state commit is made. Other profiles retain their
selected versions. No remote download or mod execution occurs. Revision checks
prevent stale desktop actions from silently editing a different active profile.

Existing schema 1 and 2 vaults open in memory without rewriting the state;
schema 1 becomes a default profile. The first mutation commits schema 3 and
retains the previous state. Older managers cannot read schema 3. Back up an existing vault before using
the new manager if you need to downgrade. Rollback restores the entire prior
vault revision (all profiles and active selection) into schema 3 rather than
downgrading the state file format. Profile switches validate selected mods,
not an in-game runtime or save compatibility guarantee.

## Mod settings

On the Mod settings tab, choose an installed package, then Inspect settings.
Choose a declared field and edit the generated boolean, bounded integer,
choice or text control. Save override writes the active profile's configuration.
After saving or changing profiles, reselect and inspect the package to refresh
the editor. Reset package settings clears all overrides for that exact digest
in the active profile after confirmation. No scripts or native code are run.
See [the declaration format](MOD-SETTINGS.md).

## Save protection

Close Sandcastle and finish Steam Cloud synchronization before copying.
Choose the observed BubblebirdStudio/Sandcastle save folder and optionally
record the current offline vault profile and planning build. Create snapshot
asks for a separate parent and creates a fresh child only. Verify confirms
the inventory and SHA-256; Compare offline plan reports changes in selected
mod identities, settings, load order, build or API. Recover to new folder
creates a separate byte-verified copy, never overwriting live saves.
See [save protection](SAVE-PROTECTION.md) for limitations and CLI examples.

## Runtime diagnostics

Select the reviewed stage and a fresh, single-launch BepInEx log. The manager
uses the Steam installation and observation catalog selected on Compatibility.
The evidence viewer checks the self-reported entrypoint event, observed build,
product/API versions, architecture, and five loaded assembly fingerprints
against the stage. A match is not live runtime authorization or proof that
the menu/world loaded. No installation or game launch is performed.

## Recovery lab

Choose the Phase 5.2 synthetic deployment lab directory; Inspect journal
verifies its state and payload files. Recover lab asks for confirmation
and uses the existing lab's journal. A real game directory is not supported.
No saves, Steam files, generated BepInEx runtime files or existing structures
are read or modified by recovery. It is not a real-game uninstall feature.

## Runtime approval

With Sandcastle closed, probe the installation, open the vault and review your selected plugins. In **In-game drafts**, select **Approve runtime profile** and verify the list of DLLs and hashes. Approved code runs with your Windows permissions the next time a compatible game starts. Use **Disable runtime profile** to prevent future activation while keeping the packages and profiles. F2 in the open in-game panel stops only the current session.

A vault keeps one previous revision for rollback. Keep separate backups of your saves. SCMM does not launch the game or download mods.

## In-game draft inbox

The eighth tab, **In-game drafts**, can publish the current offline vault
view, enumerate staged proposal IDs, review a specific proposal's exact
digest and dependency validation, and explicitly apply an approved draft
only while Sandcastle is closed. A stale source revision, invalid plan,
or changed draft digest blocks application. Applying refreshes the offline
inventory; publish again before another game preview. Keep proposals private
and use the existing vault rollback if needed. The synthetic UI harness
exercises this end-to-end using its own isolated inbox rather than AppData.
