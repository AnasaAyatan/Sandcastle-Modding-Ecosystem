# Public preview 0.10.0 — release preparation

**Status: owner-approved MIT license; final preview archives staged on Windows; public distribution review pending.**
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

These are the exact staged upload candidates. The ZIPs have not been uploaded
or installed as repackaged archives. The executable and SDK entry bytes are
unchanged from the reviewed originals. Retain both originals and the final
SHA256SUMS.txt. Do not recreate the ZIPs unnecessarily: changing ZIP metadata
can change their hashes. The working tree was clean after staging. Packaging
did not modify the game, saves, Vortex settings, or repository visibility.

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
  Because Nexus restricts network-capable uploads, request staff review before
  uploading the combined framework. Source can be provided privately for review.
  Contact support@nexusmods.com. Do not publish a misleading placeholder.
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

Review the output SHA256SUMS.txt, publication notes, and applicable notices.
Keep the existing source and binary audit trail. Publish the same combined ZIP
on GitHub Releases and the Sandcastle Nexus listing after approval. The
optional Vortex game extension is a separate extension listing/distribution,
not a second gameplay framework. Vortex extension version 0.1.0 matches its
info.json; game ID is 11675. See docs/VORTEX.md.

Do not publish logs, save data, private inventory, loader quarantine, SDK
generated interop DLLs, signing keys, Steam account identifiers or local paths.
Do not publish until distribution questions and license notices are resolved.
