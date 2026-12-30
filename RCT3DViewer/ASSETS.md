# RCT-3D viewer asset formats

Paths in this guide are relative to this project directory. See [AssetSource](../AssetSource/README.md) for packed texture channels and [AssetExtractor](../AssetExtractor/README.md) for reference sprite extraction.

## Ride vehicle models

Place `data.json` in `Assets/vehicle/<edition>.<object-name>/`. For example:

```json
{
  "matches": ["rct1.ride.wooden_rc_trains", "rct2.ride.ptct1"],
  "cars": [
	{
	  "model": "car.glb",
	  "rotation": [0, 180, 0],
	  "seats": [{ "position": [-0.38, 1.1, 0.2], "rotation": [0, 0, 0] }]
	}
  ]
}
```

Without `matches`, `rct1.wooden_rc_trains` maps to `rct1.ride.wooden_rc_trains`; full IDs are not valid folder names for this fallback. With `matches`, only its listed IDs apply; an empty or malformed array is an error. Definitions are indexed at startup. Duplicate IDs or hash collisions warn, and the first folder in ordinal path order wins. Legacy-only or unmatched descriptors use the fallback cube. Models are loaded on demand for the park. Paths must resolve inside the vehicle folder.

- `modelScale` defaults to `1.0`, must be finite and positive, and scales vertices and bounds at load. Authored origin and orientation are retained (Y up, X width, Z length).
- Car `rotation` is `[X, Y, Z]` in degrees (pitch, yaw, roll), defaults to zero, and must be finite. It rotates the model or cube and its seats around the model origin before the vehicle pose; it does not affect offsets. `localOffset` and `worldOffset` position the whole car. The defined-car local offset defaults to zero, while the unmatched fallback is 0.37.
- Each seat has model-local XYZ `position` and yaw/pitch/roll `rotation` in degrees, composed before car and vehicle rotations. Values default to zero. Seat positions are not affected by `modelScale`. Missing `seats` gives one default seat; an empty array gives none. Reversed cars turn 180 degrees around local Y without changing track movement.
- Missing, null, or unusable models use the cube; errors are logged once per type per park. `size` affects only the cube. Vehicles of the same type share geometry and materials; park-specific resources unload with the park.
- Optional per-car `lights` is an array, for example `"lights": [{ "position": [0, 1, 0.8], "color": "#AA0000", "range": 12 }]`. Each position requires three finite model-local world-unit coordinates, unaffected by `modelScale` like seat positions; car and vehicle rotations and positional offsets are applied by the rendered model transform. Colors are sRGB `#RRGGBB`; range is a finite positive world-unit radius whose square must also be finite. Unknown/repeated emitter fields or malformed values are errors. Missing or empty arrays emit no light, as do hidden vehicles. Configured emitters also work with fallback cubes. Emitters follow interpolated poses even off-screen and illuminate opaque/translucent surfaces, water highlights, and snow through the existing Point Lights option. Lights do not cast shadows or account for occlusion; see [renderer limits](Render/README.md#render-paths-and-limits).

All meshes in a vehicle model share one texture set. `<model>_color.png` selects the model-prefixed set, using the model's filename stem even for a model in a subfolder. Otherwise `color.png` selects the folder set. Both are searched in the vehicle asset folder. If neither exists, imported materials are used. Channels are not mixed across sets. Color is RGBA albedo/opacity; `mask` RGB selects body, trim, and tertiary palette colours. Use `<model>_mask.png`, not `<model>_color_mask.png`. Invalid or mismatched maps fail the model rather than selecting another set.

## Unpacked model textures

The optional maps are `color`, `mask`, `normal`, `occlusion`, `height`, `roughness`, `metalness`, `sss`, and `emission` PNGs. Present maps must have matching dimensions. Color is RGBA albedo/opacity; mask RGB selects the primary, secondary, and tertiary palette colours. Normal is tangent-space XYZ in RGB; scalar maps use red. The renderer packs normal XY, occlusion, and height into normal RGBA, and roughness, metalness, SSS, and emission into specular RGBA. Neutral defaults are white color, black mask, normal XY (128, 128), occlusion and roughness 255, and height, metalness, SSS, and emission 0. Emission is capped at 254; height currently has no visual effect in walls. These unpacked maps are not `_n` or `_s` companions.

## Maze wall textures

Place each wall style's unpacked maps in `Assets/ride/rct2.hmaze/<style>/`, where `<style>` is `bricks`, `hedge`, `ice`, or `wood`. The top 8 of 64 rows cover wall tops and the lower 56 cover wall sides. Present maps must be 64 pixels high, at least 2 pixels wide, and have matching dimensions within each style. A missing `color.png` uses the missing texture and logs a warning; absent companion maps use the unpacked defaults above. All styles use the same procedural geometry and the existing dirt terrain texture for the floor. Maze meshes are built when a park is loaded; reload the park after changing its maze or textures.

## Path accessory models

Use `Assets/footpath_item/<edition>.<name>/mesh.glb` and any unpacked texture maps in the same directory. `rct2.litter1` maps to `rct2.footpath_item.litter1`. Directories are indexed at startup; meshes and maps load only for objects used by a park. Root-level GLBs and old manifests are not used. The unrotated model is placed at the northwest path edge, with Y up and three world units per tile. Unmatched and unsupported accessories are skipped. Warnings use the available modern or legacy identity and hash; raw legacy DAT objects may lack a matching modern ID. Invalid assets report loading errors.

## Wall scenery and park-boundary models

Use `Assets/scenery_wall/<edition>.<name>/flat.glb` and/or `diagonal.glb` with shared unpacked maps. `rct2.wfw1` maps to `rct2.scenery_wall.wfw1`. Center the origin on the edge with Y up, X spanning one three-unit tile, and Z as thickness. Diagonal variants rise along local +X and are flipped around Y when needed. Walls use a 0.0625-world-unit inset. Missing variants are skipped and logged once per asset and variant, not substituted.

Optional `Assets/scenery_wall/redirect.json` maps IDs to directly loaded assets: `{ "rct1.roman_column_wall": "rct2.wc3" }` redirects to `rct2.scenery_wall.wc3`. Short and full case-sensitive IDs are supported. Redirects override the source asset, do not chain or target park boundaries, and retain native placement and recolouring. Unavailable targets warn and preserve the original lookup. Malformed entries, duplicate normalized sources, and hash collisions report errors. Restart after changing redirects. The supplied `rct2.wc3` only has a flat variant.

`Assets/scenery_wall/park_boundary/` is optional and follows the same layout. Fence placement follows the native boundary mask, including entrance gaps, and belongs to the unowned tile. Heights follow edge endpoints without pitching posts. Missing requested variants log once per park. Walls and boundaries use scenery distance, region culling, and wireframe. Reload after external ownership changes.

## Stall and small scenery models

- **Stalls:** Use `Assets/ride/<edition>.<name>/mesh.glb` with optional unpacked maps in the same folder (`rct1.toilets` maps to `rct1.ride.toilets`). All meshes share the folder maps, which replace embedded materials and use the neutral defaults above when absent. Mask RGB selects the ride's main, additional, and support colours respectively; unmasked areas retain the color map. Assets are indexed at startup and loaded when used; root-level GLBs are not loaded. Center the origin at base height, Y up, with the front facing +Z; the viewer rotates the model to the stall direction. Unmatched and multi-tile stalls use blue placeholders, with unmatched object hashes logged. Legacy descriptors do not get automatic aliases.
- **Small scenery:** Use `Assets/scenery_small/<edition>.<name>/mesh.glb` plus optional unpacked maps. `rct2.brbase` maps to `rct2.scenery_small.brbase`. Assets are indexed at startup but loaded only when used. Full, half, and three-quarter tiles place the origin at tile center; quarter-tile objects use the quadrant center. Models rotate by native direction at native base height. Author shape-specific offsets into the model; sprite-painting offsets are not applied. Missing models warn. Large-scenery model placement is not implemented.

## Scenery render layers

Wall, park-boundary, and small-scenery folders may contain `data.json`, for example `{ "layer": "translucent" }`. The layer applies to the whole asset, including all meshes and wall variants. Supported values are `solid`, `cutout`, and `translucent`; missing metadata or layer defaults to `solid`. Currently `solid` and `cutout` both use the existing alpha-cutout visible and shadow shaders. Invalid metadata reports its path. Wall redirects use the target asset's layer; restart after changing metadata.

Translucent scenery uses color-map alpha as opacity and the recoloured albedo as transmission tint. It is forward-rendered after water, depth-tests and writes depth, and casts cutout shadows using the existing alpha threshold. The renderer assumes scenery is not underwater and the camera is above water. Translucent batches are sorted approximately, so overlaps and intersections can show ordering artifacts. Dual-source blending support is required.

## Path surface textures

Use `Assets/footpath_surface/<edition>.<name>/` (for example `rct1.dirt` maps to `rct1.footpath_surface.dirt`). `NN.png` is RGBA albedo/opacity. Optional 32x32 `NN_n.png` stores normal XY and occlusion in RGB; `NN_s.png` stores roughness, metalness, and scalar subsurface scattering in RGB. The sprite index follows connections and corners, including slopes. Only variants used by visible paths are loaded. Missing companions use solid defaults; missing variants and unsupported queue junctions use `missing.png` and log. Opacity is cut out in both visible and shadow passes.

Invisible normal or queue surfaces skip the surface mesh and missing-texture warnings; railings, platforms, supports, and accessories remain independent. Invisible path tiles skip all path visuals but remain navigable.

## Path structure textures

Use `Assets/footpath_railings/<edition>.<name>.png` with optional `_n` and `_s` maps. `rct2.wood.png` maps to `rct2.footpath_railings.wood`. Atlases are 64x128: one-based rows 1–64 are platform top/bottom; 67–70 and 75–78 are north/south and east/west side strips (X 1–64); `(1,81)–(64,96)` holds railing and `(1,97)–(64,128)` holds supports. Default geometry uses each region's upper-left pixel. Queue railings use their atlas; canonical bamboo IDs fall back to solid colours. Opacity is cut out in visible and shadow passes.

Optional `config.json` overrides railing IDs (for example `"rct1ll.bamboo": "rct2.bamboo_brown"`), selecting the target's material, railing, and support geometry. Full object IDs can be used for legacy sources. `_fallback` names a loaded texture or built-in bamboo material for missing textures without changing geometry. The default is `Assets/terrain_surface/missing.png`. Mappings do not chain; missing targets warn, invalid or duplicate entries report errors, and invisible IDs cannot be remapped.

## Vegetation textures

Use full object IDs under `Assets/vegetation/`, for example `rct2.scenery_small.tac.png`. The matching JSON records `objectId`, `panelWidth`, `panelHeight`, and `groundAnchorY` measured from each panel's top. Atlases hold north and west faces for the combined vegetation model. Optional `_n` and `_s` maps use the same stem. The scale is 64 pixels across the diagonal of a three-unit tile. Exports belong to the custom vegetation group, distinct from native-type `scenery_small` and `scenery_large` folders.
