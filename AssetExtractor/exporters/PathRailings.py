import configuration
import json
import os
import sys
import tempfile
import zipfile

from PIL import Image
from exporter import Exporter
from exporters.object_utils import discover_objects, object_output_name, read_object_metadata, sprite_record
from square import flat_platform_to_square


class PathRailings:
    INVISIBLE_IDS = frozenset((
        "openrct2.footpath_railings.invisible",
        "rct2tt.footpath_railings.circuitboard_invisible",
    ))

    @staticmethod
    def export_all():
        try:
            object_root, object_paths = discover_objects("footpath_railings")
            if not object_paths:
                raise ValueError(f"No footpath railing objects found under {object_root}")
        except (OSError, ValueError) as error:
            print(f" [!] Could not discover path railing objects: {error}", file=sys.stderr)
            return False

        success = True
        seen_ids = set()
        for object_path in object_paths:
            try:
                metadata = read_object_metadata(object_path)
                object_id = metadata.get("id")
                if metadata.get("objectType") != "footpath_railings":
                    raise ValueError(f"Invalid footpath railing metadata: {object_path}")

                output_name = object_output_name(object_id, "footpath_railings")
                if object_id in PathRailings.INVISIBLE_IDS:
                    continue

                output_key = os.path.normcase(output_name)
                if output_key in seen_ids:
                    raise ValueError(f"Duplicate path railing output name: {object_id}")

                seen_ids.add(output_key)

                properties = metadata.get("properties", {})
                if not isinstance(properties, dict):
                    raise ValueError(f"Invalid path railing properties: {object_path}")

                support_type = properties.get("supportType", "box")
                if support_type not in ("box", "pole"):
                    raise ValueError(f"Unsupported railing support type {support_type!r}: {object_path}")

                PathRailings.export(object_id, object_path, output_name, support_type)
            except (OSError, ValueError, KeyError, zipfile.BadZipFile) as error:
                print(f" [!] Path railing export failed for {object_path}: {error}", file=sys.stderr)
                success = False

        return success

    @staticmethod
    def export(object_id, object_path, output_name, support_type):
        raw_dir = os.path.join(configuration.RAW_DIR, "footpath_railings", output_name)
        output_dir = os.path.join(configuration.OUTPUT_DIR, "footpath_railings")
        os.makedirs(raw_dir, exist_ok=True)
        os.makedirs(output_dir, exist_ok=True)
        print(f"Extracting {object_id} from {object_path}...")

        with tempfile.TemporaryDirectory(prefix=".railings-", dir=raw_dir) as staging:
            try:
                exported = Exporter.export_object(object_path, staging)
            except SystemExit as error:
                raise ValueError(f"OpenRCT2 export terminated with code {error.code}: {object_path}") from error

            if not exported:
                raise ValueError(f"OpenRCT2 could not export {object_path}")

            offsets_path = os.path.join(staging, "sprite_offsets.json")
            with open(offsets_path, "r", encoding="utf-8") as source:
                offsets = json.load(source)

            index = 87 if support_type == "box" else 52
            if not isinstance(offsets, dict):
                raise ValueError(f"Invalid sprite offsets: {offsets_path}")

            sprite = sprite_record(offsets, index, offsets_path)
            with Image.open(os.path.join(staging, sprite["file"])) as source:
                texture = flat_platform_to_square(source, sprite["x"], sprite["y"])

            if texture.getchannel("A").getbbox() is None:
                raise ValueError(f"Platform sprite {index} for {object_id} is empty")

            with tempfile.TemporaryDirectory(prefix=".railings-", dir=output_dir) as output_staging:
                staged_texture = os.path.join(output_staging, "platform.png")
                texture.save(staged_texture)

                for entry in os.scandir(staging):
                    if entry.is_file():
                        os.replace(entry.path, os.path.join(raw_dir, entry.name))

                os.replace(staged_texture, os.path.join(output_dir, f"{output_name}.png"))

        print(f"Exported platform sprite {index} for {object_id} to {output_dir}.")
