# Sandcastle Script Extender & Mod Manager (SCSE + SCMM)

Version 0.10.0 public preview — draft listing, pending distribution review.

An unofficial combined modding foundation for Sandcastle. SCSE provides an
original managed plugin SDK and lifecycle; SCMM provides an in-game F9 library
and an accompanying standalone mod manager for archives, profiles, settings,
dependency checks and recovery.

## Requirements
- Legitimately installed Sandcastle on Steam, Windows x64, build 27471280.
- Official BepInEx Unity IL2CPP Windows x64 6.0.0-be.794 + 54792c7:
  https://builds.bepinex.dev/projects/bepinex_be/794/
- Microsoft .NET 10 Desktop Runtime, obtained separately.

## Installation
Read the included README. Choose one installation owner: the provided
PowerShell installer, or Vortex with the optional Sandcastle game extension.
Never combine the two. Back up saves, start with a vanilla profile and only
approve plugins you trust. F9 toggles the in-game manager; F2 stops the managed
mod session. Profile changes require offline review/approval and restart.

## Verified scope
Testing covered title-screen startup, two original managed sample plugins,
scene observation, runtime stop/cleanup and optional Vortex deployment/purge.
No existing saved world was opened. No construction hooks, new building pieces,
custom maps, or asset injection are claimed. Example source is included as SDK
documentation, not installed as gameplay mods. Unknown game builds block
managed activation; new builds require investigation and updated releases.

SCSE managed plugins are trusted code running with your Windows permissions.
No automatic mod downloads or update execution. The CLI contains an explicit,
optional HTTPS metadata retrieval command with no production feed. Generated
BepInEx/Vortex files may remain after purge. See recovery instructions.

## Credits and permissions
Unofficial, not endorsed by the game developer/publisher or third-party
projects. Original project code and documentation are licensed under MIT.
Game files, loader files and the full .NET runtime are not bundled. Microsoft
apphost components retain their accompanying licenses.

[Source and issue tracker](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem)
