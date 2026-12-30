# Sandcastle Script Extender + Mod Manager 0.11.0 preview

Download **Sandcastle-Modding-Ecosystem-v0.11.0-preview.zip** for the combined framework. The separate Vortex extension is optional. Check your download against **SHA256SUMS.txt**.

**Target** — Sandcastle Steam build 27471280 on Windows x64, [BepInEx Unity IL2CPP win-x64 build 794](https://builds.bepinex.dev/projects/bepinex_be/794/) (+54792c7) and [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The loader is a separate download.

## Changes

- **F9 → F1** opens Next launch. Click a row or use F3/F4. Press F10 to enable or disable an approved plugin. Change settings with the mouse. F5 discards edits. Press F11 twice to confirm, then restart.
- Save protection can compare snapshots against the approved next launch, including changed settings and load order.
- Plugin authors can subscribe to frame updates alongside scene events. Examples are source files only.
- The desktop manager retains on-demand GitHub update checks. Unknown game builds block plugin activation.

## Upgrade safely

Back up your saves and vault, disable your old runtime profile and use the previous installation method for removal. Choose [manual installation and recovery](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.11.0-preview/docs/RELEASE-CANDIDATE.md) or [Vortex](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.11.0-preview/docs/VORTEX.md). Reapprove trusted plugins on the desktop. Plugins have your Windows permissions.

**Preview limits** — Windows automation checks the adapter's Unity calls against the previous release, exercises the extracted applications, maps both archives through the Vortex installer and restores a synthetic save copy. A live 0.11 game session and world physics still need verification. Start at the title screen and use a disposable test world. Custom pieces, asset injection and maps are outside this preview.
