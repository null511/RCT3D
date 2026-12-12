RCT3DViewer - External Native Dependencies & Setup
===============================================

Release archives include precompiled Slang shaders and the viewer-specific OpenRCT2 adapter (`libopenrct2.dll` on Windows x64, `libopenrct2.so` on Ubuntu 24.04 x64). Install the x64 .NET 10 Runtime separately; the archives do not include it, the OpenRCT2 application, or game data. Set the viewer's `OPENRCT2_DATA` to the data directory from a compatible full OpenRCT2 installation. RCT1/RCT2 paths are read from the user's normal OpenRCT2 configuration.

Runtime prerequisites
- Windows: install a Vulkan-capable GPU driver.
- Ubuntu 24.04: use a graphical session with a Vulkan-capable GPU driver and `libvulkan1`. The adapter uses the distribution's `libzip4t64`, `libpng16-16t64`, `zlib1g`, `libzstd1`, `libssl3t64`, `libcurl4t64`, `libicu74`, `libfreetype6` and `libfontconfig1`; use the corresponding Ubuntu runtime packages, not development packages. Desktop dependencies include `libgtk-3-0t64` for file dialogs and X11 (`libx11-6`, `libxrandr2`, `libxinerama1`, `libxcursor1`, `libxi6`) or Wayland (`libwayland-client0`, `libwayland-cursor0`, `libwayland-egl1`, `libxkbcommon0`) libraries. Linux runner validation checks linked dependencies; it does not exercise the desktop or GPU.

Runtime loader behavior
- The viewer loads the platform-specific adapter next to its executable. A stock OpenRCT2 library is not a substitute for the viewer adapter.
- The viewer loads the packaged OpenAL Soft native library for Windows x64 or Linux x64 and uses the default audio output device. Audio errors are reported without requiring the standalone OpenRCT2 audio configuration. Original audio comes from the user's configured installations and is not written to a disk cache.
- Optional RCT2/OpenRCT2 UI sprites are extracted by the user into the local application data `RCT3DViewer\\ui-sprites` directory, never bundled with a release. Re-run extraction after viewer updates to include new icons such as the g1 View toolbar sprite. See the README for extraction and fallback details.
- The adapter uses the user's normal OpenRCT2 configuration for game paths, localization, and other settings. Its config is shared with the user's OpenRCT2 installation and may be updated by OpenRCT2. The default ImGui font may not include every configured language's glyphs.
- Autosaves are disabled during viewer simulation ticks, regardless of the configured autosave frequency. This does not prevent other kinds of park-data writes, such as crash diagnostics.

Development notes
- Source builds require the .NET 10 SDK. On Linux, build only the pinned submodule's shared `libopenrct2` target with the options in `.github/workflows/release.yml`, then pass the resulting `.so` as `OpenRCT2AdapterDll` with `BuildNativeAdapter=false` when publishing `linux-x64`.
- The SimulationBridge exposes a FillSurfaceData(Span<T>) method so callers can reuse pinned buffers and avoid allocations during per-frame updates.
- Park audio source management, playback and stream servicing run on the audio thread; render frames publish the latest listener and source positions without waiting. The profiler reports render-thread audio handoff time inside before-render and separate asynchronous audio-worker cycle times.
- The ShaderCompiler project compiles Slang shaders at build time into SPIR-V blobs saved into the project's output Shaders/ folder. The generated `manifest.txt` lists those binaries for startup loading and must accompany them in deployments. The renderer creates supported graphics and compute pipelines at startup and shares them across parks and resizing; park-specific descriptors, textures, and geometry remain separate. Changes to any `.slang` file, including shared modules, trigger a viewer build in Visual Studio without rebuilding the solution.
- ShadowUniforms exports four per-cascade shadowViewProjection matrices and separate shadowProjection matrices (including Vulkan Y flip and texel snapping), followed by cascadeSplits. Keep the C# and Slang uniform layouts synchronized.
- PCSS blocker search uses mip-zero depth texel loads and the PCF receiver bias, averaging only actual blockers. World-space filter radii convert to UV space using half the absolute XY projection scale; no blockers produce a zero-radius comparison filter.
- The native adapter normalizes exported vehicle swing for `useWoodenWildMouseSwing` cars to lean outward. Slide-mode cars (including dinghies and bobsleighs) retain their existing sign; track banking is unchanged.
- Stalls/facilities and ride entrance/exit tiles reuse wooden path platforms and supports when at least one terrain corner is below the building's base height. The platform and support layout follows the building direction, without a path surface layer or railings. These structures use existing path structure/support region buffers and shadows, do not become navigation paths, and leave ride-station platforms unchanged.
