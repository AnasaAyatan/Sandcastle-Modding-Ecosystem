# Sandcastle Script Extender & Mod Manager

Build C# plugins for [Sandcastle](https://store.steampowered.com/app/3216520/) and manage them from one Windows download. The **Sandcastle Script Extender (SCSE)** loads approved plugins in dependency order. The **Sandcastle Mod Manager (SCMM)** lets you check what's running with **F9** and manage profiles, settings and backups on the desktop.

**[Download v0.12.0](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/download/v0.12.0/Sandcastle-Modding-Ecosystem-v0.12.0.zip)** · [Release notes and checksums](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.12.0) · [Installation and recovery](docs/RELEASE-CANDIDATE.md) · [Plugin SDK](docs/SDK.md)

**0.12.1 review** — A modular runtime, desktop, SDK and recovery build is being prepared. See the [package guide](docs/MODULAR-PACKAGES.md). The published 0.12.0 download above is unchanged.

**New in 0.12** — Open **F9 → F8** to see the phase, pause state and active item type. The [gameplay SDK](docs/SDK.md#gameplay-observations-in-012) lets a mod follow tools, cursor movement and interaction phases. The reader has automated tests against simulated game objects. On the 0.12.0 preview, the owner observed the game phase change from Stop to Play with two approved mods active. Tool changes and construction events need further confirmation.

**Mod selection** — Open **F9 → F1** to choose which approved mods run next time. Click a setting to cycle through the controls, change its value and press **F11** twice to save. Restart Sandcastle to apply changes. [See the controls and upgrade steps](docs/RELEASE-CANDIDATE.md#next-launch).

Choose **Compatibility → Check for updates** in the desktop manager to see newer GitHub releases and ZIP checksums. Updates are manual. Your profiles and saves stay local.

## Before you install

| Requirement | Target configuration |
| --- | --- |
| Game | Sandcastle on Steam, build `27471280`, Windows x64 |
| Loader | [BepInEx 6 build 794](https://builds.bepinex.dev/projects/bepinex_be/794/) · Unity **IL2CPP win-x64** · `54792c7` |
| Desktop tools | [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |
| Optional deployment | [Sandcastle extension 0.1.0 for Vortex](docs/VORTEX.md), previously tested with Vortex 2.11.0 |

Back up your saves and close the game. Start with an empty profile at the title screen. The [0.12 Windows package checks](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/actions/runs/53232408581) passed. The owner [verified live deployment, plugin startup and phase observation on the same-version preview](docs/IN-GAME-UI.md#012-live-acceptance). Basic construction was reported to work in the test world; existing-world compatibility and comprehensive physics/save testing remain unverified. The regular 0.12.0 distribution rebrands and repackages that code. If an update changes the game files, SCSE blocks managed activation until the build is reviewed.

## Choose one installation method

- **Manual installation** — Extract the combined framework ZIP. Follow the [PowerShell instructions](docs/RELEASE-CANDIDATE.md) with the original BepInEx ZIP. Save the recovery session path.
- **Vortex** — Install the [optional extension](docs/VORTEX.md), then deploy the BepInEx and framework ZIPs separately. Use Vortex for deployment and removal. Skip the manual installer.

### Run your first mod

1. Launch through Steam and press **F9**. An empty library or disabled runtime is expected before you approve a profile. The bundled examples are source code.
2. Close Sandcastle. Open `manager\SCMM.Desktop.exe`, check the installation, open or create a local mod vault and import a trusted SCSE mod ZIP. Select a profile and check its dependencies. For detailed desktop controls, see the [manager guide](docs/DESKTOP.md).
3. In **In-game drafts**, choose **Approve runtime profile**. Review the selected DLLs and restart the game. Press **F9** to check for **Running**.

Only approve plugins you trust. They run with your Windows permissions. Next launch only changes plugins from the approved set. Library and Profiles changes are proposals for desktop review. Reapprove after importing or updating packages.

| Key | In-game action |
| --- | --- |
| **F9** | Open or close the manager |
| **F1** | Open Next launch inside the manager |
| **F6** · **F7** · **F8** | Switch to Library, Profiles or Compatibility |
| **F3** · **F4** | Move between rows |
| **F10** · **F11** · **F5** | Toggle, confirm a save or undo in Next launch. On Library and Profiles, edit, stage or reset a draft |
| **F2** | Stop the managed session for this launch while the panel is open |

## For mod authors

The [C# SDK](docs/SDK.md) targets .NET Standard 2.1. API `0.1.0` provides lifecycle callbacks, logging, validated settings, scene observations, optional per-frame updates and sampled gameplay observations. Start with the [example plugins](examples/managed/ExamplePlugins.cs) and [package format](docs/MANAGED-MODS.md). Custom building pieces, asset injection, construction hooks and maps are outside this release.

[Build and test](docs/DEVELOPMENT.md) · [Compatibility](docs/COMPATIBILITY.md) · [Release history](docs/RELEASE.md) · [Report an issue](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/issues)

This unofficial community project is independent of Bubblebird Studio and Future Friends Games. The [MIT license](LICENSE) covers original project code and documentation. Game files, BepInEx and the .NET runtime are distributed separately.
