# Modular packages — 0.12.1 review

Pick the Player bundle for normal use, the complete bundle for all tools, or the individual modules. All archives have
their own inventory checksum list; download checksums cover each archive.
The GitHub and Nexus builds are separate distributions; the Nexus desktop and
CLI omit remote release checks and catalog downloads.

| Archive (v0.12.1) | Purpose |
| --- | --- |
| Sandcastle-Player | Recommended main download: runtime, in-game manager and desktop approval tool. External loader and .NET runtime are separate. |
| Sandcastle-Runtime | Three game adapter DLLs and notices. The only framework package deployed to the game. BepInEx 794 is separate. |
| Sandcastle-Desktop | Standalone desktop manager; use it for graphical profile approval. Extract outside Steam. |
| Sandcastle-SDK | Plugin SDK, examples and documentation. |
| Sandcastle-Recovery | Standalone CLI and manual installation/recovery script; supply the matching runtime adapter folder for installation. |
| Sandcastle-Modding-Ecosystem | Complete alternative bundle, preserving the original installation layout. |
| Sandcastle-Vortex-Extension-v0.2.1 | Optional Vortex extension for player, runtime-only or complete deployment. Obtain it from the reviewed GitHub build. |

Desktop or Recovery is needed for the first approval and for approval after an
upgrade, even if the in-game panel opens without it. The SDK is not required
for players. Standalone desktop and CLI packages keep their own managed
dependencies intentionally so they run outside the game and independent of
each other. Do not combine the modules in one directory or enable more than one runtime-containing package. Both distributions contain identical runtime DLLs.

Before upgrading, close the game, disable your prior approval, record settings
and back up your saves and vault. Remove the previous deployment using its
original owner and tools. Use the same version for runtime, desktop and CLI;
reapprove after upgrading. Do not reuse a new installer to recover a previous
version.

See [player](PACKAGE-PLAYER.md), [runtime](PACKAGE-RUNTIME.md), [desktop](PACKAGE-DESKTOP.md),
[SDK](PACKAGE-SDK.md), [recovery](PACKAGE-RECOVERY.md), and
[complete bundle](RELEASE-CANDIDATE.md) instructions.

This is a review candidate, not a published v0.12.1 release. The 0.12.0
archives remain unchanged. Before publication, complete live acceptance and
review the platform's security requirements. A checksum confirms integrity,
not malware absence or author identity.
