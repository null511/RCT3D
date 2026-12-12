import os
import struct
import sys
import tempfile

import configuration
from PIL import Image
from exporters.Terrain import Terrain
from square import flat_path_to_square


class Water:
    @staticmethod
    def export():
        output_dir = os.path.join(configuration.OUTPUT_DIR, "water")
        sprites = (
            (os.path.join(configuration.GAME_PATH, "Data", "g1.dat"), 5053, "overlay.png",
             (45, 27, -21, 2), set(range(230, 240)) | {0}),
            (os.path.join(os.path.dirname(configuration.OPENRCT2_BIN), "data", "g2.dat"), 158, "opaque.png",
             (64, 31, -32, 0), set(range(230, 240)) | set(range(194, 198)) | {0}),
        )

        try:
            os.makedirs(output_dir, exist_ok=True)
            with tempfile.TemporaryDirectory(prefix=".water-", dir=output_dir) as staging:
                for sprite_file, index, filename, layout, expected_colours in sprites:
                    with open(sprite_file, "rb") as source:
                        header = source.read(8)
                        if len(header) != 8:
                            raise ValueError(f"Invalid sprite archive header: {sprite_file}")
                        count, _ = struct.unpack("<II", header)
                        if index >= count:
                            raise ValueError(f"Sprite {index} is missing from {sprite_file}")
                        source.seek(8 + index * 16)
                        entry = source.read(16)
                        if len(entry) != 16:
                            raise ValueError(f"Invalid sprite {index} entry in {sprite_file}")
                        _, width, height, x_offset, y_offset, _, _ = struct.unpack("<IhhhhHH", entry)
                        if (width, height, x_offset, y_offset) != layout:
                            raise ValueError(f"Unsupported sprite {index} layout in {sprite_file}")

                    raw_path = os.path.join(staging, f"{filename}.raw.png")
                    Terrain.run_sprite_command("export", sprite_file, index, raw_path)
                    with Image.open(raw_path) as source:
                        if source.size != (width, height) or source.mode != "P":
                            raise ValueError(f"Invalid indexed sprite {index} from {sprite_file}")
                        colours = source.getcolors(256)
                        if colours is None or {colour for _, colour in colours} != expected_colours:
                            raise ValueError(f"Unexpected palette indices in sprite {index} from {sprite_file}")
                        texture = flat_path_to_square(source, x_offset, y_offset, preserve_indices=True)
                        texture.save(os.path.join(staging, filename))

                for _, _, filename, _, _ in sprites:
                    os.replace(os.path.join(staging, filename), os.path.join(output_dir, filename))
            print(f"Exported square indexed water references to {output_dir}.")
            return True
        except (OSError, ValueError, RuntimeError) as error:
            print(f" [!] Water export failed: {error}", file=sys.stderr)
            return False
