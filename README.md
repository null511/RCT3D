# RCT-3D

RCT-3D is an experimental real-time 3D viewer for RollerCoaster Tycoon parks. Open a park with OpenRCT2 and see its terrain, rides, and guests rendered in Vulkan. Orbit over the park, fly through it, or switch to Peep Mode to walk the paths and board rides. RCT-3D is a viewer, not a park editor: it does not save changes to your park.

> [!NOTE]
> Join the [RCT-3D Discord](https://discord.gg/NSc9axJVY7) to follow development, get help with the viewer, share ideas, or find ways to contribute.

## Download and run

[Download the latest release of RCT-3D](https://github.com/null511/RCT3D/releases/latest)

Choose **one** archive from the release's Assets section. Extract it before running the viewer and keep the extracted files together. There is no installer, and you do not need the source archive.

| Platform | Download | Launch from the extracted folder |
| --- | --- | --- |
| Windows x64 | `RCT3DViewer-<version>-windows-x64.zip` | `RCT3D-Viewer.exe` |
| Ubuntu 24.04 x64 | `RCT3DViewer-<version>-linux-x64.tar.gz` | `./RCT3D-Viewer` |

### Requirements

- The [x64 .NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). The .NET SDK is not needed for a release build.
- A Vulkan-capable GPU and driver. On Ubuntu, see the [native prerequisites](docs/README-integration.md) for runtime packages.
- A compatible full OpenRCT2 installation and RollerCoaster Tycoon 2 game data. Have RollerCoaster Tycoon 1 data available if you want to use its parks or assets. The download includes the viewer's adapter, but not OpenRCT2 itself or game data.

## Configure data paths

1. Launch RCT-3D and open **Configuration**.
2. Set `OPENRCT2_DATA` to your OpenRCT2 **data folder** (the folder containing `object`), not the OpenRCT2 executable, and select **Apply**.
3. Check that the OpenRCT2 configuration used by the viewer points to your RCT2 installation and, if applicable, your RCT1 installation. Then select **Load Park** and choose a save supported by OpenRCT2.

## Explore a park

| Mode | Controls |
| --- | --- |
| **Orbital Camera** (default) | Right-drag to pan, middle-drag to orbit, and scroll to zoom. |
| **Free Fly Camera** (in **View**) | Right-drag to look, use **W/A/S/D** to move, **Space** to rise, **Left Ctrl** to descend, and **Left Shift** to move faster. |
| **Peep Mode** | Press **P** to enter or leave. Right-drag to look, use **W/A/S/D** to walk, **Left Shift** to run, and **E** to interact with a nearby ride entrance. The park needs a path. |

Press **F9** or use **Pause** to pause the simulation. Use **File > Return to Menu** to close the park. In **Graphics Options**, adjust render distance or turn on the performance overlay. In **Audio Options**, adjust ride music and vehicle effects separately. Some park objects and sounds are not yet supported.

## Powered by OpenRCT2

[OpenRCT2](https://openrct2.org/) is an open-source reimplementation of RollerCoaster Tycoon 2 that brings the game to modern platforms. RCT-3D runs the OpenRCT2 engine without its game window to load parks and simulate rides, guests, and staff. RCT-3D provides its own 3D renderer and camera controls.

## Project documentation

- [Viewer development](RCT3DViewer/README.md): source builds, rendering, and asset formats.
- [Shader compiler](ShaderCompiler/README.md), [asset extractor](AssetExtractor/README.md), and [texture source assets](AssetSource/README.md).
- [Release packaging](packaging/README.md).

[License](LICENSE.txt)
