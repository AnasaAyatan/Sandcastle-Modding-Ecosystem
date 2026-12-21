# Single-product release strategy

Repository name: Sandcastle-Modding-Ecosystem (proposed).
Both SCSE and SCMM have one product version; no separate user downloads are required.
When runtime testing and authorization are completed, assemble one versioned archive:

Sandcastle-Modding-Ecosystem-vX.Y.Z.zip

The same byte-identical ZIP and SHA-256 will be listed on GitHub Releases and
Nexus Mods, subject to their requirements and applicable permissions. The Nexus
listing will be one mod, not separate script extender and manager listings.
Future package content: shared bootstrap, SCSE runtime, SCMM UI/core, compatibility
catalog, recovery utility, installation/rollback instructions, appropriate notices,
and only original or properly redistributable files.

A release pipeline should compile, run tests, validate package contents, generate
checksums and produce a candidate archive. Publishing is an explicit,
owner-approved action, not an automatic side effect of every commit. SDK generation
must reference a user's lawfully installed copy; no game files, extracted assets or
game interop assemblies are redistributable project outputs.

Phase 5 remains a source-only diagnostic prototype. It must not be uploaded as a playable
Nexus mod. Public source release and licensing are pending owner choice and
appropriate permission review. No credentials, raw installation audits or
personal save data belong in source control.
