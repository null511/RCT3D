import configuration
import json
import os
import re
import struct
import sys
import tempfile
import zipfile

from PIL import Image
from exporter import Exporter
from exporters.object_utils import discover_objects, object_output_name, read_object_metadata, sprite_record
from exporters.Terrain import Terrain


class Walls:
    DAT_REFERENCE = re.compile(r"\$RCT2:OBJDATA/([^/\\\[\]]+)\[(\d+)(?:\.\.(\d+))?\]", re.IGNORECASE)
    LGX_REFERENCE = re.compile(r"\$LGX:([^/\\\[\]]+)\[(\d+)(?:\.\.(\d+))?\]", re.IGNORECASE)
    CSG_REFERENCE = re.compile(r"\$CSG\[(\d+)(?:\.\.(\d+))?\]", re.IGNORECASE)

    @staticmethod
    def export_all():
        try:
            object_root, object_paths = discover_objects("scenery_wall")
            if not object_paths:
                raise ValueError(f"No wall objects found under {object_root}")
            output_dir = os.path.join(configuration.OUTPUT_DIR, "scenery_wall")
            os.makedirs(output_dir, exist_ok=True)
        except (OSError, ValueError) as error:
            print(f" [!] Could not prepare wall export: {error}", file=sys.stderr)
            return False

        objects = []
        owners = {}
        failed = 0
        for object_path in object_paths:
            try:
                metadata = read_object_metadata(object_path)
                if metadata.get("objectType") != "scenery_wall":
                    raise ValueError("Not a scenery_wall object")
                object_id = metadata.get("id")
                name = object_output_name(object_id, "scenery_wall")
                if not re.fullmatch(r"[A-Za-z0-9_-]+\.[A-Za-z0-9._-]+", name):
                    raise ValueError(f"Invalid wall output name: {name}")
                properties = metadata.get("properties", {})
                if not isinstance(properties, dict):
                    raise ValueError("Invalid wall properties")
                objects.append((object_path, object_id, name, metadata))
                for filename in (f"{name}.png", f"{name}-mask.png"):
                    owners.setdefault(os.path.normcase(filename), []).append(object_path)
            except (OSError, ValueError, KeyError, zipfile.BadZipFile) as error:
                print(f" [!] Wall metadata failed for {object_path}: {error}", file=sys.stderr)
                failed += 1

        exported = 0
        with tempfile.TemporaryDirectory(prefix=".walls-", dir=output_dir) as staging:
            csg_path = os.path.join(staging, "csg.dat")
            for object_path, object_id, name, metadata in objects:
                try:
                    if any(len(owners[os.path.normcase(filename)]) != 1
                           for filename in (f"{name}.png", f"{name}-mask.png")):
                        raise ValueError(f"Duplicate wall output name: {name}")
                    with tempfile.TemporaryDirectory(prefix=".object-", dir=staging) as work:
                        image_path, x_offset = Walls.extract_first_image(object_path, metadata, work, csg_path)
                        with Image.open(image_path) as source:
                            colour, mask = Walls.square_sprite(source, x_offset, metadata.get("properties", {}))
                        colour_path = os.path.join(work, "colour.png")
                        mask_path = os.path.join(work, "mask.png")
                        colour.save(colour_path)
                        mask.save(mask_path)
                        os.replace(colour_path, os.path.join(output_dir, f"{name}.png"))
                        os.replace(mask_path, os.path.join(output_dir, f"{name}-mask.png"))
                    print(f"Exported {object_id} index 0.")
                    exported += 1
                except (OSError, ValueError, KeyError, RuntimeError, zipfile.BadZipFile, struct.error) as error:
                    print(f" [!] Wall export failed for {object_id}: {error}", file=sys.stderr)
                    failed += 1

        print(f"Wall export: {exported} succeeded, {failed} failed.")
        return failed == 0

    @staticmethod
    def extract_first_image(object_path, metadata, work, csg_path):
        images = metadata.get("images")
        if not isinstance(images, list) or not images or not isinstance(images[0], str):
            raise ValueError("Unsupported or missing first image reference")
        reference = images[0]
        match = Walls.DAT_REFERENCE.fullmatch(reference)
        if match:
            dat_name, start, end = match.groups()
            start, end = int(start), int(end or start)
            if start > end:
                raise ValueError(f"Invalid image range: {reference}")
            dat_path = os.path.join(configuration.GAME_PATH, "ObjData", dat_name)
            if not os.path.isfile(dat_path):
                raise FileNotFoundError(f"Missing referenced DAT: {dat_path}")
            try:
                exported = Exporter.export_object(dat_path, work)
            except SystemExit as error:
                raise ValueError(f"OpenRCT2 export terminated with code {error.code}") from error
            if not exported:
                raise ValueError(f"Could not export referenced DAT: {dat_path}")
            with open(os.path.join(work, "sprite_offsets.json"), encoding="utf-8") as source:
                offsets = json.load(source)
            if not isinstance(offsets, dict):
                raise ValueError(f"Invalid offsets for {dat_path}")
            sprite = sprite_record(offsets, start, dat_path)
            return os.path.join(work, sprite["file"]), sprite["x"]

        match = Walls.LGX_REFERENCE.fullmatch(reference)
        if match:
            archive_name, start, end = match.groups()
            start, end = int(start), int(end or start)
            if start > end or not object_path.lower().endswith(".parkobj"):
                raise ValueError(f"Unsupported image archive reference: {reference}")
            sprite_file = os.path.join(work, "images.dat")
            with zipfile.ZipFile(object_path) as archive, archive.open(archive_name) as source, open(sprite_file, "wb") as target:
                target.write(source.read())
            return Walls.export_packed_sprite(sprite_file, start, work)

        match = Walls.CSG_REFERENCE.fullmatch(reference)
        if match:
            start, end = match.groups()
            start, end = int(start), int(end or start)
            if start > end:
                raise ValueError(f"Invalid image range: {reference}")
            if not os.path.isfile(csg_path):
                index_path, data_path = Terrain.rct1_csg_paths()
                combined_path = os.path.join(work, "csg.dat")
                Terrain.run_sprite_command("combine", index_path, data_path, combined_path)
                os.replace(combined_path, csg_path)
            return Walls.export_packed_sprite(csg_path, start, work)

        raise ValueError(f"Unsupported first image reference: {reference!r}")

    @staticmethod
    def export_packed_sprite(sprite_file, index, work):
        with open(sprite_file, "rb") as source:
            count, _ = struct.unpack("<II", source.read(8))
            if index >= count:
                raise ValueError(f"Sprite index {index} is outside {sprite_file}")
            source.seek(8 + index * 16)
            _, width, height, x_offset, _, _, _ = struct.unpack("<IhhhhHH", source.read(16))
            if width <= 0 or height <= 0:
                raise ValueError(f"Sprite index {index} is empty in {sprite_file}")
        output = os.path.join(work, "source.png")
        Terrain.run_sprite_command("export", sprite_file, index, output)
        return output, x_offset

    @staticmethod
    def tint_sprite(source, properties):
        if source.mode != "P" or source.getpalette() is None:
            raise ValueError("Sprite must have an indexed palette")
        if source.width <= 0 or source.height <= 0:
            raise ValueError("Sprite has invalid dimensions")
        flags = []
        for name in ("hasPrimaryColour", "hasSecondaryColour", "hasTertiaryColour", "hasTernaryColour"):
            value = properties.get(name, False)
            if type(value) is not bool:
                raise ValueError(f"Invalid colour flag {name}")
            flags.append(value)
        enabled = (flags[0], flags[1], flags[2] or flags[3])
        rgba = source.convert("RGBA")
        mask = Image.new("RGB", source.size)
        for y in range(source.height):
            for x in range(source.width):
                pixel = rgba.getpixel((x, y))
                if pixel[3]:
                    index = source.getpixel((x, y))
                    channels = tuple(
                        active and first <= index < first + 12
                        for active, first in zip(enabled, (243, 202, 46)))
                    mask.putpixel((x, y), tuple(255 if channel else 0 for channel in channels))
                    for channel, first in zip(channels, (243, 202, 46)):
                        if channel:
                            shade = round((index - first + 1) * 255 / 12)
                            rgba.putpixel((x, y), (shade, shade, shade, pixel[3]))
                            break
        return rgba, mask

    @staticmethod
    def square_sprite(source, x_offset, properties):
        rgba, source_mask = Walls.tint_sprite(source, properties)
        shifts = [-((x + x_offset) // 2) for x in range(source.width)]
        min_shift, max_shift = min(shifts), max(shifts)
        size = (source.width, source.height + max_shift - min_shift)
        straight = Image.new("RGBA", size)
        mask = Image.new("RGB", size)
        for x, shift in enumerate(shifts):
            for y in range(source.height):
                target_y = y - shift + max_shift
                straight.putpixel((x, target_y), rgba.getpixel((x, y)))
                mask.putpixel((x, target_y), source_mask.getpixel((x, y)))
        bounds = straight.getchannel("A").getbbox()
        if bounds is None:
            raise ValueError("Wall sprite is fully transparent")
        straight = straight.crop(bounds)
        mask = mask.crop(bounds)
        side = max(straight.width, straight.height)
        position = ((side - straight.width) // 2, (side - straight.height) // 2)
        colour_output = Image.new("RGBA", (side, side))
        mask_output = Image.new("RGB", (side, side))
        colour_output.paste(straight, position)
        mask_output.paste(mask, position)
        return colour_output, mask_output
