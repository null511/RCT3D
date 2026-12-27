# RCT-3D release packaging

The [Package release workflow](../.github/workflows/release.yml) creates a Windows x64 ZIP and an Ubuntu 24.04 x64 tarball. Both are framework-dependent and include the matching native adapter, but not the .NET runtime or original game data. Both use the standard-library Python `archive-release.py` script to check the publish tree (including shaders and `Assets/vehicle/<vehicle>/data.json`), collect notices, and stage the archive without modifying the publish output. Shader validation invokes the Release build of ShaderCompiler produced by the viewer publish, using ShaderDefinitions to verify the manifest and every catalogued SPIR-V variant; packaging therefore requires the .NET 10 SDK and the compiler's build output.

The Ubuntu native build uses `nlohmann-json3-dev` for headers only. The fork's `libopenrct2` target needs `OpenRCT2/src` on its private include path for UI string IDs; it does not need to build the GUI. Publish any native changes to the fork and update the parent repository's submodule pin before running the workflow.

## Prepare a draft release

1. Manually dispatch **Package release** against the desired ref with a numeric version such as `0.1.0`. The run appears as **Package release v0.1.0**. Explicitly enable `build_only` to inspect the `release-assets` Actions artifact without creating a tag or draft.
2. Launch both extracted binary archives, load a park on each platform, and record the OpenRCT2 data version used. Review applicable licenses, redistribution rights, and corresponding-source obligations.
3. Dispatch with `build_only` disabled and a version whose tag and release do not already exist. The release job's `GITHUB_TOKEN` must be allowed to create the tag and draft. Both builds and checksum verification must pass before drafting.
4. Review the draft before making it public. Nothing publishes automatically. If drafting left a partial draft or tag, inspect it and remove only the affected draft and tag before reusing the version, or choose a new version. The workflow never overwrites existing tags or releases.

The draft attaches the two binary archives and `RCT3DViewer-<version>-source.tar.gz`. The combined source archive includes the viewer, build and packaging scripts, and the pinned native fork in `OpenRCT2/`. GitHub's automatic source downloads omit the submodule contents. `SHA256SUMS` remains in the Actions artifact for CI verification; it is not published as a release asset.
