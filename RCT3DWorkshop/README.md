# RCT3D Workshop

Development-only, cross-platform .NET 10 application using the viewer's Silk.NET Vulkan window, swapchain, frame coordination, input bridge, ImGui renderer, mesh buffers and production track builders. No WPF or park loading is involved. It is not part of the viewer's published application.

## Run

Set **RCT3D-Workshop** as the startup project in Visual Studio, or from the repository root:

```sh
dotnet run --project RCT3DWorkshop -c Release
```

The viewer project reference uses its existing shader and native-adapter build requirements. On Windows, native building remains limited to the base `openrct2` library target. On Linux, supply an existing ABI-compatible adapter as described in the [viewer development guide](../RCT3DViewer/README.md). Workshop itself does not initialize OpenRCT2 or require a park.

## Editors

Use the **File** menu to select/reload the repository, save or reload the current source, or return to the main menu. **View** contains preview camera and wireframe controls. Use **Edit > Undo/Redo** or Ctrl+Z and Ctrl+Y (or Ctrl+Shift+Z) to reverse or restore edits; a drag is one history entry. Text fields retain their own keyboard editing while focused. History keeps up to 100 edits and resets when changing workspaces, switching between rails and braces, changing the selected track or preview piece, changing the Track Shaper part, or reloading source. Saving does not clear it. The bottom status bar displays messages, errors, preview triangle counts and unsaved state. Hover a truncated message to read it in full.

- **Track Editor**: rail profiles and brace meshes for supported track definitions; stations are not editable yet.
- **Track Shaper**: loop and corkscrew handle editing with live preview.
- **Vehicle Editor**: placeholder for vehicle seats and lights.

## Track Editor

Select a track definition to edit its rail cross-section. The track selector lists the definitions currently supported by the editor; their JSON files are in `RCT3DViewer/Content/Rides`. Mini steel is shared by the Junior, Classic Mini and Mini Roller Coasters; Box spine by the Twister, Hyper Twister and Vertical Drop; Schwarzkopf by the Looping and LIM Launched coasters; and the wooden definitions by the Wooden and Classic Wooden coasters. Bobsleigh has separate tracked and bedded definitions; wooden tracks have separate ordinary and loop definitions. The Side Friction loop-preview definition preserves rendering of unusual loop pieces; the ride does not support building loops. The ride chooses the appropriate definition for each piece. Edits affect every ride using the selected definition. Rail shapes share one list across LODs: select their visible LODs individually, and use the LOD selector to preview a level. Circle segments and box corner radii can be overridden per LOD.

- **Shapes** are circles, boxes or open/closed polylines, swept along the track. Boxes have an optional **Corner radius**: zero produces four flat sides, while a positive radius uses the existing rounded-box shading. The radius must be less than half the smaller box dimension. Polyline points are relative to the shape origin; their order controls facing. Use separate shapes for hard edges.
- Each shape has a color slot or fixed color, roughness, metalness, **Mirror** (adds a copy reflected across X = 0), **Chain lift only** and a station condition: any piece, station only or non-station only.
- **Canvas**: drag a shape or polyline edge to move it, drag a square handle to resize or edit a point, right-drag to pan and scroll to zoom. **Snap** applies to dragging. +X is to the right when looking along the track, matching the preview's **Along track** view. Braces appear faded and read-only as a reference.
- **Preview**: a flat piece or any Track Shaper piece, at the edited LOD, optionally with a chain lift. The flat preview can also show a station piece. A 3×3 grid marks one world tile at the model origin. Ride centerline height offsets are not applied in the preview.


The viewer loads these JSON profiles through shared track definitions; rides that share a definition use the same profile. Existing C# braces do not follow rails which you move. Water and specialized deformation stay in C#; the Log Flume reverser retains its existing deformation. The Corkscrew profile does not change the Hypercoaster's Arrow tubular track. Other track definitions are not yet editable; some require piece-specific profiles. Saving, reloading and runtime copies work as described under [Source content and saving](#source-content-and-saving).

### Brace meshes

