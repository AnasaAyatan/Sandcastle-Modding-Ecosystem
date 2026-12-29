**SCMM can now check for updates from GitHub.** Open the desktop manager, choose **Compatibility → Check for updates**, then use **View release on GitHub** to review the download. You can copy the framework ZIP's SHA-256 directly from the manager.

### Downloads

- **Sandcastle-Modding-Ecosystem-v0.10.1-preview.zip** is the main download. It contains SCMM 0.10.1 tools, the tested SCSE 0.10.0 in-game adapter and the 0.1.0 plugin SDK.
- **Sandcastle-Vortex-Extension-v0.1.0.zip** is optional. If you already have this version, keep it.
- **SHA256SUMS.txt** lists both ZIP checksums.

### Already using 0.10.0?

Close the game and desktop manager. Extract the combined ZIP into a new folder outside Steam and open its `manager\SCMM.Desktop.exe`. The adapter and SDK are unchanged, so you can use the new desktop tools without reinstalling the loader or touching your game directory. Keep your previous installer folder and recovery journal.

### First installation

Use Sandcastle on Steam build **27471280**, Windows x64, the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and the separate [BepInEx 6 build 794](https://builds.bepinex.dev/projects/bepinex_be/794/) **Unity.IL2CPP-win-x64** archive (54792c7). Back up your saves and close the game. Choose [manual installation](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.10.1-preview/docs/RELEASE-CANDIDATE.md) or [Vortex](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.10.1-preview/docs/VORTEX.md). Avoid mixing methods.

Open the in-game panel with **F9**. Use **F2** with the panel open to stop the current managed session. Review and approve trusted plugins on the desktop before restarting. They run with your Windows permissions.

### What goes online

The new check reads public release metadata from GitHub on request. It sends no mod inventory, game fingerprint or save files. It never installs updates or approves plugins. For PowerShell, run `dotnet .\cli\SCMM.Cli.dll check-updates` from the extracted framework folder. Local tools remain usable without a connection.

The existing optional CLI catalog fetch and the separate loader's library downloads are independent. An available release does not grant compatibility with a new game build. Unknown game binaries block managed activation.

### Verification and limits

Windows checks cover the desktop UI, packaged CLI, live GitHub response, local planning and Vortex path mapping. The in-game adapter was tested at the title screen in the previous preview. This package has not been tested in a saved world or with construction physics. No new building pieces, map support or automatic Nexus installation are included.

Unofficial community project. Original source and documentation are MIT licensed. Third-party software retains its own terms.
