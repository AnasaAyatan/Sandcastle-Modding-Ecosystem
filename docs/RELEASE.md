# Release history and packaging

## Unreleased maintenance — 0.12.1

- Distribution: Player bundle, runtime-only, desktop, SDK and recovery modules with independent archive manifests, plus the complete bundle; Vortex extension 0.2.1 supports the exact Player and runtime-only layouts. See [package guide](MODULAR-PACKAGES.md).
- Desktop: paste an existing vault path directly, see the actual active vault separately, and retain package selection on refresh. Replacement versions are filtered to the same mod ID.
- In-game: reselecting a tab retains its row selection; the Compatibility report no longer overlaps the library caption.
- Verification: the live monitor now pins the published 0.12.0 release bytes and supports the restart test for that release. Both build channels independently verify every packaged file against their checksum manifest.
- The cleanup branch is for review and testing. The published 0.12.0 archives and release tag are unchanged. Runtime approval, compatibility and save-protection rules remain in place.


[0.12.0](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.12.0) is the regular distribution of the previously tested 0.12.0 preview. It adds gameplay observations for trusted plugins and a live phase and item display on F8. See the [release notes](NOTES-0.12.0.md) and [sample plugin](SDK.md#gameplay-observations-in-012).

[0.11.0 preview](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.11.0-preview) adds next-launch selection and settings, save comparisons with that selection and a frame callback. See [release notes](NOTES-0.11.0.md) and the [upgrade guide](RELEASE-CANDIDATE.md#upgrading-from-010x-011x-or-0120).

[0.10.1 preview](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.10.1-preview) adds on-demand online release checks in the desktop manager and CLI. The in-game adapter, SDK and Vortex extension remain byte-identical to 0.10.0. The package keeps the original executable hosts and license notices, rebuilds the SCMM DLLs and omits debug symbols. See [update behavior](COMPATIBILITY.md) and the [Windows packaging workflow](../.github/workflows/online-preview.yml).

[0.10.0 preview](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.10.0-preview) is the first public GitHub prerelease. It contains one combined SCSE + SCMM download, an optional Vortex game extension and a SHA-256 list. The GitHub source archives are for developers. Players should download the combined ZIP.

- [Install or recover the framework](RELEASE-CANDIDATE.md)
- [Review the tested builds, archive hashes and limitations](PUBLIC-PREVIEW.md)
- [Build and test from source](DEVELOPMENT.md)

## Maintainer notes

Build the 0.12.1 review packages using [the Windows workflow](../.github/workflows/manager-preview.yml). The GitHub folder contains the four modules, complete ZIP, checksums and optional Vortex extension. The Nexus folder is a separate review artifact with the same modules and complete ZIP. Its desktop and CLI services omit remote requests. Review all listing rules before submitting that edition. Never submit the GitHub ZIP in its place.

The original 0.10.0 Windows packaging script `scripts/Prepare-PublicPreview.ps1` stages a new directory from reviewed input archives. It adds the license and .NET apphost notices, checks that the executable payloads match and records new archive checksums. It performs no installation or publication. Keep the published ZIPs intact. A regenerated archive may have a different hash.

Keep the framework and extension version numbers independent. Never include game data, generated Unity assemblies, private inventories, saves, loader binaries or build credentials. Record the build, packaging revision and checksums for each channel separately. The SCMM CLI in the GitHub release includes an optional HTTPS catalog command. A Nexus package needs a separate review of its network behavior and site requirements before submission.
