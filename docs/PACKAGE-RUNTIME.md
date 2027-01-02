# Sandcastle SCSE + in-game SCMM — v0.12.1 review build

This is the small runtime-only package for Windows x64, Steam build 27471280.
It contains three compiled SCSE assemblies in `adapter/`, the project license,
this guide and a checksum list. No loader, desktop manager, SDK examples or
installation utility is bundled.

## Set up and upgrade

- Back up your saves and vault; close Sandcastle. Use the exact BepInEx 6
  Unity IL2CPP win-x64 build 794 (54792c7), obtained separately.
- Verify the downloaded ZIP against the release checksum list. Extract to a
  new folder and verify the individual files against its SHA256SUMS.txt.
- Vortex users: install the matching Sandcastle Vortex extension **0.2.0**,
  install the official BepInEx loader and this runtime as separate mods, and
  deploy. Do not also install the complete bundle or run Install.ps1.
  Disable your previous runtime and purge its deployment before upgrading.
- Manual installation: use the matching **Recovery** package or choose the
  complete bundle. Do not mix deployment methods. Keep the recovery journal.

Open F9 at the title screen for the in-game manager. To import and approve
plugins for the first time (or following an upgrade), use the matching **Desktop**
package or the CLI from **Recovery**, extracted outside the Steam directory.
Only approved plugins can be selected from F1. F2 stops the current session.

The 0.12.1 packaging and UI changes are under review. Live operation on this
exact build and existing saves still require acceptance testing. Unknown game
builds and changed runtime approvals remain blocked.

The complete bundle is an alternative, not an additional game mod. Keep one
runtime deployed. The separate SDK is only for plugin development.

Source and guides:
https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem
