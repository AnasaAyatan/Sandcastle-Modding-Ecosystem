# SCSE + SCMM Player edition — v0.12.1 review

One download for the Sandcastle Script Extender, in-game F9 manager and
desktop manager for importing and approving trusted plugins. It contains
the three original game adapter assemblies and the desktop executable,
its managed assemblies, compatibility catalog, licenses and checksum list.
It does not include game files, BepInEx, a .NET runtime, SDK examples,
developer tools or the command-line installer/recovery tools.

## Requirements

- Sandcastle on Steam, Windows x64, build 27471280.
- [BepInEx 6.0.0-be.794 Unity IL2CPP win-x64](https://builds.bepinex.dev/projects/bepinex_be/794/),
  commit 54792c7. Obtain it separately from its official distributor.
- [Microsoft .NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).
- If using Vortex, the matching Sandcastle Vortex extension **0.2.1**,
  distributed separately in the review build. Do not import this package
  through extension 0.2.0 or an earlier version.

## Install

Close Sandcastle and back up your saves and vault. If upgrading, record
custom settings, disable your old runtime approval, then remove the old
deployment using its original installation owner. Never install multiple
SCSE runtime packages together. Verify the archive and the SHA256SUMS.txt
inside it before installing. Keep the extracted archive outside Steam.

**Vortex:** install/update the Sandcastle Vortex extension, restart Vortex,
and manage Sandcastle. Install the official loader and this Player ZIP as
separate mods, then deploy. Confirm that both use the reviewed framework
/ loader mod type and stop on unexpected file conflicts. Do not run a
manual installer or manually copy files into a Vortex-controlled game.
The manager is deployed to
`<Sandcastle>/SCMM-Vortex/Framework/manager/SCMM.Desktop.exe`.

**Manual:** use the matching optional Recovery package for a journalled
installation with save backup and collision checks. Its Install.ps1 accepts
`-AdapterRoot` pointing to this extracted package's adapter directory,
and `-LoaderZip` pointing to the official BepInEx ZIP. Follow the recovery
package instructions and keep the recovery journal. The desktop manager
remains outside Steam at `manager/SCMM.Desktop.exe`.

## Use

Launch Sandcastle and press F9 at the title screen. Exit the game before
using SCMM.Desktop.exe. Probe the installation, choose a dedicated vault
outside Steam, import trusted plugins, review dependencies and approve the
runtime profile. Plugins run with your Windows permissions. Restart
Sandcastle, press F9 and F1 to select approved plugins for the next launch.
F2 stops the current session; F8 shows compatibility. Changes to the
approved profile require review and approval in the desktop manager.

Unknown game fingerprints and stale approvals block managed activation.
Test this review build in a disposable world; keep existing saves closed.
For a Vortex uninstall, close the game, disable this Player package and
purge through Vortex (purge also affects other deployed mods for this game).
For a manual uninstall use the matching recovery journal and original
installation owner.

Source and guides:
https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem
