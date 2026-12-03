# RCT3DViewer

RCT3DViewer is an experimental real-time 3D viewer for RollerCoaster Tycoon 1/2 park terrain. It uses OpenRCT2 to load park files and extract map surface data, then renders the terrain with Vulkan.

[RCT3D Discord](https://discord.gg/NSc9axJVY7) | [OpenRCT2](https://openrct2.org/)

## Repository layout

- `AssetExtractor` — Utility for extracting RCT sprites. 
- `RCT3DViewer/` — .NET 10 application, Vulkan renderer, camera, terrain materials, shaders, and managed OpenRCT2 adapter bindings.
- `ShaderCompiler/` — build-time Slang shader compiler utility.
- `OpenRCT2/` — OpenRCT2 Git submodule, including the RCT3DViewer native adapter sources and the adapter binary expected by the application.

## Requirements

- For source builds: .NET 10 SDK and Git with submodule support.
- Vulkan-capable graphics hardware and a Vulkan runtime/driver.
- Valid OpenRCT2, RollerCoaster Tycoon 1, and RollerCoaster Tycoon 2 data directories, plus a park file supported by OpenRCT2, to enter the Park screen. Menu does not require game data or native initialization.

The renderer uses Silk.NET Vulkan and Slang shaders. The build compiles `.slang` sources to SPIR-V and includes the viewer assets and native adapter. OpenRCT2 and RCT1/RCT2 data are not bundled.

TAA uses object motion only for visible vehicle pixels. Every non-vehicle fragment that wins the G-buffer depth test writes a zero motion marker, so opaque scenery uses camera-only reprojection even if a vehicle was drawn behind it first. Discarded alpha-cutout fragments do not overwrite the motion attachment, preserving vehicle motion through visible gaps.

## Run a release

- **Windows x64:** Extract `RCT3DViewer-<version>-windows-x64.zip` and run `RCT3D-Viewer.exe` from the extracted folder.
- **Ubuntu 24.04 x64:** Extract `RCT3DViewer-<version>-linux-x64.tar.gz` with `tar -xzf`, then run `./RCT3D-Viewer` from the extracted folder. See the [native prerequisites](docs/README-integration.md) for Ubuntu packages.

Install the [x64 .NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for your operating system before launching. The SDK is not required. Keep the extracted files together: both archives include the viewer's native adapter, but not the .NET runtime, an installer, GPU drivers, or game data. Configure `OPENRCT2_DATA` to point to the data directory from a compatible full OpenRCT2 installation, and set the RCT1/RCT2 paths before loading a park. The data directory contains the `object` subdirectory; do not point at the OpenRCT2 executable or substitute its shared library.

## Get the source

Clone the repository and initialize its submodules:

```powershell
git clone --recurse-submodules https://github.com/null511/RCT3D.git
cd RCT3D
git submodule update --init --recursive
```

If the repository is already cloned, run `git submodule update --init --recursive` from its root.

## Configure data paths

The application starts in **Menu**, with Load Park, Graphics Options, Configuration, and Exit. Configuration has editable `RCT1_PATH`, `RCT2_PATH`, and `OPENRCT2_DATA` fields, each with a folder picker. Apply saves the paths for the next park load; Cancel or closing the window discards edits. Empty fields can be saved, but loading requires all three directories. Errors are displayed without closing Menu.

Paths are saved per user in `%LOCALAPPDATA%\RCT3DViewer\game-paths.json` (the platform's local application data directory). Each path resolves independently in this order: **environment override > saved settings**. Configuration shows the effective source and warns when an environment override supersedes an edited saved value. Empty environment overrides remain invalid rather than falling back to saved paths. Relative data paths resolve from the application output directory. Paths are explicit settings of the embedded viewer instance, not inherited from the main game's OpenRCT2 configuration.

The entry point accepts these environment variables:

| Variable | Purpose |
| --- | --- |
| `RCT3D_OPENRCT2_DLL` | Full path to the viewer-compatible OpenRCT2 adapter. Defaults to `libopenrct2.dll` on Windows or `libopenrct2.so` on Linux beside the viewer. |
| `RCT3D_OPENRCT2_DATA` | OpenRCT2 data directory, including its `object` subdirectory. |
| `RCT3D_RCT1_PATH` | RollerCoaster Tycoon 1 installation directory. |
| `RCT3D_RCT2_PATH` | RollerCoaster Tycoon 2 installation directory. |
| `RCT3D_PARK` | Park/save file to load automatically after the initial Menu frame. |

For example, set paths in PowerShell before launching:

```powershell
$env:RCT3D_OPENRCT2_DATA = 'D:\Games\OpenRCT2\data'
$env:RCT3D_RCT1_PATH = 'D:\Games\RollerCoaster Tycoon Deluxe'
$env:RCT3D_RCT2_PATH = 'D:\Games\RollerCoaster Tycoon 2'
$env:RCT3D_PARK = 'D:\Parks\MyPark.park'
```

Startup reads `RCT3D_` environment variables; `config.ini` is no longer loaded. Graphics Options are shared between Menu and Park and remain persisted separately in `graphics-options.json`.

Park loading displays progress in Menu and switches to **Park** only after successful scene upload. The Park toolbar's **File > Return to Menu** fully unloads simulation and park GPU resources while keeping the window and device alive. A configured startup park is loaded only once, not every time you return to Menu. Loading another park serializes teardown and initialization; failures return to Menu for configuration or retry. Exit during loading waits for owned work to finish safely.

## Camera controls

Each park opens in **Orbital Camera** mode. Hold the right mouse button and drag to pan along the ground, hold the middle mouse button and drag horizontally to rotate freely around the target, and use the mouse wheel to zoom. The camera looks downward at a fixed 26.57-degree angle; panning does not follow terrain height. The camera uses perspective projection and the Graphics Options field of view.

Choose **Free Fly Camera** in the View menu to use the first-person camera: hold right mouse to look, use W/A/S/D to move, Space and left Ctrl to move vertically, left Shift to move faster, and the wheel to adjust speed. Switching between Orbital and Free Fly converts the current view; camera selection is not saved across park sessions.

Toggle **Peep Mode** in the View menu or press P to enter or leave the first-person walking and ride view. Peep entry requires a nearby path: it searches near the orbit target in Orbital mode, or the camera position in Free Fly. Right-drag looks around, W/A/S/D walks, left Shift runs, and E interacts with a nearby ride entrance. Exiting returns to the previous camera mode; selecting a camera in View also exits Peep Mode.

## Infrastructure ownership

`Program.cs` is the DI composition root. App-lifetime settings, UI, window, Vulkan resources, input, and frame coordination are constructor-injected singletons. Managed construction does not initialize Vulkan or input: the window load event initializes Vulkan/ImGui first, then input. Screens submit typed navigation commands that Renderer processes before image acquisition, so they never depend on Renderer itself.

The container owns shared-service disposal; Renderer owns only its event subscriptions and pending/active parks. `ParkScreenFactory` prepares native/CPU startup on background work and constructs the explicitly owned park graph on the render thread. Shutdown disposes parks before shared input, Vulkan/ImGui, and the window. Per-park objects are not registered as root-container transients or retained until application exit.

## Build and run

From the repository root in a Visual Studio Developer PowerShell:

```powershell
MSBuild .\RCT3DViewer\RCT3D-Viewer.csproj /restore /p:Configuration=Release
dotnet run --project .\RCT3DViewer\RCT3D-Viewer.csproj --configuration Release --no-build
```

The Windows application build compiles Slang shaders, builds only the base OpenRCT2 `libopenrct2.vcxproj` target, and copies the adapter and viewer assets to the output directory. It does not build the full OpenRCT2 solution. To use a prebuilt adapter with the ABI expected by the current viewer, skip the native build and supply the library path:

```powershell
MSBuild .\RCT3DViewer\RCT3D-Viewer.csproj /restore /p:Configuration=Release /p:BuildNativeAdapter=false /p:OpenRCT2AdapterDll="D:\path\to\libopenrct2.dll"
```

## Prepare a draft release

Both release jobs use `packaging/archive-release.py` to validate the published files, collect license notices, and build the platform archive without modifying the publish directory. The script uses Python's standard library and runs on the target operating system.

In GitHub Actions, manually run **Package release** against the desired ref with a numeric version such as `0.1.0`. Leave `build_only` enabled (the default) to download and inspect the `release-assets` artifact without creating a tag or draft. After validating both archives, run with `build_only` disabled and a version whose tag (`v0.1.0`, for example) and release do not already exist. Both builds must pass before the workflow creates a draft with the binary archives, matching source archives, and `SHA256SUMS`. The repository must allow the release job's `GITHUB_TOKEN` to create the tag and draft.

Before publishing the draft, verify the checksums, launch and load a park from both extracted archives, and record the OpenRCT2 data version used. Review applicable licenses, redistribution rights, and corresponding-source obligations. Nothing publishes automatically. If drafting fails after the tag or draft was created, inspect the partial state; remove only that draft and tag before retrying the same version, or use a new version. The workflow never overwrites existing releases or tags.

## Ride vehicle models

Each car in `RCT3DViewer\Rides\Vehicles\*.json` can optionally specify a static glTF/GLB model:

```json
{
  "cars": [
	{
	  "model": "canoe.glb",
	  "modelScale": 1.0,
	  "size": [0.4, 0.24, 2.0],
	  "localOffset": -0.02
	}
  ]
}
```

Model paths resolve relative to the application's `Assets\Models\Vehicle` directory, not the current working directory or the user's home. Subdirectories are allowed; absolute paths and paths outside that directory are rejected. Only vehicle types needed by the current park load models, with one shared model reference per type; there is no startup preloading or separate asset cache. Newly appearing vehicle types load on demand.

`modelScale` defaults to `1.0`, must be finite and positive, and is baked into mesh vertices and bounds once at load time. Models retain their authored origin and axes (Y up, X width, Z length), without automatic centering or height fitting. Existing `localOffset`, `worldOffset`, and `cameraOffset` retain their meanings. Cars marked reversed by OpenRCT2 are rotated 180 degrees around their local Y axis before their movement and body rotations; their track movement is unchanged.

Missing or null `model` uses the existing cube. A configured model that cannot load logs an error once per type per park and also uses the cube. `size` controls only that cube and is baked into its shared geometry; it does not resize imported models. Both model and cube instances carry only pose and dynamic primary vehicle color. The shader multiplies authored base-color RGB by the linearized per-instance color, preserving textures and opacity. Geometry/materials are shared by differently colored vehicles of the same type, and park-specific resources are released on unload/replacement.

## Path accessory models

Place each bin, lamp or bench model at `RCT3DViewer\Assets\Models\Path\<object-id>\model.glb`, for example `Path\rct2.footpath_item.litter1\model.glb`. The folder name must exactly match the loaded OpenRCT2 object's identifier. Models retain their authored scale and origin; Y is up, and the unrotated model is placed at the northwest path edge before rotating for other edges. One world unit is one third of a path tile.

Only matching models are rendered; unmatched accessories are skipped and their identifier hashes are logged. The old lamp and bench manifests and default models are not used as fallbacks. Raw legacy DAT objects can have no modern identifier, so they cannot necessarily match these folders. Unsupported path additions such as fountains are not rendered by this catalog. A directory without `model.glb` or a model that fails to load reports an error.

## Stall models

Place each shop or facility model at `RCT3DViewer\Assets\Models\Stall\<object-id>.glb`, using the exact loaded OpenRCT2 ride object identifier, for example `rct2.ride.tlt1.glb`. Different objects in the same ride category need their own filenames. Models keep their authored scale and origin: Y is up, the origin is at the center of the tile at base height, and the front faces +Z. One tile is three world units wide. The viewer rotates the model with the stall direction.

Single-tile objects without matching models retain their blue placeholders and log their object ID hashes. Multi-tile shops also retain placeholders. Matched models that cannot load report an error. Modern object identifiers are used as loaded; a raw legacy DAT with no modern identifier uses its legacy descriptor instead, which may not match the modern filename. No automatic aliasing is assumed.

## Vehicle reference sprites

AssetExtractor exports four primary flat-track directions for every car type defined by a ride object's metadata. It reads metadata from a `.parkobj` file or, with `--vehicle-metadata`, from a separate JSON file for a DAT source. Configure `OPENRCT2_BIN` in `AssetExtractor\configuration.py`.

For example, to extract the Mine Train coaster:

```powershell
Set-Location .\AssetExtractor
.\.venv\Scripts\python.exe main.py --export-vehicle "C:\Program Files\OpenRCT2\data\object\rct1\ride\rct1.ride.mine_trains.parkobj"
```

The full raw sprite set and original drawing offsets are saved under `RAW_DIR\Vehicles\<object-id>\<source-name>`. Primary views and `reference_views.json` are written under `OUTPUT_DIR\vehicles\<object-id>`, with one `car-<type>-view-<direction>.png` per car type and cardinal direction. The selected PNGs are copied unchanged, without color remapping or rider overlays; the sidecar records each source image index and drawing offset.

Output paths follow `configuration.py` and resolve relative to the working directory when configured as relative paths. Reruns replace only the named final outputs. Missing files, incompatible metadata, or export failures report an error and return a nonzero exit code. Running without `--export-vehicle` keeps the existing extraction/processing workflow; the vehicle command does not process vegetation or deploy assets into the viewer.

## Path sprites and textures

From the `AssetExtractor` directory, run:

```powershell
.\.venv\Scripts\python.exe main.py --export-paths
```

Configure `OPENRCT2_BIN` in `configuration.py`. The command discovers `.parkobj` and `.json` footpath surface objects in the installed OpenRCT2 object groups, excluding invisible path and queue surfaces. It exports each complete sprite set to `RAW_DIR\Paths\<object-id>`, with original drawing offsets in `sprite_offsets.json`. Raw exports include preview and slope sprites. OpenRCT2 resolves referenced game sprites using its own data configuration and may use an object's RCT2 fallback images when RCT1 CSG data is unavailable; the appropriate game data must be configured in OpenRCT2.

Square 32x32 RGBA textures are written to `OUTPUT_DIR\path\<object-id>`. Ordinary paths export the 47 flat indices `01`–`16` and `21`–`51`; queues export 11 flat variants, excluding three- and four-way junction indices `08`, `12`, `14`, `15`, and `16`. The raw export still contains all source sprites. Original offsets align cropped sprites to the same tile footprint; preview and slope sprites are not converted. The conversion uses OpenRCT2's 1:2 projection, then aligns zero-based odd output columns one pixel downward, repeating the top sample and clipping the bottom pixel. Each object's textures are staged before replacement; previously exported excluded files are not automatically deleted. Errors are reported, other objects are still attempted, and any failure returns a nonzero exit code. Re-export to apply conversion changes to older outputs. Textures are not deployed to the viewer.

Copy the desired object directories to `RCT3DViewer\Assets\Textures\path`. The viewer selects the flat sprite index from the path's connections and corners, including on slopes, and loads only variants used by the park's visible path surfaces. Each base `NN.png` is RGBA albedo and opacity; optional 32x32 `NN_n.png` maps store normal X/Y in R/G and ambient occlusion in B, and `NN_s.png` maps store roughness, metalness and scalar subsurface scattering in R/G/B. Missing companion maps use solid defaults. Missing surface variants and unsupported queue junctions use `path\missing.png` and are logged. Surface opacity is cut out in the visible and shadow passes; platform slabs remain textured, while path supports use builder-supplied solid colors.

## Terrain surface textures

From the `AssetExtractor` directory, run:

```powershell
.\.venv\Scripts\python.exe main.py --export-terrain
```

Configure `GAME_PATH` for RCT2, `RCT1_PATH` for RCT1 Loopy Landscapes, and `OPENRCT2_BIN` for the installed OpenRCT2 executable in `configuration.py`. The command extracts only the required sprites from `GAME_PATH\Data\g1.dat`, RCT1's CSG files, and OpenRCT2's bundled terrain surface objects. It does not require `--extract-all` or pre-exported G1 PNGs. RCT1 requires `Data\CSG1I.DAT` and `Data\CSG1.DAT` (or `CSG1.1`), with the alternate index location `RCTdeluxe_install\Data\CSG1I.DAT` also supported. RCT1 surface objects and the official wildflowers object must be installed with OpenRCT2. Incompatible object layouts are reported rather than silently using fallback images.

Outputs are 32x32 PNGs in `OUTPUT_DIR\terrain`, including the existing RCT2 and grass textures and `roof_red`, `roof_grey`, `rust`, `wood`, `wildflowers`, `grid`, and `void`. Grid requires its installed RCT2 object definition and G1 sprites; void uses its official object's packed `images.dat`, without RCT1 CSG. Their grayscale exports replace indexed primary shades 243..254 with twelve evenly spaced brightness levels from 1/12 to white, retaining transparency and rejecting unexpected fixed coloured pixels. The viewer tints grid and void top surfaces with each tile's representative primary colour (native shade 6), multiplied in linear space using a packed vertex attribute. This intentionally approximates native palette ramps, including their black/light shades; designer grid remains unsupported. Ordinary terrain, sides, tunnels and paths retain a white tint. Terrain tint reflects the park-load snapshot; reload after editing terrain colours externally.

Exports are staged and replace only named outputs; independent assets are attempted after errors, and a partial failure returns a nonzero exit code. Paths follow `configuration.py` and resolve relative to the working directory when configured as relative paths. The command does not deploy outputs to the viewer; copy intended new textures into `RCT3DViewer\Assets\Textures\terrain` when updating packaged assets, matching the packaged array dimensions (currently 64x64). The bundled grid/void images are nearest-neighbour enlargements of the 32x32 exports.

## Terrain side textures

From the `AssetExtractor` directory, run:

```powershell
.\.venv\Scripts\python.exe main.py --export-terrain-sides
```

Configure `RCT1_PATH` in `AssetExtractor\configuration.py` to a RollerCoaster Tycoon 1 Loopy Landscapes installation and `OPENRCT2_BIN` to the installed OpenRCT2 executable. RCT1's `Data\CSG1I.DAT` and `Data\CSG1.DAT` (or `CSG1.1`), OpenRCT2's terrain edge objects under `data\object\rct1\terrain_edge`, and its `data\palettes.dat` are required for the additional sides. The command extracts only the needed RCT1 sprites into temporary files; it never substitutes RCT2 fallback sprites. The existing RCT2 sides still require previously extracted 32x31 sprites under `RAW_DIR\g1`: `sprite_1594.png` (rock), `sprite_1668.png` (wood_black), `sprite_1752.png` (wood_red), and `sprite_1836.png` (ice). Paths follow `configuration.py` and resolve relative to the working directory when configured as relative paths.

Each sprite is straightened into a 32x16 strip by moving the source window upward one pixel every two columns, then repeated vertically to produce a 32x32 RGBA texture without resampling. Outputs under `OUTPUT_DIR\terrain_side` are `rock.png`, `wood_black.png`, `wood_red.png`, `ice.png`, `brick.png`, `iron.png`, `grey.png`, `yellow.png`, `red.png`, `purple.png`, `green.png`, `stone_brown.png`, `stone_grey.png`, `skyscraper_a.png`, and `skyscraper_b.png`. `stone_grey.png` bakes OpenRCT2's default grey palette; it does not represent per-tile colour changes.

Reruns replace the named outputs; RCT1 outputs are staged before replacement. Missing/corrupt data, unsupported layouts, and output errors are reported and return a nonzero exit code; independent assets are still attempted. All RCT1 inputs are required for complete success. The command does not extract the existing RCT2 sprites or deploy textures into the viewer.

## Plain ride entrance and exit sprites

With `OPENRCT2_BIN` configured, run from the AssetExtractor directory:

```powershell
.\.venv\Scripts\python.exe main.py --export-station plain
```

This requires the installed OpenRCT2 `data\object\rct2\station\rct2.station.plain.parkobj` and an RCT2 installation configured in OpenRCT2 so it can resolve the object's `g1.dat` images. It exports eight PNGs to `OUTPUT_DIR\station\plain`: `entrance-0.png` through `entrance-3.png` and `exit-0.png` through `exit-3.png`. Each combines the front and back layers at their original drawing offsets. `sprite_offsets.json` records composite offsets and source indices and offsets. Colours are not remapped; scrolling ride-name text and supports are drawn separately by OpenRCT2. Reruns replace only the named outputs. Missing data, incompatible object metadata, or export failures return a nonzero exit code.

## Park UI sprites

The Park screen can use sprites extracted from your own RCT2 and OpenRCT2 installations. Install the AssetExtractor requirements, then run from the `AssetExtractor` directory (adjust the paths):

```powershell
.\.venv\Scripts\python.exe main.py --export-ui --ui-openrct2 "C:\Program Files\OpenRCT2\openrct2.exe" --ui-g1 "D:\Games\RollerCoaster Tycoon 2\Data\g1.dat" --ui-g2 "C:\Program Files\OpenRCT2\data\g2.dat" --ui-output "$env:LOCALAPPDATA\RCT3DViewer\ui-sprites"
```

Use OpenRCT2 data compatible with the repository's pinned OpenRCT2 version. On Linux, pass the installed OpenRCT2 executable and data paths and the .NET local application data path (normally `~/.local/share/RCT3DViewer/ui-sprites`) as `--ui-output`. The command produces `ui-sprites.png` and `ui-sprites.json`; restart the viewer after extraction. Re-run extraction after updates so the atlas includes the green-remapped g1 View toolbar sprite. The extracted assets stay in the per-user directory and are not part of release packages. Missing or invalid assets are reported on entering a park, with text-based controls and weather as a fallback. Pause and File use the RCT2 light-blue remap; View uses the matching dark-green remap.

## Controls

- Hold the right mouse button and move the mouse to look around.
- `W`, `A`, `S`, `D` to fly.
- `Space` to move up; `Left Ctrl` to move down.
- `F9` or the Park toolbar's Pause button toggles simulation pause; `F3` toggles the Debug Options panel.
- `P` toggles Peep Mode; `E` interacts with a ride entrance in Peep Mode.
- While riding, look is limited to 90° left or right and 89° up or down relative to the vehicle.
- Use the Park toolbar's **File** menu to load, return to Menu or exit; use **View** for Peep Mode, Graphics Options and Debug Options. The right-side Debug Options panel controls Debug View, the debug overlay, Wireframe, Debug track paths and Ride Viewpoints; closing the panel leaves those options as selected. Debug View applies immediately and starts at None each session. The View icon is separated from the blue Pause/File group and uses the RCT dark-green remap; its dropdown is anchored under the icon. There is no save command. Park controls are inactive in Menu and while typing in UI fields.
- **Ride Viewpoints** shows depth-tested 0.3-world-unit axes at each camera offset on visible cars: local X red, Y green, Z blue. They follow vehicle rotation, not camera look-ahead or player look. This option is off by default and lasts for the session.
- **Graphics Options** includes a Performance Overlay checkbox for FPS and frame time. It is off by default and previews immediately; Apply saves the setting, while Cancel or closing the window restores the previously applied setting.
- The bottom status panels show live park funds, guest count and trend, rating, date, and weather, including the next weather when the game would show it. Funds and guests are centered. The date uses the embedded OpenRCT2 configuration in `%LOCALAPPDATA%\\RCT3DViewer\\openrct2\\config.ini` (Linux: `~/.local/share/RCT3DViewer/openrct2/config.ini`) and OpenRCT2's localized date formatter. Edit that separate viewer config to change date order; the main game's config is not used. Temperature remains in Celsius and funds in pounds. Clicking the date/weather panel opens Sky settings. The default ImGui font has limited glyph coverage, so languages outside its supported glyph range may render date characters as missing glyphs.

## Current scope

The viewer is experimental. Release archives target Windows x64 and Ubuntu 24.04 x64; other platforms are outside the current release workflow.