Choose **Braces** in the Track Editor. Box spine, Schwarzkopf, Air Powered Vertical, Hybrid, Steel Wild Mouse, Multi-Dimension, Miniature Railway, Mine Train, Wooden, Side Friction and Virginia Reel have editable JSON braces. Other tracks retain their existing C# braces where applicable. **Create brace override** starts an empty JSON replacement across all LODs; it replaces C# braces on every piece, including stations. Each mesh can be restricted to specific LODs, chain lifts and station or non-station pieces. The replacement keeps the track's other specialized geometry and deformation; other piece-specific conditions are not yet supported.

Set the repeat interval, then add meshes. An empty mesh can be built from vertices and indexed triangles; **Add box mesh** provides an editable starting shape. Coordinates are local X (side), Y (up), Z (forward). The workspace places X and Y views above the Z view and interactive 3D preview. The orthographic views show faded, read-only rail profiles extending one tile and the other brace meshes for reference; brace references include meshes hidden at the preview LOD. Click a vertex or left-drag empty space to box-select vertices of the active mesh, including vertices that overlap in the projection. Hold Shift to add to the selection; drag a selected vertex to move the selection together. The vertex fields and remove action affect the active vertex only, marked with an asterisk in the list. Right-drag to pan each view, scroll to zoom and use the snap controls as needed. Triangle indices are zero-based. The selected triangle's yellow line shows its outward normal; reverse it if necessary and check the 3D preview. Remove individual triangles to omit hidden faces. Materials and flat or smooth normals are set per mesh; smooth normals average adjacent triangle normals at shared vertices. Meshes share geometry across their enabled LODs; use separate meshes when different LODs require different geometry. Invalid triangles and spacing are reported rather than saved. No attachment system or automatic conversion of existing C# braces is included.

## Track Shaper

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

Edits rebuild only the isolated preview. Drag left to orbit, drag right to pan, and scroll to zoom. **Frame** fits the current mesh; **Side view** aligns to the side profile. **Wireframe** uses the device's existing wireframe support when available. The preview uses the production track material data and PBR lighting primitives with a fixed preview light, not the park's environment. **View** can toggle temporal anti-aliasing (TAA) and ambient occlusion (SSAO), or show ambient occlusion by itself. SSAO is unavailable on devices without the required image formats. These controls also apply to the Track Editor preview. Geometry, normals, vertex colors, roughness, metalness and winding come from production generation; the camera keeps the viewer's X mirror and Vulkan projection Y flip.

## Source content and saving

The source of truth is the JSON files above, in `RCT3DViewer/Content/TrackPieces` and `RCT3DViewer/Content/Rides`.

Ride profiles use schema version 2. Shapes and brace meshes may specify `lodLevels` (omitted means all levels); circle `lodSegments` and box `lodCornerRadii` arrays provide three optional per-LOD overrides, with `null` inheriting the shared value. Version 1 ride profiles must be migrated before loading.

Workshop locates the repository from its build location, working directory or executable ancestors. If it cannot, use **File > Open/reload repository** to enter the repository root and reload every definition. This explicitly requires the source viewer project, not a runtime output folder. The selected definition's path is displayed.

- **File > Save source** writes the selected definition's JSON using a temporary file and atomic replacement. Commit this file to share the changes.
- **File > Reload selected source** reloads the selected definition, asking before discarding unsaved edits. Switching definitions or navigating to the menu retains edits (`*` marks unsaved definitions); closing Workshop does not save them automatically.
- External file changes block saving until reload, rather than silently overwriting them.
- Missing/malformed definitions, unknown schema fields/versions, out-of-range values and file-operation errors are displayed and logged to `logs/workshop.txt`.

Viewer build/publish copies the definitions into `Content/TrackPieces` and `Content/Rides` in its output. The viewer reads one immutable snapshot of each on first use; rebuild and restart it after saving source changes. Workshop previews in-memory edits for the supported track definitions, never its output copies. There is no runtime-to-source synchronization.

## Manual verification

Build validation does not replace visual verification. In the Track Editor and Track Shaper, vary roughness and metalness, orbit and zoom, resize the window, edit geometry live and toggle TAA, SSAO, the SSAO view and wireframe. Check the grid and preview edges for artifacts or stale history. In Track Shaper, adjust each handle, inspect all parts and variants, then save/reload. Check discard confirmation and an external-file conflict. Rebuild/restart the viewer and inspect the joins with neighboring pieces. Existing default ratios should preserve the prior geometry; other piece families and ride definitions are unchanged. No automated tests are added or run for this feature.
