import configuration
import json
import os
import sys
import tempfile

from exporter import Exporter
from exporters.object_utils import read_object_metadata, sprite_record


class WallSprites:
    OBJECT_ID = "rct2.scenery_wall.wbr1"
    IMAGE_REFERENCE = "$RCT2:OBJDATA/WBR1.DAT[0..5]"
    SPRITE_COUNT = 6

    @staticmethod
    def export_brick_wall():
        metadata_path = os.path.join(
            os.path.dirname(configuration.OPENRCT2_BIN), "data", "object", "rct2",
            "scenery_wall", f"{WallSprites.OBJECT_ID}.json")
        object_path = os.path.join(configuration.GAME_PATH, "ObjData", "WBR1.DAT")
        raw_dir = os.path.join(configuration.RAW_DIR, "scenery_wall", "rct2.wbr1")

        try:
            metadata = read_object_metadata(metadata_path)
            if (metadata.get("id") != WallSprites.OBJECT_ID
                    or metadata.get("objectType") != "scenery_wall"
                    or metadata.get("images") != [WallSprites.IMAGE_REFERENCE]):
                raise ValueError(f"Unsupported brick wall object metadata: {metadata_path}")
            if not os.path.isfile(object_path):
                raise FileNotFoundError(f"Brick wall DAT not found: {object_path}")

            os.makedirs(raw_dir, exist_ok=True)
            with tempfile.TemporaryDirectory(prefix=".wall-", dir=raw_dir) as staging:
                try:
                    exported = Exporter.export_object(object_path, staging)
                except SystemExit as error:
                    raise ValueError(f"OpenRCT2 export terminated with code {error.code}") from error
                if not exported:
                    raise ValueError(f"OpenRCT2 could not export {object_path}")

                offsets_path = os.path.join(staging, "sprite_offsets.json")
                with open(offsets_path, "r", encoding="utf-8") as source:
                    offsets = json.load(source)
                if not isinstance(offsets, dict) or set(offsets) != {
                        str(index) for index in range(WallSprites.SPRITE_COUNT)}:
                    raise ValueError(f"Unexpected brick wall sprite count: {offsets_path}")

                for index in range(WallSprites.SPRITE_COUNT):
                    if offsets[str(index)] is None:
                        continue
                    sprite = sprite_record(offsets, index, offsets_path)
                    if sprite["file"] != f"{index}.png" or not os.path.isfile(
                            os.path.join(staging, sprite["file"])):
                        raise ValueError(f"Unexpected or missing sprite {index}: {offsets_path}")

                for index in range(WallSprites.SPRITE_COUNT):
                    filename = f"{index}.png"
                    destination = os.path.join(raw_dir, filename)
                    if offsets[str(index)] is None:
                        if os.path.exists(destination):
                            os.remove(destination)
                    else:
                        os.replace(os.path.join(staging, filename), destination)
                os.replace(offsets_path, os.path.join(raw_dir, "sprite_offsets.json"))

            print(f"Exported {WallSprites.OBJECT_ID} sprites to {raw_dir}.")
            return True
        except (OSError, ValueError, KeyError) as error:
            print(f" [!] Brick wall sprite export failed: {error}", file=sys.stderr)
            return False
