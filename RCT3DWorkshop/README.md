# RCT3D Workshop

Development-only, cross-platform .NET 10 application using the viewer's Silk.NET Vulkan window, swapchain, frame coordination, input bridge, ImGui renderer, mesh buffers and production track builders. No WPF or park loading is involved. It is not part of the viewer's published application.

## Run

Set **RCT3D-Workshop** as the startup project in Visual Studio, or from the repository root:

```sh
dotnet run --project RCT3DWorkshop -c Release
```

The viewer project reference uses its existing shader and native-adapter build requirements. On Windows, native building remains limited to the base `openrct2` library target. On Linux, supply an existing ABI-compatible adapter as described in the [viewer development guide](../RCT3DViewer/README.md). Workshop itself does not initialize OpenRCT2 or require a park.

## Editors

- **Ride Editor**: rail profile editing for the Corkscrew coaster; braces and stations are not editable yet.
- **Track Editor**: loop and corkscrew handle editing with live preview.
- **Vehicle Editor**: placeholder for vehicle seats and lights.

## Ride Editor

Edits the Corkscrew coaster's rail cross-section, stored in `RCT3DViewer/Content/Rides/corkscrew-roller-coaster.json`. Each of the three LODs has its own shape list; **Copy from LOD 0** replaces the current one.

- **Shapes** are circles (center, radius, segments) or boxes (center, width, height), swept along the track.
- Each shape has a color slot or fixed color, roughness, metalness, **Mirror** (adds a copy reflected across X = 0) and **Chain lift only**.
- **Canvas**: drag a shape to move it, drag the yellow square to resize, right-drag to pan and scroll to zoom. **Snap** applies to dragging. +X is to the right when looking along the track, matching the preview's **Along track** view.
- **Preview**: a flat piece or any Track Editor piece, at the edited LOD, optionally with a chain lift. A 3×3 grid marks one world tile at the model origin. Ride centerline height offsets are not applied in the preview.


Braces stay in C# (`ArrowTubularTrack`) and do not follow rails which you move. Other rides, including the Hypercoaster which shares that C# file, are unaffected. Saving, reloading and runtime copies work as described under [Source content and saving](#source-content-and-saving).

## Track Editor

Select a **Part**, a **Variant** and a **Ride**. The preview uses the selected ride's rail/brace profile and offsets, the production track builder and LOD 0. All swept-track rides are listed, including rides which cannot build the piece in-game. Preview placement data follows the native `TED.Loop.h`, `TED.Corkscrew.h` and `TrackData.cpp` sequence clearances and adapter coordinate conversions; it is not editable geometry data.

| Part | Source file | Variants |
| --- | --- | --- |
| Vertical loop | `vertical-loop.json` | left, right |
| Small half-loop | `half-loop.json` | up, down |
| Medium half-loop | `medium-half-loop.json` | left/right, up/down |
| Large half-loop | `large-half-loop.json` | left/right, up/down |
| Quarter loop | `quarter-loop.json` | standard and Multi-Dimension, up/down |
| Corkscrew | `corkscrew.json` | left/right, up/down |
| Large corkscrew | `large-corkscrew.json` | left/right, up/down |

Flyer half-loops, flyer corkscrews and dive loops are not listed because the viewer has no builders for them.

Each part has two shape parameters, shared by its variants and all rides:

- **Lower handle**: entry for up pieces, exit for down pieces.
- **Upper handle**: exit for up pieces, entry for down pieces.
- For vertical loops they are instead the **entry/exit** and **apex** handles.

Ratios multiply the endpoint chord length using the existing builder convention. Both must be finite and in `[0.01, 2]`. Endpoint positions and angles remain fixed. The large half-loop's internal vertical point is still derived from the curve and can move as handles change. Corkscrew roll is unchanged. No midpoint, roll, profile or brace editing is included.

Edits rebuild only the isolated preview. Drag left to orbit, drag right to pan, and scroll to zoom. **Frame** fits the current mesh; **Side view** aligns to the side profile. **Wireframe** uses the device's existing wireframe support when available. The preview uses a simple forward-lit shader, not the park's PBR/deferred lighting; geometry, normals, vertex colors and winding come from production generation. The camera keeps the viewer's X mirror and Vulkan projection Y flip.

## Source content and saving

The source of truth is the files above, in `RCT3DViewer/Content/TrackPieces`.

Workshop locates the repository from its build location, working directory or executable ancestors. If it cannot, enter the repository root in Track Editor and select **Open/reload source**, which reloads every part. This explicitly requires the source viewer project, not a runtime output folder. The selected part's definition path is displayed.

- **Save source** writes the selected part's JSON using a temporary file and atomic replacement. Commit this file to share the new shape.
- **Reload** reloads the selected part, asking before discarding unsaved edits. Switching parts or navigating to the menu retains edits (`*` marks unsaved parts); closing Workshop does not save them automatically.
- External file changes block saving until reload, rather than silently overwriting them.
- Missing/malformed definitions, unknown schema fields/versions, out-of-range values and file-operation errors are displayed and logged to `logs/workshop.txt`.

Viewer build/publish copies the definitions into `Content/TrackPieces` in its output. The viewer reads one immutable snapshot of each on first use; rebuild and restart it after saving source changes. Workshop always previews its in-memory edited definition, never its output copy. There is no override stack, C# value transcription, or runtime-to-source synchronization.

## Manual verification

Build validation does not replace visual verification. Open Track Editor, adjust each handle, inspect all parts, variants and camera controls, then save/reload. Check discard confirmation and an external-file conflict. Rebuild/restart the viewer and inspect the joins with neighboring pieces. Existing default ratios should preserve the prior geometry; other piece families and ride definitions are unchanged. No automated tests are added or run for this feature.
