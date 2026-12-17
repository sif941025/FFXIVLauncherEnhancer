# SqPack Font Manager

The font workflow has been moved away from XivAlexander. Font packages are staged locally and converted into an explicit list of FDT/TEX resources for the SqPack writer.

## Workflow

1. Create a font replacement using the standalone Font Generator and export it as `.ttmp2`.
2. Import the `.ttmp2` file in the Enhancer SqPack Font Manager.
3. The app validates the MPL/MPD archive, path safety, payload ranges, FDT/TEX entries, and package SHA-256.
4. For Wizard packages, select the exact options to include. Single-selection groups are enforced.
5. Preview the planned resource replacements, including the full SqPack path, DAT identity, MPD offset/size, and `IsDefault` flag.

Only `.ttmp2` is accepted. Legacy `.ttmp` and loose `.mpl` import paths have been removed. The TTMP2 `1.3s` manifest version remains supported.

## Important status

The current build stages packages and previews an apply plan. It does not yet write to live FFXIV `.dat`, `.index`, or `.index2` files. There is no Apply operation until the transactional SqPack backend, process guards, per-file backups, SHA-256 verification, rollback journal, and interrupted-write recovery are implemented and tested.

See [RESOURCE_LOADER_PLAN.md](RESOURCE_LOADER_PLAN.md) for the technical writer requirements and licensing analysis.