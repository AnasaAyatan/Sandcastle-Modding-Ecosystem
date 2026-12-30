# Public preview 0.10.0 verification record

[Published on GitHub](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.10.0-preview). The [release verification run](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/actions/runs/52660322660) checked the tag and verified the SHA-256 checksums of all three downloads. The [build and tests for this tag](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/actions/runs/52659930776) passed.

The project is unofficial and independent of Bubblebird Studio, Future Friends
Games, Valve, BepInEx and Nexus Mods. The MIT license covers original project
code and documentation only; it does not license the game, trademark, loader,
Microsoft executable host or other third-party dependencies.

## What has been verified

- Windows x64, Sandcastle Steam app 3216520, build 27471280, Unity 6000.4.10f1,
  IL2CPP, BepInEx 6.0.0-be.794 + 54792c7.
- Two original managed SDK examples started in dependency order and received a
  Beach scene observation. F2 stopped the managed session; reverse cleanup was
  observed. The examples are development source, not installed gameplay mods.
- F9 in-game manager, standalone package vault, profiles, dependency checks,
  explicit immutable runtime approval, validated settings and draft workflows.
- 261 core and 62 desktop assertions passed in the Windows development run.
- Optional Vortex 0.1.0 extension: live Vortex 2.11.0 discovery, deployment,
  title-screen startup, F9, disable and purge; 12 Node tests passed.
- Original game-file fingerprints and non-log save bytes were unchanged in
  these trials. Generated loader and Vortex files can remain after purge.
  No existing saved world was opened.

This is a functional, limited-scope developer/public preview, not a guarantee
of arbitrary mod, world or construction compatibility. Unknown or changed
game binaries fail closed for managed activation. No native construction API,
custom piece/asset injection, automatic Nexus download, synchronized Vortex
profiles, automatic binary update or production signed catalog feed is shipped.
Managed plugins run with the user's permissions, not in a sandbox.

## Final archive staging result (2026-12-27)

The owner successfully ran the Windows packaging regression suite and
`Prepare-PublicPreview.ps1`. All ten script
parse/alias checks, four apphost notice resolution checks and the synthetic
ZIP layout/hash verification passed. The exact tested input archive digests
were accepted; the final archive payload comparison verified 40 unchanged
framework entries and four unchanged extension entries. Microsoft notices
were read from the installed SDK distribution. GitHub Actions Build and test
for this packaging revision also completed successfully (run 52201331172).

| Final distribution file | Bytes | SHA-256 |
| --- | ---: | --- |
| Sandcastle-Modding-Ecosystem-v0.10.0-preview.zip | 777073 | `52B257DC0696B3EE3A12C93AD06F494F7C89649BF63C818CB828A8E5B04AF5E3` |
| Sandcastle-Vortex-Extension-v0.1.0.zip | 19595 | `FECF4706FD141F6ADC9037BCFD610A13732C705371928FC0D3EE7FC643EFDA27` |

These are the published archives. The final ZIPs were verified offline. The Windows title-screen tests used the earlier candidate archives with the same executable and SDK bytes. Historical ZIP digests in trial reports refer to those earlier packages. Use the table above or the published [SHA256SUMS.txt](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/download/v0.10.0-preview/SHA256SUMS.txt) for downloads.

## Distribution review

Sources checked 2026-12-27:

- Steam Subscriber Agreement section 2.G:
  https://store.steampowered.com/subscriber_agreement/
  It restricts modification and reverse engineering absent applicable permission
  or legal exceptions. The public Sandcastle store page did not show a separate
  EULA. That is not proof of permission. Ask the developer/publisher to clarify
  authorization for this community framework and whether any Valve permission
  or additional conditions apply; retain the response privately.
  Official developer contact: contact@bubblebirdstudio.com
  (https://sandcastlegame.com/).
- Nexus file submission guidelines:
  https://help.nexusmods.com/article/28-file-submission-guidelines
  No game files, proprietary assets, generated interop assemblies or loader
  binaries are included. The CLI has an explicit bounded HTTPS catalog-fetch
  command, but no default endpoint, automatic update, code download or telemetry.
  The GitHub package has not been submitted to Nexus. Review any offline
  variant against the current policy before submitting it.
- .NET executable apphosts embed Microsoft components even in a framework-
  dependent publish. Review the exact Windows apphost pack license and notices
  accompanying the SDK used to build the candidate and include them in the
  framework README. https://github.com/dotnet/core/blob/main/license-information.md
  Installed packs may omit the notice files; the official installed .NET layout
  places LICENSE.txt and ThirdPartyNotices.txt at the SDK root
  (https://learn.microsoft.com/dotnet/core/distribution-packaging).
  The packaging script prefers the exact pack notice pair, then the installed
  distribution root pair, only after confirming the matching native apphost
  exists. Supply -HostNoticeDirectory for an archived matching distribution
  if neither location has complete notices. The full .NET Desktop Runtime and
  BepInEx are separately obtained dependencies.

## Packaging and publication

Run scripts/Prepare-PublicPreview.ps1 with the two exact previously verified
ZIPs. The script creates a separate staging folder; it does not rebuild game
code, install, launch, upload, or make the repository public. The only changes
to the combined ZIP are the top-level package README and its checksum list;
the extension gets a LICENSE file. The new archives have new hashes. Their
payload is compared against the reviewed originals; the repackaged ZIPs have
not themselves had a live installation trial.

The optional Vortex extension is a separate download, version 0.1.0, for Nexus game ID 11675. See the [Vortex guide](VORTEX.md). Keep private trial data, logs, game files and loader binaries out of release assets. See the [release guide](RELEASE.md) for packaging notes.
