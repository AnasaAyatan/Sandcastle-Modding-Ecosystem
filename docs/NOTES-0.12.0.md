# Sandcastle Script Extender + Mod Manager 0.12.0

Download **Sandcastle-Modding-Ecosystem-v0.12.0.zip** for the combined framework. Check the ZIP against **SHA256SUMS.txt**. The Vortex extension is optional.

## Gameplay observations

Open **F9 → F8** to see Sandcastle's game phase, pause state and active item type. Try it at the title screen with an empty profile, then on a new disposable beach. Pick up and put down a tool to check that the label changes.

Plugin authors can subscribe to read-only snapshots of the active item, cursor position and interaction phases. The [SDK guide](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.12.0/docs/SDK.md#gameplay-observations-in-012) includes a sample that reports tool changes. The callback runs on the game thread up to ten times per second. API 0.1.0 and existing SDK assembly bindings are retained.

## Requirements and upgrades

Use Steam build 27471280 on Windows x64, [BepInEx Unity IL2CPP win-x64 build 794](https://builds.bepinex.dev/projects/bepinex_be/794/) (+54792c7) and [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). Keep a single loader installation. Back up your saves and vault, record any F1 overrides, and disable the previous runtime approval before upgrading. Use your previous deployment method for removal. Choose [Vortex](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.12.0/docs/VORTEX.md) or [manual installation](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/blob/v0.12.0/docs/RELEASE-CANDIDATE.md) and reapprove trusted plugins. Approval resets F1 overrides.

Windows automation exercises the reader against simulated game objects and checks both packages. The owner tested the same-version preview on Steam build 27471280 and BepInEx 794: Vortex deployment, two approved example plugins running, restart of the approved profile, and game phase changing from Stop to Play were observed. Basic construction was reported to work. Tool identification, individual next-launch override persistence, existing saves and comprehensive construction physics remain unverified. A desktop vault picker difficulty was worked around using the reviewed CLI approval. The regular release changes the distribution branding and package names; the runtime API is unchanged. The reader exposes observations only. Custom pieces and terrain editing are outside this release.
