import json
import os
import re
import sys
import zipfile

import configuration
from exporter import Exporter
from exporters.object_utils import discover_objects, object_output_name, read_object_metadata


class BaseBlocks:
    OBJECT_IDS = (
        "rct2.scenery_small.brbase",
        "rct2.scenery_small.brbase2",
        "rct2.scenery_small.brbase3",
    )
    DAT_REFERENCE = re.compile(r"\$RCT2:OBJDATA/([^/\\\[\]]+)(?:\[\d+(?:\.\.\d+)?\])?", re.IGNORECASE)

    @staticmethod
    def export_raw():
        try:
            _, object_paths = discover_objects("scenery_small")
        except OSError as error:
            print(f" [!] Could not discover small-scenery objects: {error}", file=sys.stderr)
            return False

        paths_by_name = {}
        for path in object_paths:
            name = os.path.basename(path).lower()
            if name in {f"{object_id}.json" for object_id in BaseBlocks.OBJECT_IDS}:
                paths_by_name.setdefault(name, []).append(path)

        exported = 0
        failed = 0
        object_data_dir = os.path.join(configuration.GAME_PATH, "ObjData")
        for object_id in BaseBlocks.OBJECT_IDS:
            metadata_name = f"{object_id}.json"
            matching_paths = paths_by_name.get(metadata_name, [])
            if len(matching_paths) != 1:
                print(f" [!] Expected one metadata file for {object_id}; found {len(matching_paths)}.", file=sys.stderr)
                failed += 1
                continue

            object_path = matching_paths[0]
            try:
                metadata = read_object_metadata(object_path)
                if metadata.get("id") != object_id or metadata.get("objectType") != "scenery_small":
                    raise ValueError(f"Unexpected object identity in {object_path}")

                dat_names = []
                images = metadata.get("images")
                if not isinstance(images, list):
                    raise ValueError(f"Invalid image list for {object_id}")
                for reference in images:
                    if not isinstance(reference, str):
                        raise ValueError(f"Invalid image reference for {object_id}")
                    match = BaseBlocks.DAT_REFERENCE.fullmatch(reference)
                    if match:
                        dat_name = os.path.basename(match.group(1))
                        if dat_name not in dat_names:
                            dat_names.append(dat_name)
                if not dat_names:
                    raise ValueError(f"No legacy RCT2 DAT sources found for {object_id}")

                object_raw_dir = os.path.join(configuration.RAW_DIR, "scenery_small", object_output_name(object_id, "scenery_small"))
                metadata_path = os.path.join(object_raw_dir, "object.json")
                if os.path.isdir(object_raw_dir) and os.listdir(object_raw_dir):
                    if not os.path.isfile(metadata_path):
                        raise ValueError(f"Existing raw directory has no object metadata: {object_raw_dir}")
                    with open(metadata_path, encoding="utf-8") as metadata_file:
                        if json.load(metadata_file).get("id") != object_id:
                            raise ValueError(f"Existing raw directory belongs to another object: {object_raw_dir}")
                os.makedirs(object_raw_dir, exist_ok=True)
                with open(metadata_path, "w", encoding="utf-8") as metadata_file:
                    json.dump(metadata, metadata_file, indent=2)

                for dat_name in dat_names:
                    dat_path = os.path.join(object_data_dir, dat_name)
                    if not os.path.isfile(dat_path):
                        raise FileNotFoundError(f"Missing source DAT for {object_id}: {dat_path}")

                    dat_raw_dir = object_raw_dir
                    if len(dat_names) > 1:
                        dat_raw_dir = os.path.join(object_raw_dir, os.path.splitext(dat_name)[0])
                    os.makedirs(dat_raw_dir, exist_ok=True)
                    print(f" Extracting base-block source {object_id} from {dat_name}...")
                    if not Exporter.export_object(dat_path, dat_raw_dir):
                        raise ValueError(f"Could not export source DAT for {object_id}: {dat_path}")
                    exported += 1
            except (OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile) as error:
                print(f" [!] Base-block extraction failed for {object_id}: {error}", file=sys.stderr)
                failed += 1

        print(f"Base-block raw extraction: {exported} DAT sources exported, {failed} objects failed.")
        return exported > 0 and failed == 0
