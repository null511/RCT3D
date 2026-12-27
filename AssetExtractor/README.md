# AssetExtractor

AssetExtractor is a separate utility for extracting and processing sprites from RCT and OpenRCT2 installations. From this directory, create a Python virtual environment and install the dependencies in `requirements.txt`:

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
```

Set the paths in `configuration.py` for the commands you use. Relative `RAW_DIR` and `OUTPUT_DIR` paths resolve against the working directory. Commands below are run from the `AssetExtractor` directory. Exports are not automatically deployed to the viewer.

## Generated water and weather textures

Run these standalone generators from this directory with Python 3:

```powershell
python .\generate_water_textures.py
python .\generate_weather_textures.py
```

They use only the standard library and write directly to the viewer's Assets directory, independently of the working directory or extraction configuration. The water generator writes `Assets\Water\normal.png`: a deterministic seamless 512x512 RGB tangent-space normal map derived from 96 periodic height modes across three frequency bands, with weaker fine-scale gradients. RGB encodes XYZ from [-1, 1] to [0, 1]; it is linear data, not sRGB.

The weather generator writes `Assets\Weather\rain.png` and `snow.png`, preserving the original seeds, 1,150 rain streaks and 850 snowflakes. Rain RGB packs normal X/Y in R/G and opacity in B, with no alpha or colour data; +Y follows increasing texture V. Snow is a white RGBA opacity mask. The viewer loads these textures as linear data with repeating, mipmapped sampling. These maintained generators live here, not in the temporary AssetSource directory.

## Water texture references

```powershell
.\.venv\Scripts\python.exe main.py --export-water
```

Configure `GAME_PATH` for RCT2 and `OPENRCT2_BIN` for OpenRCT2. This extracts the flat transparent water overlay from RCT2's `Data\g1.dat` and the flat opaque overlay from OpenRCT2's `data\g2.dat`. It uses their native offsets and the same 1:2 projection conversion as path surfaces. The resulting 32x32 indexed PNGs are `OUTPUT_DIR\water\overlay.png` and `opaque.png`. Index 0 is transparent; indices 230–234 and 235–239 represent animated waves and sparkles. The PNG palette is a static preview, not the current park's palette or an animation. The transparent overlay does not include OpenRCT2's separately blended water mask, which depends on the background. The opaque image is a standalone reference, not a reconstruction of transparent-water blending.

Outputs are staged before replacement, and unsupported or missing data is reported. The command does not export a park palette, implement animation, or deploy assets to the viewer.

## Vegetation sprites

Configure `GAME_PATH` for RCT2 and `OPENRCT2_BIN` for the installed OpenRCT2 executable, then run:

```powershell
.\.venv\Scripts\python.exe main.py --export-vegetation yes
```

The exporter discovers built-in RCT2 tree and shrub objects and reads their referenced DAT files from `GAME_PATH\ObjData`. For an object such as `rct2.scenery_small.tac`, raw sprites and offsets go to `RAW_DIR\vegetation\rct2.scenery_small.tac` when it references one DAT, and the combined north/west atlas and ground-anchor metadata go to `OUTPUT_DIR\vegetation\rct2.scenery_small.tac.png` and `rct2.scenery_small.tac.json`. Objects referencing multiple DAT files keep separate raw `<DAT-name>` subfolders and produce atlas/sidecar names with a `-<DAT-name>` suffix. Filenames retain the full OpenRCT2 object ID; metadata also records that ID for reliable lookup. Panels are aligned using their native sprite origins; the metadata records the common ground anchor and panel dimensions in pixels. Copy the files into `RCT3DViewer\Assets\vegetation`. Large scenery retains `scenery_large` in its full ID. Existing directional `_n` and `_s` companions, when available, are combined using the same alignment. Existing raw files under `RAW_DIR\scenery_small` and `RAW_DIR\scenery_large` are left untouched; new exports and processing use `RAW_DIR\vegetation`.

## Vehicle reference sprites

AssetExtractor exports four primary flat-track directions for every car type defined by a ride object's metadata. It reads metadata from a `.parkobj` file or, with `--vehicle-metadata`, from a separate JSON file for a DAT source. Configure `OPENRCT2_BIN` in `configuration.py`.

For example, to extract the Mine Train coaster:

```powershell
.\.venv\Scripts\python.exe main.py --export-vehicle "C:\Program Files\OpenRCT2\data\object\rct1\ride\rct1.ride.mine_trains.parkobj"
```

The full raw indexed sprite set and original drawing offsets are saved under `RAW_DIR\Vehicles\<object-id>\<source-name>`. Primary views and `reference_views.json` are written under `OUTPUT_DIR\vehicles\<object-id>`, with `car-<type>-view-<direction>.png` and a matching `car-<type>-view-<direction>-mask.png` per car type and cardinal direction. The native-size RGBA image converts remappable palette pixels to twelve grayscale shades while preserving fixed colours and transparency. The same-size RGB mask marks primary/body, secondary/trim, and tertiary palette ramps in R, G, and B respectively; a view without those pixels has a black mask. The sidecar records each mask filename as `mask_file` alongside the original source index and drawing offset.

All three palette ramps are exported as tintable, matching the standard vehicle painter independently of the car's colour-picker flags. Some specialized vehicle painters use fewer remaps, so their references can include mask channels that those painters do not use. The export does not compose rider overlays or other special layers.

Reruns replace only the named final outputs. Images, masks, and the sidecar are staged before replacement. Missing files, incompatible metadata, or export failures report an error and return a nonzero exit code. Running without `--export-vehicle` keeps the existing extraction/processing workflow; the vehicle command does not process vegetation or deploy assets into the viewer.

## Base-block source sprites for inspection

```powershell
.\.venv\Scripts\python.exe main.py --export-base-blocks
```

This extraction-only command finds the built-in RCT2 small-scenery objects `rct2.scenery_small.brbase`, `rct2.scenery_small.brbase2`, and `rct2.scenery_small.brbase3`. Their `originalId` metadata refers to the legacy `BRBASE`, `BRBASE2`, and `BRBASE3` DAT sources. Raw sprites, sprite offsets, and a copy of each object's metadata are written under `RAW_DIR\scenery_small\<edition>.<name>`; multiple DAT sources use separate DAT-name subfolders. Previously extracted full-ID folders are left untouched. This does not create viewer assets or add base-block model loading to the viewer.

## Small and large scenery references

```powershell
.\.venv\Scripts\python.exe main.py --export-scenery
```

Configure `GAME_PATH` for RCT2 and `OPENRCT2_BIN` for OpenRCT2. The command discovers installed small and large scenery, excluding trees and shrubs using the vegetation exporter's tree/flower classification. It extracts referenced RCT2 DATs and packed object sprites with their original indexed pixels and offsets to `RAW_DIR\scenery_small\<edition>.<name>` or `RAW_DIR\scenery_large\<edition>.<name>`, alongside the original object metadata. Objects with multiple sources use separate source-name subfolders. Existing unrelated files and old raw layouts are not deleted.

Each successful object produces `<edition>.<name>.png` and `<edition>.<name>-mask.png` under its matching `OUTPUT_DIR` scenery category. These are native-size, unstraightened references of object image 0 only, which may be incomplete for multi-tile or animated objects. Enabled tint palette ramps become grayscale in the RGBA image; fixed colours and transparency are preserved. The same-size RGB mask indicates primary, secondary and tertiary tint in R, G and B; non-recolourable objects receive a black mask. Unsupported sources, missing files, duplicate names and other failures are reported per object and cause a nonzero exit code while other objects are attempted. The references are not automatically deployed and do not implement scenery model loading.

## Brick wall sprite review

```powershell
.\.venv\Scripts\python.exe main.py --export-wall-sprites
```

Configure `GAME_PATH` for RCT2 and `OPENRCT2_BIN` for OpenRCT2. The command validates the installed `rct2.scenery_wall.wbr1` object definition and exports `GAME_PATH\ObjData\WBR1.DAT` directly. It exports only the original Brick Wall, not a gate or the alternate Brick Wall object.

The complete sprite set is written to `RAW_DIR\scenery_wall\rct2.wbr1`. Numbered PNGs retain the original sprite pixels; `sprite_offsets.json` maps zero-based indices to filenames and original drawing offsets, with `null` for empty slots. This action does not produce a square texture or deploy assets to the viewer. Exports are staged before publication. Reruns replace the six numbered sprite slots and offsets, removing a numbered PNG if that slot is empty; other files are left untouched. Missing input, incompatible metadata and export failures report an error and return a nonzero exit code.

## Wall reference textures

```powershell
.\.venv\Scripts\python.exe main.py --export-walls
```

Configure `OPENRCT2_BIN`, `GAME_PATH` for RCT2 and `RCT1_PATH` for RCT1 Loopy Landscapes in `configuration.py`. The command discovers installed wall object definitions and exports their first referenced image directly from the RCT2 DAT, packed object archive or RCT1 CSG data; it does not substitute OpenRCT2 fallback sprites. CSG objects require `Data\CSG1I.DAT` and `Data\CSG1.DAT` (or `CSG1.1`), with the alternate index location `RCTdeluxe_install\Data\CSG1I.DAT` also supported. Unsupported references, missing game data and other failures are reported per object; remaining walls are attempted and any failure returns a nonzero exit code.

`OUTPUT_DIR\scenery_wall` receives `<edition>.<name>.png` and `<edition>.<name>-mask.png` per successful object. The first is an RGBA reference straightened from object image 0, with its native pixel scale preserved and transparent padding to make a square. Dimensions vary by sprite; no resizing is applied. Recolourable pixels use twelve grayscale shade levels from 1/12 to white, while fixed-colour pixels retain their original colours. The matching RGB mask has binary primary, secondary and tertiary recolour membership in R, G and B; non-recolourable walls have a black mask.

Only image 0 is used, including for doors, glass and animated objects: separate layers, scrolling text, alternate faces and frames are not composed, so these may be incomplete references. Outputs are staged before replacement; a failed conversion leaves previous outputs in place, and unrelated files are not deleted. Re-run the command to replace older scaled or coloured exports. These exports are not automatically deployed to the viewer.

## Path sprites and textures

```powershell
.\.venv\Scripts\python.exe main.py --export-paths
```

Configure `OPENRCT2_BIN` in `configuration.py`. The command discovers `.parkobj` and `.json` footpath surface objects in the installed OpenRCT2 object groups, excluding invisible path and queue surfaces. It exports each complete sprite set to `RAW_DIR\footpath_surface\<edition>.<name>`, with original drawing offsets in `sprite_offsets.json`. For example, `rct1.footpath_surface.dirt` uses `rct1.dirt`. Raw exports include preview and slope sprites. OpenRCT2 resolves referenced game sprites using its own data configuration and may use an object's RCT2 fallback images when RCT1 CSG data is unavailable; the appropriate game data must be configured in OpenRCT2.

Square 32x32 RGBA textures are written to `OUTPUT_DIR\footpath_surface\<edition>.<name>`. Ordinary paths export the 47 flat indices `01`–`16` and `21`–`51`; queues export 11 flat variants, excluding three- and four-way junction indices `08`, `12`, `14`, `15`, and `16`. The raw export still contains all source sprites. Original offsets align cropped sprites to the same tile footprint; preview and slope sprites are not converted. The conversion uses OpenRCT2's 1:2 projection, then aligns zero-based odd output columns one pixel downward, repeating the top sample and clipping the bottom pixel. Each object's textures are staged before replacement; previously exported excluded files are not automatically deleted. Errors are reported, other objects are still attempted, and any failure returns a nonzero exit code. Re-export to apply conversion changes to older outputs.

Copy the desired object directories to `RCT3DViewer\Assets\footpath_surface` to use them in the viewer.

## Path railing platform references

```powershell
.\.venv\Scripts\python.exe main.py --export-path-railings
```

Configure `OPENRCT2_BIN` in `configuration.py` and configure the required game data in OpenRCT2. The command discovers installed footpath railing objects, excluding the invisible variants. Each object's raw sprites and original offsets are exported to `RAW_DIR\footpath_railings\<edition>.<name>`. It converts one flat platform sprite per object (index 87 for box supports, 52 for pole supports) into a 32x32 RGBA reference at `OUTPUT_DIR\footpath_railings\<edition>.<name>.png`.

The conversion uses parity-aware 1:2 projection sampling, with original offsets. Sprite edges and transparent pixels are retained; these are reference images, not finished seamless textures. Colours are not remapped. The viewer currently requires 64x128 platform textures, so these references cannot be copied directly into its assets. Reruns replace named outputs, errors are reported per object, and any failure returns a nonzero exit code.

## Terrain surface textures

```powershell
.\.venv\Scripts\python.exe main.py --export-terrain
```

Configure `GAME_PATH` for RCT2, `RCT1_PATH` for RCT1 Loopy Landscapes, and `OPENRCT2_BIN` for the installed OpenRCT2 executable in `configuration.py`. The command extracts only the required sprites from `GAME_PATH\Data\g1.dat`, RCT1's CSG files, and OpenRCT2's bundled terrain surface objects. It does not require `--extract-all` or pre-exported G1 PNGs. RCT1 requires `Data\CSG1I.DAT` and `Data\CSG1.DAT` (or `CSG1.1`), with the alternate index location `RCTdeluxe_install\Data\CSG1I.DAT` also supported. RCT1 surface objects and the official wildflowers object must be installed with OpenRCT2. Incompatible object layouts are reported rather than silently using fallback images.

Outputs are 32x32 PNGs in `OUTPUT_DIR\terrain`, including the existing RCT2 and grass textures and `roof_red`, `roof_grey`, `rust`, `wood`, `wildflowers`, `grid`, and `void`. Grid requires its installed RCT2 object definition and G1 sprites; void uses its official object's packed `images.dat`, without RCT1 CSG. Their grayscale exports replace indexed primary shades 243..254 with twelve evenly spaced brightness levels from 1/12 to white, retaining transparency and rejecting unexpected fixed coloured pixels.

Exports are staged and replace only named outputs; independent assets are attempted after errors, and a partial failure returns a nonzero exit code. To update packaged terrain surfaces, place textures in `RCT3DViewer\Assets\terrain_surface` using the `<edition>.<name>.png` naming convention and matching the packaged array dimensions (currently 64x64). The bundled grid/void images are nearest-neighbour enlargements of the 32x32 exports.

## Terrain side textures

```powershell
.\.venv\Scripts\python.exe main.py --export-terrain-sides
```

Configure `RCT1_PATH` in `configuration.py` to a RollerCoaster Tycoon 1 Loopy Landscapes installation and `OPENRCT2_BIN` to the installed OpenRCT2 executable. RCT1's `Data\CSG1I.DAT` and `Data\CSG1.DAT` (or `CSG1.1`), OpenRCT2's terrain edge objects under `data\object\rct1\terrain_edge`, and its `data\palettes.dat` are required for the additional sides. The command extracts only the needed RCT1 sprites into temporary files; it never substitutes RCT2 fallback sprites. The existing RCT2 sides still require previously extracted 32x31 sprites under `RAW_DIR\g1`: `sprite_1594.png` (rock), `sprite_1668.png` (wood_black), `sprite_1752.png` (wood_red), and `sprite_1836.png` (ice).

Each sprite is straightened into a 32x16 strip by moving the source window upward one pixel every two columns, then repeated vertically to produce a 32x32 RGBA texture without resampling. Outputs under `OUTPUT_DIR\terrain_side` are `rock.png`, `wood_black.png`, `wood_red.png`, `ice.png`, `brick.png`, `iron.png`, `grey.png`, `yellow.png`, `red.png`, `purple.png`, `green.png`, `stone_brown.png`, `stone_grey.png`, `skyscraper_a.png`, and `skyscraper_b.png`. `stone_grey.png` bakes OpenRCT2's default grey palette; it does not represent per-tile colour changes.

Reruns replace the named outputs; RCT1 outputs are staged before replacement. Missing/corrupt data, unsupported layouts, and output errors are reported and return a nonzero exit code; independent assets are still attempted. All RCT1 inputs are required for complete success. The command does not extract the existing RCT2 sprites or deploy textures into the viewer.

## Plain ride entrance and exit sprites

With `OPENRCT2_BIN` configured, run:

```powershell
.\.venv\Scripts\python.exe main.py --export-station plain
```

This requires the installed OpenRCT2 `data\object\rct2\station\rct2.station.plain.parkobj` and an RCT2 installation configured in OpenRCT2 so it can resolve the object's `g1.dat` images. It exports eight PNGs to `OUTPUT_DIR\station\plain`: `entrance-0.png` through `entrance-3.png` and `exit-0.png` through `exit-3.png`. Each combines the front and back layers at their original drawing offsets. `sprite_offsets.json` records composite offsets and source indices and offsets. Colours are not remapped; scrolling ride-name text and supports are drawn separately by OpenRCT2. Reruns replace only the named outputs. Missing data, incompatible object metadata, or export failures return a nonzero exit code.

## Park UI sprites

Install the requirements, then run (adjust the paths):

```powershell
.\.venv\Scripts\python.exe main.py --export-ui --ui-openrct2 "C:\Program Files\OpenRCT2\openrct2.exe" --ui-g1 "D:\Games\RollerCoaster Tycoon 2\Data\g1.dat" --ui-g2 "C:\Program Files\OpenRCT2\data\g2.dat" --ui-output "$env:LOCALAPPDATA\RCT3DViewer\ui-sprites"
```

Use OpenRCT2 data compatible with the repository's pinned OpenRCT2 version. On Linux, pass the installed OpenRCT2 executable and data paths and the .NET local application data path (normally `~/.local/share/RCT3DViewer/ui-sprites`) as `--ui-output`. The command produces `ui-sprites.png` and `ui-sprites.json`; restart the viewer after extraction. Re-run extraction after updates so the atlas includes the green-remapped g1 View toolbar sprite. The extracted assets stay in the per-user directory and are not part of release packages.
