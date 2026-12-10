import json
import os
import re
import struct
import sys
import tempfile
import zipfile

import configuration
from PIL import Image
from exporter import Exporter
from exporters.object_utils import discover_objects, is_vegetation, object_output_name, read_object_metadata, sprite_record
from exporters.Terrain import Terrain
from exporters.Walls import Walls


class Scenery:
    OBJECT_TYPES = ("scenery_small", "scenery_large")
    DAT_REFERENCE = re.compile(r"\$RCT2:OBJDATA/([^/\\\[\]]+)\[(\d+)(?:\.\.(\d+))?\]", re.IGNORECASE)
    LGX_REFERENCE = re.compile(r"\$LGX:([^/\\\[\]]+)\[(\d+)(?:\.\.(\d+))?\]", re.IGNORECASE)

    @staticmethod
    def sources(metadata):
        images = metadata.get("images")
        if not isinstance(images, list) or not images:
            raise ValueError("Missing scenery images")
        sources = {}
        first = None
        for reference in images:
            if not isinstance(reference, str):
                raise ValueError(f"Unsupported image reference: {reference!r}")
            match = Scenery.DAT_REFERENCE.fullmatch(reference)
            kind = "dat"
            if match is None:
                match = Scenery.LGX_REFERENCE.fullmatch(reference)
                kind = "lgx"
            if match is None:
                raise ValueError(f"Unsupported image reference: {reference!r}")
            name, start, end = match.groups()
            start, end = int(start), int(end or start)
            if start > end:
                raise ValueError(f"Invalid image range: {reference}")
            key = (kind, name)
            sources.setdefault(key, set()).update(range(start, end + 1))
            if first is None:
                first = (key, start)
        return sources, first

    @staticmethod
    def export_all():
        objects = []
        owners = {}
        failed = 0
        excluded = 0
        for object_type in Scenery.OBJECT_TYPES:
            try:
                root, paths = discover_objects(object_type)
                if not paths:
                    raise ValueError(f"No {object_type} objects found under {root}")
            except (OSError, ValueError) as error:
                print(f" [!] Scenery discovery failed: {error}", file=sys.stderr)
                failed += 1
                continue
            for path in paths:
                try:
                    metadata = read_object_metadata(path)
                    if metadata.get("objectType") != object_type:
                        raise ValueError(f"Expected {object_type} metadata")
                    properties = metadata.get("properties", {})
                    if is_vegetation(properties):
                        excluded += 1
                        continue
                    object_id = metadata.get("id")
                    name = object_output_name(object_id, object_type)
                    if not re.fullmatch(r"[A-Za-z0-9_-]+\.[A-Za-z0-9._-]+", name):
                        raise ValueError(f"Invalid scenery output name: {name}")
                    objects.append((path, metadata, object_type, name))
                    for filename in (f"{name}.png", f"{name}-mask.png"):
                        owners.setdefault((object_type, os.path.normcase(filename)), []).append(path)
                except (OSError, ValueError, KeyError, zipfile.BadZipFile) as error:
                    print(f" [!] Scenery metadata failed for {path}: {error}", file=sys.stderr)
                    failed += 1

        exported = 0
        for path, metadata, object_type, name in objects:
            object_id = metadata["id"]
            try:
                if any(len(owners[(object_type, os.path.normcase(filename))]) != 1
                       for filename in (f"{name}.png", f"{name}-mask.png")):
                    raise ValueError(f"Duplicate scenery output name: {name}")
                Scenery.export_object(path, metadata, object_type, name)
                print(f"Exported {object_id} index 0.", flush=True)
                exported += 1
            except (OSError, ValueError, KeyError, RuntimeError, zipfile.BadZipFile, struct.error) as error:
                print(f" [!] Scenery export failed for {object_id}: {error}", file=sys.stderr, flush=True)
                failed += 1
        print(f"Scenery export: {exported} succeeded, {failed} failed, {excluded} vegetation objects excluded.", flush=True)
        return exported > 0 and failed == 0

    @staticmethod
    def export_object(path, metadata, object_type, name):
        sources, first = Scenery.sources(metadata)
        raw_parent = os.path.join(configuration.RAW_DIR, object_type)
        raw_dir = os.path.join(raw_parent, name)
        output_dir = os.path.join(configuration.OUTPUT_DIR, object_type)
        os.makedirs(raw_parent, exist_ok=True)
        os.makedirs(output_dir, exist_ok=True)
        metadata_path = os.path.join(raw_dir, "object.json")
        if os.path.isdir(raw_dir) and os.listdir(raw_dir):
            if not os.path.isfile(metadata_path):
                raise ValueError(f"Existing raw directory has no object metadata: {raw_dir}")
            with open(metadata_path, encoding="utf-8") as source:
                if json.load(source).get("id") != metadata["id"]:
                    raise ValueError(f"Existing raw directory belongs to another object: {raw_dir}")

        source_dirs = {}
        if len(sources) > 1:
            for key in sources:
                folder = os.path.splitext(key[1])[0]
                if not re.fullmatch(r"[A-Za-z0-9_-]+", folder):
                    raise ValueError(f"Invalid source folder: {folder}")
                if os.path.normcase(folder) in (os.path.normcase(value) for value in source_dirs.values()):
                    raise ValueError(f"Duplicate source folder: {folder}")
                source_dirs[key] = folder
        else:
            source_dirs[next(iter(sources))] = ""

        with tempfile.TemporaryDirectory(prefix=".scenery-", dir=raw_parent) as work:
            for key, indices in sources.items():
                kind, source_name = key
                destination = os.path.join(work, source_dirs[key])
                os.makedirs(destination, exist_ok=True)
                if kind == "dat":
                    dat_path = os.path.join(configuration.GAME_PATH, "ObjData", source_name)
                    if not os.path.isfile(dat_path):
                        raise FileNotFoundError(f"Missing source DAT: {dat_path}")
                    try:
                        success = Exporter.export_object(dat_path, destination)
                    except SystemExit as error:
                        raise ValueError(f"OpenRCT2 export terminated with code {error.code}: {dat_path}") from error
                    if not success:
                        raise ValueError(f"Could not export source DAT: {dat_path}")
                else:
                    Scenery.extract_packed(path, source_name, indices, destination)

            first_key, first_index = first
            first_dir = os.path.join(work, source_dirs[first_key])
            offsets_path = os.path.join(first_dir, "sprite_offsets.json")
            with open(offsets_path, encoding="utf-8") as source:
                offsets = json.load(source)
            if not isinstance(offsets, dict):
                raise ValueError(f"Invalid sprite offsets: {offsets_path}")
            sprite = sprite_record(offsets, first_index, offsets_path)
            with Image.open(os.path.join(first_dir, sprite["file"])) as source:
                colour, mask = Walls.tint_sprite(source, metadata.get("properties", {}))
            with open(os.path.join(work, "object.json"), "w", encoding="utf-8") as target:
                json.dump(metadata, target, indent=2)

            with tempfile.TemporaryDirectory(prefix=".scenery-", dir=output_dir) as output_work:
                colour.save(os.path.join(output_work, "colour.png"))
                mask.save(os.path.join(output_work, "mask.png"))
                for root, _, files in os.walk(work):
                    relative = os.path.relpath(root, work)
                    target_dir = raw_dir if relative == "." else os.path.join(raw_dir, relative)
                    os.makedirs(target_dir, exist_ok=True)
                    for filename in files:
                        os.replace(os.path.join(root, filename), os.path.join(target_dir, filename))
                os.replace(os.path.join(output_work, "colour.png"), os.path.join(output_dir, f"{name}.png"))
                os.replace(os.path.join(output_work, "mask.png"), os.path.join(output_dir, f"{name}-mask.png"))

    @staticmethod
    def extract_packed(object_path, archive_name, indices, destination):
        if not object_path.lower().endswith(".parkobj"):
            raise ValueError(f"Packed image source requires a parkobj: {object_path}")
        with tempfile.TemporaryDirectory(prefix=".packed-", dir=os.path.dirname(destination)) as work:
            packed = os.path.join(work, "images.dat")
            with zipfile.ZipFile(object_path) as archive, archive.open(archive_name) as source, open(packed, "wb") as target:
                target.write(source.read())
            offsets = {}
            with open(packed, "rb") as source:
                header = source.read(8)
                if len(header) != 8:
                    raise ValueError(f"Invalid packed sprite header: {object_path}")
                count, _ = struct.unpack("<II", header)
                for index in sorted(indices):
                    if index >= count:
                        raise ValueError(f"Sprite index {index} is outside {object_path}")
                    source.seek(8 + index * 16)
                    entry = source.read(16)
                    if len(entry) != 16:
                        raise ValueError(f"Invalid packed sprite entry {index}: {object_path}")
                    _, width, height, x, y, _, _ = struct.unpack("<IhhhhHH", entry)
                    if width <= 0 or height <= 0:
                        offsets[str(index)] = None
                        continue
                    filename = f"sprite_{index}.png"
                    Terrain.run_sprite_command("export", packed, index, os.path.join(destination, filename))
                    offsets[str(index)] = {"file": filename, "x": x, "y": y}
            with open(os.path.join(destination, "sprite_offsets.json"), "w", encoding="utf-8") as target:
                json.dump(offsets, target, indent=2)
