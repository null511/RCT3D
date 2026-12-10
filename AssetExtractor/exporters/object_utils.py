import configuration
import json
import os
import zipfile


def discover_objects(object_type):
    object_root = os.path.join(os.path.dirname(configuration.OPENRCT2_BIN), "data", "object")

    object_paths = []
    for group in sorted(os.scandir(object_root), key=lambda entry: entry.name):
        if not group.is_dir():
            continue

        object_dir = os.path.join(group.path, object_type)
        if os.path.isdir(object_dir):
            object_paths.extend(
                entry.path for entry in sorted(os.scandir(object_dir), key=lambda entry: entry.name)
                if entry.is_file() and entry.name.lower().endswith((".parkobj", ".json"))
            )

    return object_root, object_paths


def read_object_metadata(object_path):
    if object_path.lower().endswith(".parkobj"):
        with zipfile.ZipFile(object_path) as archive, archive.open("object.json") as source:
            metadata = json.load(source)
    else:
        with open(object_path, "r", encoding="utf-8") as source:
            metadata = json.load(source)

    if not isinstance(metadata, dict):
        raise ValueError(f"Invalid object metadata: {object_path}")

    return metadata


def is_vegetation(properties):
    if not isinstance(properties, dict):
        raise ValueError("Invalid object properties")
    return (properties.get("isTree") is True
            or properties.get("cursor") in ("CURSOR_TREE_DOWN", "CURSOR_FLOWER_DOWN"))


def object_output_name(object_id, object_type):
    if (not isinstance(object_id, str) or not object_id or object_id in (".", "..")
            or os.path.basename(object_id) != object_id):
        raise ValueError(f"Invalid {object_type} object ID: {object_id}")

    parts = object_id.split(".", 2)
    if len(parts) != 3 or not parts[0] or parts[1] != object_type or not parts[2]:
        raise ValueError(f"Invalid {object_type} object ID: {object_id}")

    return f"{parts[0]}.{parts[2]}"


def sprite_record(offsets, index, context):
    sprite = offsets.get(str(index))
    if not isinstance(sprite, dict):
        raise ValueError(f"Missing sprite {index} in {context}")

    filename = sprite.get("file")
    if (not isinstance(filename, str) or not filename or os.path.basename(filename) != filename
            or type(sprite.get("x")) is not int or type(sprite.get("y")) is not int):
        raise ValueError(f"Invalid sprite {index} in {context}")

    return sprite
