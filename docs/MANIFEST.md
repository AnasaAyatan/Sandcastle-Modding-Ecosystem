# Mod manifests v1 (draft)

Each selected JSON file has these mandatory fields: schemaVersion (1), id, name,
version, apiVersion, gameBuilds, dependencies and conflicts. Values are case
sensitive; IDs are lowercase ASCII letters, digits, dot, underscore or hyphen
(3–80 characters, first character alphanumeric). Explicitly declare the intended
Steam builds. Dependencies contain id and version. Conflicts are IDs.

Phase 1 supports only stable integer MAJOR.MINOR.PATCH versions. Exact versions,
*, comparison operators (=, >, >=, <, <=), and space-separated AND comparisons
are supported. Prereleases, build metadata, OR, caret and tilde ranges are rejected.
There is one selected version per ID. This is a validator/topological planner,
not yet a package downloader or version-selection solver.

The planner rejects invalid metadata, incompatible APIs/builds, missing or
incompatible dependencies, duplicate IDs, self-dependencies, cycles and declared
conflicts. Whole plan is rejected; no partial load order is returned. Independent
mods are sorted ordinally for reproducibility.

Later schema versions will add asset metadata, settings, executable entry points,
save requirements and capability declarations after runtime design review.
No executable content is consumed by this milestone.
