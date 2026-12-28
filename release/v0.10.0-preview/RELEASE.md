**Press F9 to manage Sandcastle mods in game.** This Windows preview combines the Sandcastle Script Extender (SCSE), the in-game and desktop Mod Manager (SCMM), and a C# plugin SDK in one download.

### Choose your download

- **Sandcastle-Modding-Ecosystem-v0.10.0-preview.zip** includes the framework, manager, SDK examples and recovery tools. Start here. The examples are source files and do not activate any mods.
- **Sandcastle-Vortex-Extension-v0.1.0.zip** adds optional Sandcastle support to Vortex. Vortex handles deployment. SCMM manages profiles and plugin approval.
- **SHA256SUMS.txt** contains both download checksums. On Windows, compare the result of `Get-FileHash -Algorithm SHA256 .\Sandcastle-Modding-Ecosystem-v0.10.0-preview.zip` with the matching line.

### Before starting

Use **Windows x64**, **Sandcastle Steam build 27471280**, the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and the separate [BepInEx 6 build 794](https://builds.bepinex.dev/projects/bepinex_be/794/) archive. Select **Unity.IL2CPP-win-x64** with commit **54792c7**. Back up your saves, close Sandcastle and temporarily disable Steam Cloud for your first test.

1. Choose one installation method. For manual installation, extract the framework, read the included README and run its installer with the original loader ZIP. For [Vortex](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.10.0-preview/docs/VORTEX.md), install the optional extension, restart Vortex, manage Sandcastle and deploy the loader and framework ZIPs separately. Mixing methods can cause file conflicts.
2. Start with an empty profile. **F9** opens the manager. Use **F6** for Library, **F7** for Profiles and **F8** for Compatibility.
3. Quit the game before importing packages or approving a profile in the desktop manager. Review the DLLs and restart to apply an approved snapshot. **F2** stops the managed session for the current launch.

Only approve code you trust. Managed plugins run with your Windows permissions. The CLI can retrieve compatibility metadata over HTTPS on explicit request. There is no automatic mod download or update service.

### Tested scope

Windows title-screen tests covered two dependent example plugins, settings, Beach scene callbacks, cleanup and Vortex 2.11.0 deployment and purge. The release packaging preserved the tested executable bytes. The final ZIPs were checked offline. Existing saved worlds and construction physics remain untested. Generated loader files may remain after a Vortex purge.

Changed or unknown game binaries block managed activation pending review. This preview does not provide construction hooks, custom asset injection, new building pieces or maps.

Unofficial community project. The MIT license covers original project code and documentation. Third-party components retain their own terms. The downloads exclude game files, generated Unity assemblies and BepInEx.
