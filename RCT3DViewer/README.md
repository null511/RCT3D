# RCT-3D viewer development

For installing and using a release, start with the [RCT-3D quick start](../README.md). This project contains the .NET 10 application, Vulkan renderer, park UI, and managed bindings to the pinned OpenRCT2 fork.

- [Asset formats](ASSETS.md): vehicle, path, scenery, and terrain assets.
- [Renderer notes](Render/README.md): profiling, render behavior, and resource ownership.
- [Positional audio](Audio/README.md) and [native integration](../docs/README-integration.md).
- [Shader compiler](../ShaderCompiler/README.md) and [release packaging](../packaging/README.md).

## Get the source

```powershell
git clone --recurse-submodules https://github.com/null511/RCT3D.git
cd RCT3D
```

For an existing checkout, run `git submodule update --init --recursive` at its root. To rebuild from a release, use the attached combined source archive; it already contains the matching `OpenRCT2` sources.

## Build and run

Install the .NET 10 SDK. From the repository root in a Visual Studio Developer PowerShell with the C++ build tools installed:

```powershell
MSBuild .\RCT3DViewer\RCT3D-Viewer.csproj /restore /p:Configuration=Release
dotnet run --project .\RCT3DViewer\RCT3D-Viewer.csproj --configuration Release --no-build
```

The Windows build compiles Slang shaders, builds only `libopenrct2.vcxproj`, and copies the native adapter and viewer assets. To use a prebuilt adapter with the matching ABI:

```powershell
MSBuild .\RCT3DViewer\RCT3D-Viewer.csproj /restore /p:Configuration=Release /p:BuildNativeAdapter=false /p:OpenRCT2AdapterDll="D:\path\to\libopenrct2.dll"
```

On Linux, use the prerequisites and CMake options in the [release workflow](../.github/workflows/release.yml) to build only the shared `libopenrct2` target. Publish for `linux-x64` with `BuildNativeAdapter=false` and `OpenRCT2AdapterDll` pointing to that `.so`. A stock OpenRCT2 library does not provide the viewer ABI.

## Developer launch and configuration

The viewer opens in Menu without initializing a park. To load a specific park on startup, set `RCT3D_PARK` before launching. It is consumed once, not on every return to Menu.

```powershell
$env:RCT3D_PARK = 'D:\Parks\MyPark.park'
```

The viewer stores `OPENRCT2_DATA` per user in `RCT3DViewer/game-paths.json` under the platform's local application data directory. Relative paths resolve from the app output directory. Graphics and audio options persist separately in `graphics-options.json` and `audio-options.json`.

**Graphics Options** opens centered in the viewer with Effects, View, Render Distance, Shadows, and Advanced tabs. The contents scroll on smaller windows while Apply and Cancel remain below the tabs. Apply saves changes; Cancel or closing the window restores unapplied changes. View includes live-preview LOD distance thresholds for ride tracks and supports. Effects groups TAA with its sharpening control and Bloom with its strength control; sharpening is inactive without TAA. Effects includes Point Lights and Weather Occlusion, both enabled by default. Disabling Weather Occlusion removes overhead sheltering for rain, snow, and surface wetness/snow without disabling weather itself.

Park loading reports weighted overall work and current-task progress, not time remaining. Opaque work such as native park-file loading has no percentage. GPU uploads yield between work units, although a single native or driver call can still pause repainting. **File > Return to Menu** unloads park resources but leaves the window and device alive. Park replacement serializes teardown and initialization, failures return to Menu, and exit waits for owned loading work to finish.
