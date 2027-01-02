# Sandcastle Script Extender & Mod Manager

**Version 0.12.1 review for Windows x64**

Manage trusted C# plugins in Sandcastle with F9. The main Player download includes SCSE, the in-game manager and the desktop manager for first-time plugin approval. Separate SDK and Recovery downloads are optional. Obtain BepInEx and .NET separately. A runtime-only or complete package remains available as an alternative. The SDK example plugins are distributed as source only. You start with no active mods.

## Gameplay observation API

Open F9 then F8 for the game phase, pause state and current item type. Plugins can subscribe to changes in those values, the action and drag phases, and the cursor position. These read-only observations are sampled up to ten times per second. The SDK includes an example that logs item changes.

## Requirements

- Sandcastle on Steam, build 27471280
- The separate BepInEx Unity IL2CPP win-x64 6.0.0-be.794 loader, commit 54792c7
- Microsoft .NET 10 Desktop Runtime for Windows x64

## Getting started

Close the game and back up your saves. Follow the README inside the archive. Choose manual installation or the optional Vortex extension. Keep your recovery files. Import trusted plugins in the desktop manager, check their dependencies, and approve the profile before restarting Sandcastle. Approved plugins run with your Windows permissions.

Press F9 at the title screen. F1 selects Next launch. Use F10 to enable or disable a plugin, adjust available settings and press F11 twice to confirm. Restart for changes to take effect. F2 stops the current session. Use the desktop manager to revoke the profile or recover a save to a separate directory.

This edition excludes remote release and catalog requests. BepInEx can download Unity libraries separately on first launch.

## Supported scope and limitations

On the same-version 0.12.0 preview the owner verified Vortex deployment, two approved example plugins running, restart of the approved profile and the displayed game phase changing from Stop to Play. Basic construction was reported to work in the test world. Tool-change identification, individual next-launch changes, comprehensive construction physics and existing-world/save compatibility remain unverified. The review build adds modular packaging and manager polish, not new gameplay APIs. The new build still requires live acceptance. Test in a disposable world. Unknown builds block activation. Custom building pieces, placement/removal hooks, maps and asset injection are not included. If the desktop folder picker selects a Steam directory, cancel and open a dedicated existing vault outside Steam.

Unofficial community project, independent of Bubblebird Studio and Future Friends Games. Original project code and documentation use the MIT license. No game files or loader are included. The desktop launcher retains its .NET apphost license notices.
