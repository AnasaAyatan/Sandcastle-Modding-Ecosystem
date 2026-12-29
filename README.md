# Sandcastle Script Extender & Mod Manager

Build C# plugins for [Sandcastle](https://store.steampowered.com/app/3216520/) and manage them from one Windows download. The **Sandcastle Script Extender (SCSE)** loads approved plugins in dependency order. The **Sandcastle Mod Manager (SCMM)** lets you check what's running with **F9** and manage profiles, settings and backups on the desktop.

**[Download v0.10.1 preview](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/download/v0.10.1-preview/Sandcastle-Modding-Ecosystem-v0.10.1-preview.zip)** · [Release notes and checksums](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.10.1-preview) · [Installation and recovery](docs/RELEASE-CANDIDATE.md) · [Plugin SDK](docs/SDK.md)

**New in the online preview** — Open the desktop manager and choose **Compatibility → Check for updates**. SCMM checks the official GitHub releases on request. Choose **View release on GitHub** to review a download. Your profiles and saves stay local. SCSE remains at 0.10.0 with SDK API 0.1.0.

## Before you install

| Requirement | Tested configuration |
| --- | --- |
| Game | Sandcastle on Steam, build `27471280`, Windows x64 |
| Loader | [BepInEx 6 build 794](https://builds.bepinex.dev/projects/bepinex_be/794/) · Unity **IL2CPP win-x64** · `54792c7` |
| Desktop tools | [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |
| Optional deployment | [Sandcastle extension 0.1.0 for Vortex](docs/VORTEX.md), tested with Vortex 2.11.0 |

Back up your saves and close the game. Start with an empty profile at the title screen. Testing covered startup, scene observations, stopping plugins and recovery. **Existing worlds and construction physics remain untested.** If an update changes the game files, SCSE blocks managed activation until the build is reviewed.

## Choose one installation method

- **Manual installation** — Extract the combined framework ZIP. Follow the [PowerShell instructions](docs/RELEASE-CANDIDATE.md) with the original BepInEx ZIP. Save the recovery session path.
- **Vortex** — Install the [optional extension](docs/VORTEX.md), then deploy the BepInEx and framework ZIPs separately. Use Vortex for deployment and removal. Skip the manual installer.

### Run your first mod

1. Launch through Steam and press **F9**. An empty library or disabled runtime is expected before you approve a profile. The bundled examples are source code.
2. Close Sandcastle. Open `manager\SCMM.Desktop.exe`, check the installation, create a local mod library and import a trusted SCSE mod ZIP. Select a profile and check its dependencies.
3. In **In-game drafts**, choose **Approve runtime profile**. Review the selected DLLs and restart the game. Press **F9** to check for **Running**.

Only approve plugins you trust. They run with your Windows permissions. Changing a selection creates a draft. Review and approve it on the desktop before the next launch.

| Key | In-game action |
| --- | --- |
| **F9** | Open or close the manager |
| **F6** · **F7** · **F8** | Switch to Library, Profiles or Compatibility |
| **F3** · **F4** | Move between rows |
| **F10** · **F11** · **F5** | Edit the selection, stage a draft or reset unstaged edits |
| **F2** | Stop the managed session for this launch while the panel is open |

## For mod authors

The [C# SDK](docs/SDK.md) targets .NET Standard 2.1. API `0.1.0` provides lifecycle callbacks, logging, validated settings and read-only scene observations. Start with the [example plugins](examples/managed/ExamplePlugins.cs) and [package format](docs/MANAGED-MODS.md). Custom building pieces, asset injection, construction hooks and maps are outside this preview.

[Build and test](docs/DEVELOPMENT.md) · [Compatibility](docs/COMPATIBILITY.md) · [Release history](docs/RELEASE.md) · [Report an issue](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/issues)

This unofficial community project is independent of Bubblebird Studio and Future Friends Games. The [MIT license](LICENSE) covers original project code and documentation. Game files, BepInEx and the .NET runtime are distributed separately.
