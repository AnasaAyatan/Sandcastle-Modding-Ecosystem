# Single-product release strategy

SCSE and SCMM share one version and one combined framework download.
Version 0.10.0 has passed a limited Windows managed-runtime and Vortex
acceptance trial. The project owner approved licensing original project
source under MIT on 2026-12-27. See [public preview preparation](PUBLIC-PREVIEW.md)
for verification, distribution review, release steps and limits.

The same final, checksummed combined ZIP is intended for GitHub Releases
and Nexus Mods. The optional Vortex game extension is a distinct extension
package, not a second required mod. Only original or properly redistributable
files are permitted; game files, extracted assets, game interop assemblies,
and private installation/save data are not release outputs.

Use [candidate instructions](RELEASE-CANDIDATE.md) for verified installation
and recovery. Use scripts/Prepare-PublicPreview.ps1 to stage the original
verified archives with license documentation and new checksums. The script
does not install, launch, upload, or publish anything. Public distribution
is conditional on reviewing applicable terms, permissions and third-party
notices; no automatic publishing or game-version upgrade is implied.
