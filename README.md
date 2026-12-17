# RCT3DViewer

RCT3DViewer is an experimental real-time 3D viewer for RollerCoaster Tycoon 1/2 park terrain. It uses OpenRCT2 to load park files and extract map surface data, then renders the terrain with Vulkan.

[RCT3D Discord](https://discord.gg/NSc9axJVY7) | [OpenRCT2](https://openrct2.org/)

## Repository layout

- `RCT3DViewer/` — .NET 10 application, Vulkan renderer, camera, terrain materials, shaders, and managed OpenRCT2 adapter bindings.
- `ShaderCompiler/` — build-time Slang shader compiler utility.
- `OpenRCT2/` — OpenRCT2 Git submodule, including the RCT3DViewer native adapter sources and the adapter binary expected by the application.

## Requirements

- For source builds: .NET 10 SDK and Git with submodule support.
- Vulkan-capable graphics hardware and a Vulkan runtime/driver.
- Valid OpenRCT2, RollerCoaster Tycoon 1, and RollerCoaster Tycoon 2 data directories, plus a park file supported by OpenRCT2, to enter the Park screen. Menu does not require game data or native initialization.

The renderer uses Silk.NET Vulkan and Slang shaders. The build compiles `.slang` sources to SPIR-V and includes the viewer assets and native adapter. OpenRCT2 and RCT1/RCT2 data are not bundled.

Staff and guests are rendered as upright, camera-facing billboards using their current OpenRCT2 animation and the nearest camera-quadrant sprite. The embedded simulation remains headless but loads graphics data. Sprites and native colour-remap palettes are decoded in memory and batched as instances; guest clothing and accessories are composited in the shader without writing sprite files. Sampling is nearest-neighbour without mipmaps. Guests inside ride vehicles are not rendered. With shadow mapping enabled, the camera-facing billboard silhouette, including accessories, casts shadows; its shape can therefore change with the camera angle.

**View > Show Peeps** toggles**View > Show Peeps** toggles guest and staff rendering, shadows and rendering snapshots; it does not stop the park simulation or Peep Mode. **Graphics Options > Render Distance > Peeps** limits billboards and their shadows by world-space camera distance; zero is unlimited (the default). Changes preview immediately, Apply saves them, and Cancel restores the saved value.

TAA uses object motion only for visible vehicle pixels. Static opaque scenery and peeps use camera-only reprojection; moving or animated peeps may therefore show temporal ghosting. Discarded alpha-cutout fragments do not overwrite the motion attachment, preserving vehicle motion through visible gaps.

## Audio

Ride music and looping vehicle friction and lift effects use the configured game and OpenRCT2 installations. Playback is spatialized relative to the active camera; stereo music is downmixed for 3D positioning. The viewer selects and advances music tracks independently, so timing does not match the original game exactly. Crowd, rider screams, weather and one-shot ride effects are not included. Missing or unsupported sound assets are reported in the viewer and log. Unavailable music tracks (including placeholder files) are skipped and remembered for the current ride playlist. If every track fails, that playlist stops trying rather than repeatedly loading failed assets; reloading the park or changing its music selection allows another attempt.

Audio Options in the menu or park View menu provides mute and separate vehicle-effects and ride-music volumes. Changes preview immediately; Apply saves them to `audio-options.json` in the viewer's per-user application data directory, while Cancel restores the saved settings. Original audio is read on demand and is neither bundled nor cached on disk. The current decoder supports CSS PCM effects and WAV or Ogg Vorbis assets; FLAC and other formats are reported as unsupported. Individual encoded assets are limited to 128 MiB.

## Run a release

- **Windows x64:** Extract `RCT3DViewer-<version>-windows-x64.zip` and run `RCT3D-Viewer.exe` from the extracted folder.
- **Ubuntu 24.04 x64:** Extract `RCT3DViewer-<version>-linux-x64.tar.gz` with `tar -xzf`, then run `./RCT3D-Viewer` from the extracted folder. See the [native prerequisites](docs/README-integration.md) for Ubuntu packages.

Install the [x64 .NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for your operating system before launching. The SDK is not required. Keep the extracted files together: both archives include the viewer's native adapter, but not the .NET runtime, an installer, GPU drivers, or game data. Configure `OPENRCT2_DATA` to point to the data directory from a compatible full OpenRCT2 installation; configure RCT1/RCT2 locations in your normal OpenRCT2 configuration. The data directory contains the `object` subdirectory; do not point at the OpenRCT2 executable or substitute its shared library.

## Get the source

Clone the repository and initialize its submodules:

```powershell
git clone --recurse-submodules https://github.com/null511/RCT3D.git
cd RCT3D
git submodule update --init --recursive
```

If the repository is already cloned, run `git submodule update --init --recursive` from its root.

## Configure data paths

The application starts in **Menu**, with Load Park, Graphics Options, Configuration, and Exit. Configuration has an editable `OPENRCT2_DATA` field with a folder picker. Apply saves this path for the next park load; Cancel or closing the window discards edits. RCT1/RCT2 paths are read from the user's normal OpenRCT2 configuration; previously saved viewer-specific RCT1/RCT2 values are no longer used. Errors are displayed without closing Menu.

The OpenRCT2 data path is saved per user in `%LOCALAPPDATA%\RCT3DViewer\game-paths.json` (the platform's local application data directory). Relative data paths resolve from the application output directory. The adapter uses the user's normal OpenRCT2 configuration and does not create an isolated viewer config.

The entry point accepts these environment variables:

| Variable | Purpose |
| --- | --- |
| `RCT3D_PARK` | Park/save file to load automatically after the initial Menu frame. |

For example, set a startup park in PowerShell before launching:

```powershell
$env:RCT3D_PARK = 'D:\Parks\MyPark.park'
```

Startup reads `RCT3D_` environment variables for viewer settings. The adapter reads RCT1/RCT2 paths from the user's normal OpenRCT2 `config.ini`; those settings are not duplicated by the viewer. Graphics Options are shared between Menu and Park and remain persisted separately in `graphics-options.json`.

Park loading displays a weighted overall progress bar and a current-task bar in Menu, and switches to **Park** only after successful scene upload and activation. Percentages describe completed work, not estimated time remaining. Tasks with measurable region or batch counts show a percentage; opaque operations such as native park-file loading show an animated bar without a percentage. GPU initialization and uploads yield between work units so the loading window can repaint; an individual native or graphics-driver call can still pause the display. The Park toolbar's **File > Return to Menu** fully unloads simulation and park GPU resources while keeping the window and device alive. A configured startup park is loaded only once, not every time you return to Menu. Loading another park serializes teardown and initialization; failures return to Menu for configuration or retry. Exit during loading waits for owned work to finish safely.

Incomplete track pieces, including isolated sequence tiles used as decorations in cheat-built parks, are still passed to track generation. Missing or degenerate support centerlines skip only the affected supports, not the track. Incomplete-piece and unresolved-support diagnostics are combined into one summary per park load with at most three example pieces, rather than logging each occurrence. Fatal load errors and invalid configuration remain explicit errors.

Track pieces whose available tiles are all marked invisible do not generate track visuals, supports, or associated platforms and shop models. Mixed-visibility pieces remain fully visible; partial piece rendering is not supported. Invisible tracks remain available for vehicle movement and occupancy.

## Performance profiling

Main-pass and shadow-cascade terrain use CPU-built indexed multi-draw indirect submission on supported devices, retaining the existing 8x8-region visibility and shared geometry. Each frame slot has independent main and cascade command buffers. Command lists are split at the device draw-count limit; devices without multi-draw indirect support retain direct submission. Profiler draw counts remain logical draws; the Draws tab and JSON export separately report terrain API commands and indirect/direct mode for the main pass and each shadow cascade. Compare Release captures from the same view to measure command-recording improvements rather than relying on vsync-capped FPS.

In Park, enable **View > Debug Options > Performance profiler** (or open Debug Options with F3) to collect profiling data. The separate profiler window groups overview, CPU, draws, and visibility information into tabs, with expandable shadow-cascade details. Closing it disables collection. The existing **Graphics Options > Performance Overlay** remains a compact FPS and CPU-active display and does not enable profiling.

Use **Export snapshot...** in the profiler to save a JSON snapshot for later review. It captures all tabs at button press, before the save dialog opens: rolling timing averages, p95 and sample counts, the latest submitted-work and visibility counters, and relevant park, camera, rendering, and shadow settings. It includes the park filename but not its full path. The file is written only when a destination is chosen; cancellation writes nothing. GPU timings are delayed and workload counts are from a single completed submission, so they do not necessarily describe the same frame.

Use **Restore view...** to select a snapshot and restore its camera position and orientation, including orbital target and distance. Snapshots exported before restorable camera state was added cannot restore a view; export a new snapshot first. Peep views restore as detached free-fly views and exit Peep Mode. Restore resets profiler samples and temporal history, but does not change parks, field of view, resolution, simulation, lighting or render settings. The profiler warns if the park name, field of view or resolution differs; match these and pause the simulation for more reproducible comparisons, then allow the scene and profiler to warm up.

The profiler reports frame interval, viewer-thread CPU timings and separate fence, acquisition and presentation waits. `CPU active` is the existing coordinator measurement excluding those waits; it is not GPU time and does not include earlier scene updates. The FPS display is based on frame interval. Averages and 95th percentiles use a bounded rolling window; a percentile is shown after enough samples are available.

Peep timings cover render-thread instance preparation and upload, plus draw command recording nested in main geometry; they do not include simulation-thread snapshot or sprite-asset preparation or GPU time. The Draws tab and export show peep draw, instance and triangle counts separately.

Scenery CPU timings are nested within main geometry and shadow cascades; the shadow scenery total is summed per frame. They include profiling bookkeeping. The Draws tab and export also report scenery binding groups and distinct bound resources and texture-heap material slots for the latest submission. Groups issue pipeline, vertex-buffer and index-buffer binds; model groups also push a material, while shared vegetation uses per-instance materials. Direct shadow model groups may bind without visible draws. Empty cascades skip scenery processing and report zero scenery time and bindings. Material slots identify heap entries, not necessarily unique material contents.

Path accessories and boundary fences group visible regions by model and use indexed multi-draw indirect in the main pass and shadow cascades when multi-draw indirect and indirect first-instance are supported. Other devices retain direct region draws. The main-pass model grouping changes draw order, but retains region visibility and scenery distance. Separate frame-slot and pass buffers are reserved before issuing draws, and commands are split at the device draw-count limit.

The CPU tab's expandable **Scenery breakdown** and JSON export separate path accessories, vegetation and boundary fences for the main pass, all shadows, and individual cascades. Vegetation combines the shared indirect path and direct fallback trees. Timings are rolling averages and p95s; draw, instance, triangle and binding counts describe the latest submission. Accessory and fence API command counts and indirect/direct mode are reported separately from logical draws. Type timings include instrumentation overhead and exclude some surrounding traversal and shared command-buffer preparation, so they need not sum to aggregate scenery time. Shadow totals are summed per frame before computing statistics; disabled shadows have no timing samples.

Fallback vegetation shares a cross mesh and region-grouped instance buffer and uses indexed multi-draw indirect for the main pass and each shadow cascade when multi-draw indirect, indirect first-instance, and non-uniform sampled-image indexing are supported. Other devices use the existing per-model direct path. Indirect API command counts are shown in the Draws tab and snapshot; a null snapshot count means the shared path is not active. Region culling and scenery distance remain unchanged.

GPU frame time uses delayed Vulkan timestamps and can be measured even when vsync caps FPS. It approximates the GPU interval for the submitted frame, including presentation commands, rather than presentation/vsync wait time. Unsupported or unavailable timestamps are identified in the overlay. CPU phase breakdowns are nested within their parent timings; waits alone cannot distinguish GPU load from presentation pacing. Simulation work on the separate OpenRCT2 thread is not included in viewer-thread timings.

Draws, instances, and triangles are submitted renderer-work counts, not counts of actually visible or rasterized geometry. They include the final presentation draw but exclude ImGui draws and compute dispatches. Shadow work is shown separately by cascade. To investigate a slow park, warm up the scene, compare a fixed dense view with an empty view, and vary shadows and individual render distances. Compare profiling enabled and disabled to assess measurement overhead.

## Camera controls

Each park opens in **Orbital Camera** mode. Hold the right mouse button and drag to pan along the ground, hold the middle mouse button and drag to rotate around the target, and use the mouse wheel to zoom. Dragging upward tilts the camera more steeply downward. Tilt starts at 26.57 degrees and ranges from 1 to 89 degrees downward; panning does not follow terrain height. The camera uses perspective projection and the Graphics Options field of view.

Choose **Free Fly Camera** in the View menu to use the first-person camera: hold right mouse to look, use W/A/S/D to move, Space and left Ctrl to move vertically, left Shift to move faster, and the wheel to adjust speed. Switching between Orbital and Free Fly converts the current view; on entering Orbital, the current tilt is clamped to its downward range. Camera selection is not saved across park sessions.

Toggle **Peep Mode** in the View menu or press P to enter or leave the first-person walking and ride view. Peep entry selects the path closest to the camera in three dimensions, regardless of distance; the park must contain a path. Right-drag looks around, W/A/S/D walks, left Shift runs, and E interacts with a nearby ride entrance. Exiting returns to the previous camera mode; selecting a camera in View also exits Peep Mode.

## Infrastructure ownership

`Program.cs` is the DI composition root. App-lifetime settings, UI, window, Vulkan resources, input, and frame coordination are constructor-injected singletons. Managed construction does not initialize Vulkan or input: the window load event initializes Vulkan/ImGui first, then input. Screens submit typed navigation commands that Renderer processes before image acquisition, so they never depend on Renderer itself.

The container owns shared-service disposal; Renderer owns only its event subscriptions and pending/active parks. `ParkScreenFactory` prepares native/CPU startup on background work and constructs the explicitly owned park graph on the render thread. Shutdown disposes parks before shared input, Vulkan/ImGui, and the window. Per-park objects are not registered as root-container transients or retained until application exit.

The park's `CameraManager` owns the shared render pose and projection and routes input to orbital, free-fly, and Peep camera controllers. Peep camera orientation and vehicle attachment are separate from `PeepModeController`, which manages Peep simulation, navigation, and ride interactions.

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

Both release jobs use `packaging/archive-release.py` to validate the published files, including vehicle definitions under `Assets/vehicle/<vehicle>/data.json`, collect license notices, and build the platform archive without modifying the publish directory. The script uses Python's standard library and runs on the target operating system.

The Ubuntu job installs `nlohmann-json3-dev` for the `libopenrct2` build. It supplies headers only and is not required to run the extracted viewer. The OpenRCT2 fork's `libopenrct2` target also needs `OpenRCT2/src` on its private include path: the viewer adapter uses UI string IDs without building the GUI. If you change that target in the fork, publish the fork commit and update the submodule pin before running the release workflow.

In GitHub Actions, manually run **Package release** against the desired ref with a numeric version such as `0.1.0`. The run appears as **Package release v0.1.0** in the Actions run list. Leave `build_only` enabled (the default) to download and inspect the `release-assets` artifact without creating a tag or draft. After validating both binary archives, run with `build_only` disabled and a version whose tag (`v0.1.0`, for example) and release do not already exist. The repository must allow the release job's `GITHUB_TOKEN` to create the tag and draft.

The draft has three uploaded assets: the two binary archives and `RCT3DViewer-<version>-source.tar.gz`. The source archive includes the viewer and its build and packaging scripts, with the pinned native fork already in `OpenRCT2/`. Use this archive rather than GitHub's automatic source downloads, which omit the submodule contents. `SHA256SUMS` stays in the Actions artifact and is checked by CI before creating the draft; it is not attached to the release.

Before publishing the draft, launch and load a park from both extracted binary archives, and record the OpenRCT2 data version used. Review applicable licenses, redistribution rights, and corresponding-source obligations. Nothing publishes automatically. If drafting fails after the tag or draft was created, inspect the partial state; remove only that draft and tag before retrying the same version, or use a new version. The workflow never overwrites existing releases or tags.

## Ride vehicle models

Place each vehicle definition in a folder under `RCT3DViewer\Assets\vehicle`. A `data.json` can list the modern ride object IDs it matches. For example:

```json
{
  "matches": ["rct1.ride.wooden_rc_trains", "rct2.ride.ptct1"],
  "cars": [
	{
	  "model": "car.glb",
	  "rotation": [0, 180, 0],
	  "seats": [
		{ "position": [-0.38, 1.1, 0.2], "rotation": [0, 0, 0] }
	  ]
	}
  ]
}
```

If `matches` is omitted, the folder must use the shorthand `<edition>.<object-name>`: for example, `rct1.wooden_rc_trains` maps to `rct1.ride.wooden_rc_trains`. Full object IDs are not valid folder names for this fallback. When `matches` is present, only its listed IDs are used; an empty or malformed array is an error.

Vehicle definitions are indexed at application startup. If IDs are duplicated or their 32-bit hashes collide, a warning names both assets and the first folder in ordinal path order wins. Legacy-only object descriptors use the default cube. Model paths resolve relative to the vehicle's own asset folder; absolute paths and paths outside that folder are rejected. Models load on demand for the current park.

`modelScale` defaults to `1.0`, must be finite and positive, and is baked into mesh vertices and bounds once at load time. Models retain their authored origin and axes (Y up, X width, Z length), without automatic centering or height fitting. The optional car-level `rotation` is `[X, Y, Z]` in degrees (pitch, yaw, roll), defaults to `[0, 0, 0]`, and must contain three finite numbers. It rotates the model or fallback cube around its authored origin using `CreateFromYawPitchRoll`, before the vehicle pose; it does not rotate seats or offsets. `localOffset` and `worldOffset` position the whole car. An omitted `localOffset` defaults to zero for a defined car; an unmatched object ID or car type uses the fallback offset of 0.37.

Each seat's `position` is vehicle-local XYZ, and `rotation` is vehicle-local yaw, pitch and roll in degrees, composed using `CreateFromYawPitchRoll` before the vehicle rotation. Both default to zero. A missing `seats` property provides one default seat; an empty array provides none. Former scalar `cameraOffset` values were converted to seat Y positions and now affect the camera. Cars marked reversed by OpenRCT2 are rotated 180 degrees around their local Y axis before their movement and body rotations; their track movement is unchanged.

Missing or null `model` uses the existing cube. A configured model that cannot load logs an error once per type per park and also uses the cube. `size` controls only that cube and is baked into its shared geometry; it does not resize imported models. Geometry/materials are shared by differently colored vehicles of the same type, and park-specific resources are released on unload/replacement.

Vehicle models use one texture set for all their meshes. In the vehicle asset folder, `<model>_color.png` selects the model-prefixed set (for example, `center_color.png` for `center.glb`); otherwise `color.png` selects the folder's shared set. The model name is its filename without the extension, even for models in a subfolder. If neither color file exists, the model's imported materials are used unchanged. Other channel files alone do not select a set, and channels are never combined between sets.

The selected set can contain `color`, `mask`, `normal`, `occlusion`, `height`, `roughness`, `metalness`, `sss`, and `emission` PNGs, all with the same prefix (if any) and dimensions. Color is RGBA albedo/opacity; the mask's RGB channels select body, trim, and tertiary vehicle colours. Use `<model>_mask.png` or `mask.png`, not `<model>_color_mask.png`. Missing mask and PBR maps use the same black mask and neutral defaults as other unpacked model textures. Invalid or mismatched maps cause the model to fail with a logged error rather than falling back to another texture set. Embedded-only models retain the existing vehicle shader behavior.

## Model texture heap

Models share a fixed heap of 4,096 sampled-image slots. Four slots are reserved for fallback textures and each material uses four slots, so the heap accommodates up to 1,023 materials across vegetation, vehicles, scenery and other models. The viewer logs slot and material usage after park uploads and additional vehicle-model uploads; exhaustion reports the current usage. Devices must support dynamically indexed sampled-image arrays of at least 4,096 descriptors and the associated Vulkan pipeline-layout limits. Increasing this limit reduces compatibility with devices that expose lower limits.

## Path accessory models

Place each bin, lamp or bench model in `RCT3DViewer\Assets\footpath_item\<edition>.<name>\mesh.glb`, with its unpacked material textures in the same directory. For example, `footpath_item\rct2.litter1\mesh.glb` corresponds to the OpenRCT2 object ID `rct2.footpath_item.litter1`. Supported optional maps are `color.png`, `mask.png`, `normal.png`, `occlusion.png`, `height.png`, `roughness.png`, `metalness.png`, `sss.png`, and `emission.png`; all present maps must have matching dimensions. Color is RGBA albedo/opacity, and the mask's RGB channels select primary, secondary, and tertiary palette colors. Normal is tangent-space XYZ in RGB; scalar PBR maps use red. Missing color and mask maps default to white and black (no recoloring), and other missing maps use neutral defaults, following the shared unpacked PBR convention above.

The viewer indexes immediate child directories at startup but decodes a matching `mesh.glb` and its local maps only when a park uses that accessory. Only directory-based assets are supported; root-level `<edition>.<name>.glb` files are ignored. Models retain their authored scale and origin; Y is up, and the unrotated model is placed at the northwest path edge before rotating for other edges. One world unit is one third of a path tile.

Only matching models are rendered; unmatched accessories are skipped. Asset warnings report the loaded object ID and hash where available; legacy-only objects report their descriptor and hash, and ambiguous or unavailable identities are identified explicitly. Raw legacy DAT objects can have no modern identifier, so they cannot necessarily match these directories. The old lamp and bench manifests and default models are not used as fallbacks. Unsupported path additions such as fountains are not rendered by this catalog. Invalid model directories or models/textures that fail to load report an error.

## Wall scenery and park-boundary models

Wall scenery models are discovered once at application startup under `RCT3DViewer\Assets\scenery_wall\<edition>.<object-name>`. For example, `scenery_wall\rct2.wfw1` maps to the OpenRCT2 object ID `rct2.scenery_wall.wfw1`. Each supported directory can contain `flat.glb`, `diagonal.glb`, or both; available variants share external textures rather than using textures from the GLBs. The optional `color.png` supplies albedo and opacity, and `mask.png` uses red, green, and blue for the primary, secondary, and tertiary OpenRCT2 palette colors. Missing color maps use white, and missing masks use black (no recolouring).

The optional `scenery_wall\redirect.json` remaps wall object IDs to directly loaded wall assets without duplicating models or textures. For example:

```json
{
  "rct1.roman_column_wall": "rct2.wc3"
}
```

This makes `rct1.scenery_wall.roman_column_wall` reuse `rct2.scenery_wall.wc3`. Keys and values accept either `<edition>.<name>` or `<edition>.scenery_wall.<name>`, with case-sensitive identifiers. A valid redirect overrides the source's own asset directory. Redirects do not chain: targets always refer to directly loaded assets, independently of mapping order. An unavailable target logs a warning and leaves the original source lookup unchanged. Invalid JSON, invalid identifiers, non-string targets, duplicate normalized sources, and hash collisions report errors. Park-boundary assets cannot be targeted. Restart the application after editing redirects. Redirected walls retain their native placement and recolouring and use the target's available variants; missing variants are not substituted. The supplied `rct2.wc3` asset currently provides only `flat.glb`, so sloped Roman-column walls remain unsupported.

Optional unpacked PBR textures are `normal.png`, `occlusion.png`, `height.png`, `roughness.png`, `metalness.png`, `sss.png`, and `emission.png`. All present wall textures must have matching dimensions. Normal is tangent-space XYZ in RGB; the scalar maps use their red channel. They are packed into the same renderer maps used by pre-packed materials: normal X/Y, occlusion and height in normal RGBA, and roughness, metalness, SSS and emission in specular RGBA. Missing maps default to neutral normal XY (128, 128), occlusion 255, height 0, roughness 255, metalness 0, SSS 0, and emission 0. Emission is capped at 254 to match the renderer's encoding. Height is loaded but currently has no visual effect. Wall directories use these separate maps, not `_n` or `_s` companions.

Models retain their authored scale and centered edge origin: Y is up, X spans one three-unit tile edge, and Z is thickness. The diagonal variant must rise along local +X; it is rotated 180 degrees around Y when needed to reverse its rise. Walls are placed inside their owning tile with a shared 0.0625-world-unit inset from the tile edge. Missing models are skipped and logged when requested by a park, once per asset and variant; a different variant is not substituted. Invalid models or textures report an asset-loading error.

Automatic park boundaries use the same asset format in `RCT3DViewer\Assets\scenery_wall\park_boundary`, with optional flat/diagonal variants and shared external textures. The directory itself is optional. Missing requested boundary variants are skipped and logged once per variant per park. Boundary placement follows OpenRCT2's surface-tile boundary mask, including park-entrance gaps, rather than ordinary scenery elements. Each fence belongs to the unowned tile and uses the same edge inset. Boundary height follows the unowned tile's edge endpoints without pitching posts.

Walls and boundaries use scenery render distance, region culling, wireframe, and shadows. Boundaries reflect the park-load snapshot; reload after changing land ownership externally.

## Stall models

Place each shop or facility model at `RCT3DViewer\Assets\ride\<edition>.<name>.glb`. For example, `rct1.toilets.glb` corresponds to the OpenRCT2 object ID `rct1.ride.toilets`. Different objects in the same ride category need their own filenames. Models keep their authored scale and origin: Y is up, the origin is at the center of the tile at base height, and the front faces +Z. One tile is three world units wide. The viewer rotates the model with the stall direction.

Single-tile objects without matching models retain their blue placeholders and log their object ID hashes. Multi-tile shops also retain placeholders. Matched models that cannot load report an error. Modern object identifiers are used as loaded; a raw legacy DAT with no modern identifier uses its legacy descriptor instead, which may not match the modern filename. No automatic aliasing is assumed.

## Path surface textures

The viewer loads path-surface directories from `RCT3DViewer\Assets\footpath_surface` using the `<edition>.<name>` convention; for example, `rct1.dirt` corresponds to `rct1.footpath_surface.dirt`. It selects the flat sprite index from the path's connections and corners, including on slopes, and loads only variants used by the park's visible path surfaces. Each base `NN.png` is RGBA albedo and opacity; optional 32x32 `NN_n.png` maps store normal X/Y in R/G and ambient occlusion in B, and `NN_s.png` maps store roughness, metalness and scalar subsurface scattering in R/G/B. Missing companion maps use solid defaults. Missing surface variants and unsupported queue junctions use `Assets\footpath_surface\missing.png` and are logged. Surface opacity is cut out in the visible and shadow passes.

Invisible normal and queue surface objects produce no surface mesh or missing-texture warning; their railings, platforms, supports, and accessories remain independent. Path tile elements marked invisible produce no path visuals, but remain available for navigation and occupancy.

## Path structure textures

Structure textures can be placed in `RCT3DViewer\Assets\footpath_railings` as `<edition>.<name>.png`, with optional `_n` and `_s` companion maps. For example, `rct2.wood.png` maps to `rct2.footpath_railings.wood`. Atlases are 64x128; using one-based pixel coordinates, the platform top and bottom occupy (1,1)-(64,64), north/south sides (1,67)-(64,70), and east/west sides (1,75)-(64,78). The railing region is (1,81)-(64,96) and the support region is (1,97)-(64,128); the default geometry samples the upper-left pixel of each region. Structure opacity is cut out in visible and shadow passes. Queue railings now use their railing atlas rather than a separate vertex color. The canonical bamboo IDs fall back to solid colors when their textures are missing.

The optional `footpath_railings\config.json` maps `<edition>.<name>` railing IDs to another railing ID, for example `"rct1ll.bamboo": "rct2.bamboo_brown"`. Overrides also select the target's railing and support geometry. Full object IDs can be used for legacy IDs, such as `"rct2.railings.wood": "rct2.wood"`. The special `_fallback` entry selects a material for missing textures without changing geometry; it must name a loaded texture or a built-in bamboo material. If omitted, missing materials use `Assets\terrain_surface\missing.png`. An override whose target texture is missing uses the fallback and logs a warning. Mappings do not chain, and invalid or duplicate entries are reported. Invisible railing IDs remain invisible and cannot be remapped.

## Small scenery models

Small-scenery model directories are indexed at application startup from the immediate children of `RCT3DViewer\Assets\scenery_small`. Name each directory `<edition>.<object-name>` to map it to `<edition>.scenery_small.<object-name>`; for example, `scenery_small\rct2.brbase\mesh.glb` maps to `rct2.scenery_small.brbase`. Directories without `mesh.glb` are ignored. Startup indexes file paths only; GLB geometry and external textures are loaded during park loading only for small-scenery objects actually present in that park. Missing models are skipped with a warning when the corresponding scenery object is encountered.

Models retain their authored scale and origin. Full-, half-, and three-quarter-tile objects place the origin at the tile center; quarter-tile objects use the selected quadrant center. Each placement rotates around that origin by its native direction and uses its native base height. Any additional shape-specific offset must be built into the model; the viewer does not apply sprite-painting offsets. External `color.png` and `mask.png` use the same material contract as wall models: color is RGBA albedo/opacity and the RGB mask selects primary, secondary, and tertiary OpenRCT2 palette colors. Optional `normal.png`, `occlusion.png`, `height.png`, `roughness.png`, `metalness.png`, `sss.png`, and `emission.png` are packed using the existing unpacked PBR texture handling described above; missing maps use neutral defaults. All supplied maps must have matching dimensions. Large-scenery model placement is not yet implemented.

## Vegetation textures

Vegetation atlases are loaded from `RCT3DViewer\Assets\vegetation` using the full OpenRCT2 object ID as the filename, for example `vegetation\rct2.scenery_small.tac.png` for `rct2.scenery_small.tac`. The matching JSON sidecar records `objectId`, `panelWidth`, `panelHeight`, and `groundAnchorY`; the full ID remains native identity, not a new scenery category. Each atlas contains north and west faces used together for the vegetation model; optional `_n` and `_s` companion maps follow the atlas naming convention. The ground anchor is measured from the top of each panel. Panels use a uniform pixel-to-world scale where 64 pixels span the diagonal of a 3-unit tile. New vegetation exports from AssetExtractor go into the custom vegetation group. `scenery_small` and `scenery_large` are native-type scenery folders; only matching `scenery_small` models with `mesh.glb` are currently loaded by the small-scenery renderer.

## Terrain surface rendering

The viewer tints grid and void top surfaces with each tile's representative primary colour (native shade 6), multiplied in linear space using a packed vertex attribute. This intentionally approximates native palette ramps, including their black/light shades; designer grid remains unsupported. Ordinary terrain, sides, tunnels and paths retain a white tint. Terrain tint reflects the park-load snapshot; reload after editing terrain colours externally.

## Park UI sprites

The Park screen can use a UI sprite atlas in the per-user `RCT3DViewer\ui-sprites` directory. The extracted assets are not part of release packages. Missing or invalid assets are reported on entering a park, with text-based controls and weather as a fallback. Pause and File use the RCT2 light-blue remap; View uses the matching dark-green remap.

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
- **Graphics Options > SSAO** enables XeGTAO on supported GPUs. The checkbox previews immediately, Apply saves it, and Cancel or closing the window restores the applied setting. SSAO uses no history of its own. Its sample pattern changes each frame when TAA is on and stays fixed when TAA is off. **View > Debug Options > Debug View > SSAO** always uses the fixed pattern and shows the filtered opaque visibility buffer: white is unoccluded (or SSAO is off), and darker values indicate stronger occlusion. SSAO affects indirect diffuse lighting and cannot account for hidden or off-screen geometry.
- **Bloom** is enabled by default at 2% strength. Its toggle and 0–8% strength slider preview immediately; Apply saves them, while Cancel or closing restores the applied values.
- The bottom status panels show live park funds, guest count and trend, rating, date, and weather, including the next weather when the game would show it. Funds and guests are centered. Date, temperature and funds use the user's normal OpenRCT2 configuration and formatting, including custom currencies. Clicking the date/weather panel opens Sky settings. The default ImGui font has limited glyph coverage, so some localized characters and currency symbols may appear as missing glyphs.

## Current scope

The viewer is experimental. Release archives target Windows x64 and Ubuntu 24.04 x64; other platforms are outside the current release workflow.
