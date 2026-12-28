# Sandcastle Script Extender & Mod Manager

**0.10.0 offline preview for Windows x64**

Press F9 in Sandcastle to see which plugins are running. Manage your profiles, settings and dependencies on the desktop, then approve the plugins you want to run on your next launch. The Script Extender (SCSE), Mod Manager (SCMM), recovery tools and C# SDK come in one download.

## Requirements

- Sandcastle on Steam, build 27471280, Windows x64.
- [BepInEx 6 build 794](https://builds.bepinex.dev/projects/bepinex_be/794/), Unity IL2CPP win-x64, commit 54792c7. Obtain this ZIP separately.
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) for Windows x64.

## Getting started

Back up your saves. Close Sandcastle and pause Steam Cloud for your first test. Extract the combined ZIP outside the game directory and follow the README to install. Keep the printed recovery path. If you use the optional Sandcastle Vortex extension instead, let Vortex handle both the loader and framework. Never mix installation methods.

Launch through Steam and press F9 at the title screen. An empty library is normal before your first import. Close the game, open manager/SCMM.Desktop.exe, check the installation and add trusted SCSE packages. Select a profile, review and approve the listed DLLs, then restart.

Use F6 for Library, F7 for Profiles and F8 for Compatibility. F2 stops the current session while the panel is open. Review and approve in-game drafts on the desktop before restarting.

## Limits

The offline edition omits the SCMM catalog downloader. BepInEx can still download Unity libraries on first launch. Third-party plugins run with your Windows permissions. Approve only code you trust.

Testing of the original preview covered title-screen startup, two sample plugins, scene observations and recovery. No saved worlds were opened. Game updates can block managed activation until the new build is checked. This preview does not add building pieces, maps, construction hooks or automatic mod downloads.

## Credits

Unofficial community project by Sandcastle Modding Ecosystem contributors. Original code and documentation use the MIT license. Game files, BepInEx and the full .NET runtime are excluded. Microsoft executable host notices accompany the package.

[Source and issue tracker](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem)
