import configuration
import json
import os
import sys
import tempfile
import zipfile

from PIL import Image
from exporter import Exporter
from exporters.object_utils import discover_objects, object_output_name, read_object_metadata, sprite_record
from square import flat_path_to_square


class Paths:
    INVISIBLE_IDS = frozenset((
        "openrct2.footpath_surface.invisible",
        "openrct2.footpath_surface.queue_invisible",
    ))

    @staticmethod
    def export_all():
        try:
            object_root, object_paths = discover_objects("footpath_surface")
            if not object_paths:
                raise ValueError(f"No footpath surface objects found under {object_root}")
        except (OSError, ValueError) as error:
            print(f" [!] Could not discover path objects: {error}", file=sys.stderr)
            return False

        success = True
        seen_ids = set()
        for object_path in object_paths:
            try:
                metadata = read_object_metadata(object_path)
                object_id = metadata.get("id")
                if metadata.get("objectType") != "footpath_surface":
                    raise ValueError(f"Invalid footpath surface metadata: {object_path}")

                output_name = object_output_name(object_id, "footpath_surface")
                if object_id in Paths.INVISIBLE_IDS:
                    continue

                output_key = os.path.normcase(output_name)

                if output_key in seen_ids:
                    raise ValueError(f"Duplicate path output directory for object ID: {object_id}")

                seen_ids.add(output_key)
                properties = metadata.get("properties", {})

                if not isinstance(properties, dict) or type(properties.get("isQueue", False)) is not bool:
                    raise ValueError(f"Invalid path properties: {object_path}")

                Paths.export(object_id, object_path, properties.get("isQueue", False), output_name)
            except (OSError, ValueError, KeyError, zipfile.BadZipFile) as error:
                print(f" [!] Path export failed for {object_path}: {error}", file=sys.stderr)
                success = False

        return success

    @staticmethod
    def export(object_id, object_path, is_queue, output_name):
        raw_dir = os.path.join(configuration.RAW_DIR, "footpath_surface", output_name)
        output_dir = os.path.join(configuration.OUTPUT_DIR, "footpath_surface", output_name)
        os.makedirs(raw_dir, exist_ok=True)

        print(f"Extracting {object_id} from {object_path}...")

        try:
            exported = Exporter.export_object(object_path, raw_dir)
        except SystemExit as error:
            raise ValueError(f"OpenRCT2 export terminated with code {error.code}: {object_path}") from error
        if not exported:
            raise ValueError(f"OpenRCT2 could not export {object_path}")

        Paths.export_flat_textures(object_id, raw_dir, output_dir, is_queue)

    @staticmethod
    def export_flat_textures(object_id, raw_dir, output_dir, is_queue):
        offsets_path = os.path.join(raw_dir, "sprite_offsets.json")

        with open(offsets_path, "r", encoding="utf-8") as source:
            offsets = json.load(source)

        expected_count = 21 if is_queue else 52

        if not isinstance(offsets, dict) or len(offsets) != expected_count:
            raise ValueError(f"Unexpected sprite layout for {object_id}: {offsets_path}")

        if is_queue:
            indices = [index for index in range(1, 17) if (index - 1).bit_count() <= 2]
        else:
            indices = [*range(1, 17), *range(21, 52)]

        os.makedirs(output_dir, exist_ok=True)

        with tempfile.TemporaryDirectory(prefix=".path-", dir=output_dir) as staging:
            filenames = []

            for index in indices:
                sprite = sprite_record(offsets, index, offsets_path)
                output_name = f"{index:02}.png"

                with Image.open(os.path.join(raw_dir, sprite["file"])) as source:
                    image = flat_path_to_square(source, sprite["x"], sprite["y"])

                image.save(os.path.join(staging, output_name))
                filenames.append(output_name)

            for filename in filenames:
                os.replace(os.path.join(staging, filename), os.path.join(output_dir, filename))

        print(f"Exported {len(filenames)} square textures for {object_id} to {output_dir}.")
