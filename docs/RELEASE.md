# Release history and packaging

[0.10.1 preview](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.10.1-preview) adds on-demand online release checks in the desktop manager and CLI. The in-game adapter, SDK and Vortex extension remain byte-identical to 0.10.0. The package keeps the original executable hosts and license notices, rebuilds the SCMM DLLs and omits debug symbols. See [update behavior](COMPATIBILITY.md) and the [Windows packaging workflow](../.github/workflows/online-preview.yml).

[0.10.0 preview](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.10.0-preview) is the first public GitHub prerelease. It contains one combined SCSE + SCMM download, an optional Vortex game extension and a SHA-256 list. The GitHub source archives are for developers. Players should download the combined ZIP.

- [Install or recover the preview](RELEASE-CANDIDATE.md)
- [Review the tested builds, archive hashes and limitations](PUBLIC-PREVIEW.md)
- [Build and test from source](DEVELOPMENT.md)

## Maintainer notes

The Windows packaging script `scripts/Prepare-PublicPreview.ps1` stages a new directory from reviewed input archives. It adds the license and .NET apphost notices, checks that the executable payloads match and records new archive checksums. It performs no installation or publication. Keep the published ZIPs intact. A regenerated archive may have a different hash.

Keep the framework and extension version numbers independent. Never include game data, generated Unity assemblies, private inventories, saves, loader binaries or build credentials. Record the build, packaging revision and checksums for each channel separately. The SCMM CLI in the GitHub release includes an optional HTTPS catalog command. A Nexus package needs a separate review of its network behavior and site requirements before submission.
