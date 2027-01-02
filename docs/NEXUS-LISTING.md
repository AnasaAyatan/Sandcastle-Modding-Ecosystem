# Sandcastle Script Extender & Mod Manager

**Version 0.12.0 preview for Windows x64**

Manage trusted C# plugins in Sandcastle with F9. The combined download includes SCSE, the in-game manager, the desktop manager, recovery tools and an SDK. The example plugins are included as source only. You start with no active mods.

## Gameplay API preview

Open F9 then F8 for the game phase, pause state and current item type. Plugins can subscribe to changes in those values, the action and drag phases, and the cursor position. These read-only observations are sampled up to ten times per second. The SDK includes an example that logs item changes.

## Requirements

- Sandcastle on Steam, build 27471280
- The separate BepInEx Unity IL2CPP win-x64 6.0.0-be.794 loader, commit 54792c7
- Microsoft .NET 10 Desktop Runtime for Windows x64

## Getting started

Close the game and back up your saves. Follow the README inside the archive. Choose manual installation or the optional Vortex extension. Keep your recovery files. Import trusted plugins in the desktop manager, check their dependencies, and approve the profile before restarting Sandcastle. Approved plugins run with your Windows permissions.

Press F9 at the title screen. F1 selects Next launch. Use F10 to enable or disable a plugin, adjust available settings and press F11 twice to confirm. Restart for changes to take effect. F2 stops the current session. Use the desktop manager to revoke the profile or recover a save to a separate directory.

This edition excludes remote release and catalog requests. BepInEx can download Unity libraries separately on first launch.

## Preview limits

The 0.10 series reached the title screen with two example plugins. The 0.11 menu was tested at the title screen. The 0.12 gameplay reader was tested with simulated objects. It still needs live verification, including tool changes, construction physics and world compatibility. Test in a disposable world. Unknown builds block activation. This release has no custom building pieces, maps or asset injection.

Unofficial community project, independent of Bubblebird Studio and Future Friends Games. Original project code and documentation use the MIT license. No game files or loader are included. The bundled .NET apphosts retain their license notices.
