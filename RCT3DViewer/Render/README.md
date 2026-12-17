# RCT-3D renderer and park development

See [viewer development](../README.md) for builds, or the [quick start](../../README.md) for camera controls.

## Infrastructure ownership

`Program.cs` is the DI composition root. App-lifetime settings, UI, window, Vulkan resources, input, and frame coordination are constructor-injected singletons. Managed construction does not initialize Vulkan or input: the window load event initializes Vulkan/ImGui first, then input. Screens submit typed navigation commands that Renderer processes before image acquisition, so they never depend on Renderer itself.

The container owns shared-service disposal; Renderer owns only its event subscriptions and pending/active parks. `ParkScreenFactory` prepares native/CPU startup in the background and constructs the explicitly owned park graph on the render thread. Shutdown disposes parks before shared input, Vulkan/ImGui, and the window. Per-park objects are not registered as root-container transients or retained until application exit.

`CameraManager` owns the shared render pose and projection and routes input to orbital, free-fly, and Peep camera controllers. Peep camera orientation and vehicle attachment are separate from `PeepModeController`, which manages Peep simulation, navigation, and ride interactions.

## Performance profiling

In Park, open **View > Debug Options > Performance profiler** (F3 opens Debug Options). The profiler groups overview, CPU, draws, and visibility data, including per-cascade shadow detail. Closing it stops collection. The separate **Graphics Options > Performance Overlay** does not enable profiling.

**Export snapshot...** captures all tabs at button press: rolling timing averages, p95 and sample counts, latest submitted-work and visibility counters, and park, camera, rendering, and shadow settings. It contains the park filename, not the full path. CPU and delayed GPU measurements need not describe the same frame. **Restore view...** restores camera position and orientation, including orbital target and distance, for snapshots containing camera state. Peep views restore as detached free-fly views. Restore resets profiler samples and temporal history without changing the park, field of view, resolution, simulation, or render settings. Match those settings, pause the simulation, and warm up before comparing Release captures.

- **CPU active** excludes fence, image acquisition, and presentation waits, and does not include earlier scene updates. It is not GPU time. The FPS display uses frame interval. Simulation runs on a separate thread and is not counted in viewer-thread timings. A percentile appears after enough samples are collected.
- Delayed Vulkan timestamps approximate GPU execution, including presentation commands but not presentation/vsync wait time. Compare captures rather than relying on vsync-capped FPS. To isolate a bottleneck, compare a fixed dense view with a sparse view, vary shadows and render distances, and compare profiling enabled vs. disabled for overhead.
- Draws, instances, and triangles count submitted work, not rasterized geometry. They include the final presentation draw but exclude ImGui and compute dispatches. Logical draws and API command counts are distinct; shadow work is shown per cascade.
- Peep CPU timing includes render-thread instance preparation, upload, and main-geometry draw recording, not simulation snapshots, sprite preparation, or GPU work. Scenery timing is nested within main geometry and shadow cascades and includes profiling bookkeeping. Binding groups count pipeline and buffer binds and, for model groups, material pushes; distinct texture-heap slots are not necessarily distinct materials. Empty cascades skip scenery processing; disabled shadows have no timing samples.
- **Scenery breakdown** and JSON exports distinguish path accessories, vegetation, and boundary fences in the main pass, aggregate shadows, and individual cascades. Timings are rolling averages and p95s; counts refer to the latest submission. Type timings need not sum to the aggregate because traversal and shared buffer preparation are not always included. Shadow timings are summed per frame before computing statistics.

## Render paths and limits

- Terrain uses shared geometry and 8x8 visibility regions. Where supported, main and shadow passes issue CPU-built indexed multi-draw indirect commands into independent frame-slot and pass buffers; lists are split at the device draw limit. Unsupported devices use direct submission. The Draws tab and export distinguish indirect and direct mode.
- Path accessories and park-boundary fences group visible regions by model and use indexed multi-draw indirect with indirect first-instance support. Fallback vegetation uses a shared cross mesh and region-grouped instances on devices that also support non-uniform sampled-image indexing; other devices use per-model direct drawing. A null shared-vegetation command count means that path is inactive. Render distance and region visibility are unchanged by the submission path.
- The shared model texture heap has 4,096 sampled-image slots, four reserved for fallbacks and four per material, for up to 1,023 materials. Devices must support the corresponding descriptor and pipeline-layout limits. Usage is logged after park and additional vehicle-model uploads; exhaustion reports current usage.
- Guests and staff use camera-facing billboards with the nearest camera-quadrant sprite. Native animations and remap palettes are decoded in memory; the shader composites accessories and clothing and samples without mipmaps. Guests in ride vehicles are not drawn. Billboard shadows can change shape with camera angle. **Show Peeps** disables rendering, shadows, and rendering snapshots, not simulation or Peep Mode. The Peep render distance limits both billboards and shadows; zero is unlimited.
- TAA uses object motion for visible vehicle pixels. Opaque scenery and peeps use camera-only reprojection; animated peeps can ghost. Discarded alpha-cutout fragments leave the underlying motion attachment unchanged.
- XeGTAO affects opaque indirect diffuse lighting and cannot see hidden or off-screen geometry. It has no history of its own; the sample pattern changes with TAA and stays fixed without it. **Debug View > SSAO** uses the fixed pattern and shows filtered visibility, with white meaning unoccluded or SSAO disabled.
- Incomplete tracks still generate visuals where possible; missing or degenerate support centerlines skip only those supports. Diagnostic summaries include at most three examples per park load. Pieces whose available tiles are all invisible skip track, support, platform, and shop visuals but retain movement and occupancy. Mixed-visibility pieces are fully visible.
- Grid and void terrain tops use each tile's representative native palette shade 6 as a linear tint; designer grid is unsupported. Ordinary terrain, sides, tunnels, and paths are untinted. Reload after external terrain-colour edits.

## Debugging in Park

F3 toggles Debug Options. Closing the panel retains its selected options. Debug View starts at None each session. **Ride Viewpoints** displays depth-tested local XYZ axes (red, green, blue) at visible car camera offsets; axes follow car rotation, not player look. The axes are 0.3 world units long, and the option is off by default.

The optional UI sprite atlas lives under per-user `RCT3DViewer/ui-sprites` and is not shipped. Missing or invalid assets fall back to text controls and weather. Pause and File use the light-blue remap; View uses dark green. See the [sprite extractor](../../AssetExtractor/README.md#park-ui-sprites).
