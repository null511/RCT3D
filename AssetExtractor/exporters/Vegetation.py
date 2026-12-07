import configuration
import json
import os
import re

from exporter import Exporter
from PIL import Image


class Vegetation:
    SOURCE_GAMES = ("rct2", "rct2ww", "rct2tt")
    OBJECT_TYPES = ("scenery_small", "scenery_large")
    VEGETATION_CURSORS = {"CURSOR_TREE_DOWN", "CURSOR_FLOWER_DOWN"}
    DAT_PATTERN = re.compile(r"\$RCT2:OBJDATA/([^[]+)", re.IGNORECASE)

    @staticmethod
    def run():
        # Extract game sprites
        print("Extracting sprites...")

        if not os.path.exists(configuration.RAW_DIR):
            os.makedirs(configuration.RAW_DIR)

        if not Vegetation.extract():
            return False

        print("\nExtraction complete.")
        print("\nProcessing sprites...")

        success = Vegetation.process()

        print("\nProcessing complete!")
        return success

    @staticmethod
    def find_objects():
        object_dir = os.path.join(os.path.dirname(configuration.OPENRCT2_BIN), "data", "object")
        vegetation_objects = []

        for source_game in Vegetation.SOURCE_GAMES:
            source_dir = os.path.join(object_dir, source_game)
            if not os.path.isdir(source_dir):
                print(f" [!] Built-in {source_game} object catalog not found: {source_dir}")
                continue

            for root, dirs, files in os.walk(source_dir):
                dirs.sort()
                for filename in sorted(files):
                    if not filename.lower().endswith(".json"):
                        continue

                    metadata_path = os.path.join(root, filename)
                    try:
                        with open(metadata_path, "r", encoding="utf-8") as metadata_file:
                            metadata = json.load(metadata_file)
                    except (OSError, json.JSONDecodeError) as error:
                        print(f" [!] Could not read object metadata {metadata_path}: {error}")
                        continue

                    source_games = metadata.get("sourceGame", [])
                    if isinstance(source_games, str):
                        source_games = (source_games,)

                    properties = metadata.get("properties", {})
                    if (
                        source_game not in source_games
                        or metadata.get("objectType") not in Vegetation.OBJECT_TYPES
                        or not (
                            properties.get("isTree") is True
                            or properties.get("cursor") in Vegetation.VEGETATION_CURSORS
                        )
                    ):
                        continue

                    object_id = metadata.get("id")
                    object_type = metadata["objectType"]
                    if not isinstance(object_id, str):
                        print(f" [!] Invalid vegetation object ID in {metadata_path}: {object_id}")
                        continue
                    parts = object_id.split(".", 2)
                    if (len(parts) != 3 or parts[1] != object_type
                            or not re.fullmatch(r"[A-Za-z0-9_-]+", parts[0])
                            or not re.fullmatch(r"[A-Za-z0-9._-]+", parts[2])):
                        print(f" [!] Invalid vegetation object ID in {metadata_path}: {object_id}")
                        continue

                    dat_files = []
                    for image_reference in metadata.get("images", []):
                        if not isinstance(image_reference, str):
                            continue

                        match = Vegetation.DAT_PATTERN.search(image_reference)
                        if match:
                            dat_name = os.path.basename(match.group(1))
                            if dat_name not in dat_files:
                                dat_files.append(dat_name)

                    vegetation_objects.append((source_game, metadata, dat_files))

        return sorted(vegetation_objects, key=lambda item: (item[0], item[1].get("objectType", ""), item[1].get("id", "")))

    @staticmethod
    def extract():
        vegetation_objects = Vegetation.find_objects()
        object_data_dir = os.path.join(configuration.GAME_PATH, "ObjData")
        exported_count = 0
        failed_count = 0
        skipped_count = 0

        if not vegetation_objects:
            print(" [!] No built-in RCT2 tree or shrub scenery objects were found in the OpenRCT2 object catalogs.")

        for source_game, metadata, dat_files in vegetation_objects:
            object_id = metadata["id"]
            edition, object_type, name = object_id.split(".", 2)
            output_name = f"{edition}.{name}"
            if not dat_files:
                print(f" [!] No RCT2 DAT image reference found for {object_id}")
                skipped_count += 1
                continue

            for dat_name in dat_files:
                object_path = os.path.join(object_data_dir, dat_name)
                dat_output_dir = os.path.join(configuration.RAW_DIR, object_type, output_name, os.path.splitext(dat_name)[0])
                if not os.path.isfile(object_path):
                    print(f" [!] Missing DAT file for {object_id}: {object_path}")
                    failed_count += 1
                    continue

                os.makedirs(dat_output_dir, exist_ok=True)
                print(f" Extracting {source_game} vegetation {object_id} from {dat_name}...")
                if not Exporter.export_object(object_path, dat_output_dir):
                    print(f" [!] Sprite export failed for {object_id}: {object_path}")
                    failed_count += 1
                else:
                    exported_count += 1

        print(
            f"Vegetation sprite extraction: {len(vegetation_objects)} tree/shrub objects found, "
            f"{exported_count} DAT files exported, {failed_count} failed, {skipped_count} skipped."
        )
        return exported_count > 0 and failed_count == 0

    @staticmethod
    def _project_tile(tile, direction):
        x = tile.get("x", 0)
        y = tile.get("y", 0)
        z = tile.get("z", 0)
        if direction == 1:
            x, y = y, -x
        elif direction == 2:
            x, y = -x, -y
        elif direction == 3:
            x, y = -y, x

        screen_y = ((x + y) >> 1) - z
        return y - x, screen_y, screen_y

    @staticmethod
    def _compose_large_tree(metadata, raw_object_dir, direction):
        offsets_path = os.path.join(raw_object_dir, "sprite_offsets.json")
        try:
            with open(offsets_path, "r", encoding="utf-8") as offsets_file:
                sprite_offsets = json.load(offsets_file)
        except (OSError, json.JSONDecodeError) as error:
            print(f" [!] Could not read sprite offsets for {metadata.get('id')}: {error}")
            return None

        tiles = metadata.get("properties", {}).get("tiles", [])
        fragments = []
        for sequence, tile in enumerate(tiles):
            image_index = 4 + (sequence << 2) + direction
            sprite_info = sprite_offsets.get(str(image_index))
            if not isinstance(sprite_info, dict):
                print(f" [!] Missing sprite offset for {metadata.get('id')} image {image_index}")
                return None

            try:
                sprite_path = os.path.join(raw_object_dir, sprite_info["file"])
                with Image.open(sprite_path) as source:
                    sprite = source.convert("RGBA")
            except (OSError, KeyError) as error:
                print(f" [!] Could not open sprite for {metadata.get('id')} image {image_index}: {error}")
                return None

            screen_x, screen_y, depth = Vegetation._project_tile(tile, direction)
            origin_x = screen_x + sprite_info["x"]
            origin_y = screen_y + sprite_info["y"]
            fragments.append((depth, sequence, origin_x, origin_y, sprite))

        if not fragments:
            print(f" [!] No tile sprites found for {metadata.get('id')}")
            return None

        left = min(fragment[2] for fragment in fragments)
        top = min(fragment[3] for fragment in fragments)
        right = max(fragment[2] + fragment[4].width for fragment in fragments)
        bottom = max(fragment[3] + fragment[4].height for fragment in fragments)
        composite = Image.new("RGBA", (right - left, bottom - top), (0, 0, 0, 0))

        for _, _, x, y, sprite in sorted(fragments, key=lambda fragment: (fragment[0], fragment[1])):
            composite.alpha_composite(sprite, (x - left, y - top))

        return composite, left, top

    @staticmethod
    def _compose_direction_atlas(north, west, background=(0, 0, 0, 0)):
        sprites = (north, west)
        half_width = max(max(-x, x + image.width) for image, x, _ in sprites)
        top = min(0, *(y for _, _, y in sprites))
        bottom = max(0, *(y + image.height for image, _, y in sprites))
        cell_width = 2 * half_width
        cell_height = bottom - top
        positions = [(index * cell_width + half_width + x, y - top)
                     for index, (_, x, y) in enumerate(sprites)]
        atlas = Image.new("RGBA", (cell_width * 2, cell_height), background)
        for (image, _, _), position in zip(sprites, positions):
            atlas.alpha_composite(image, position)
        return atlas, -top, positions

    @staticmethod
    def _write_companion_atlases(output_dir, output_name, north_size, west_size, atlas_size, positions):
        for suffix, fallback in (("_n", (128, 128, 255, 255)), ("_s", (255, 0, 0, 0))):
            companions = []
            has_companion = False
            for direction_name, expected_size in (("north", north_size), ("west", west_size)):
                source_path = os.path.join(output_dir, f"{output_name}-{direction_name}{suffix}.png")
                if os.path.isfile(source_path):
                    has_companion = True
                    try:
                        with Image.open(source_path) as source:
                            companion = source.convert("RGBA")
                    except OSError as error:
                        print(f" [!] Could not open vegetation {suffix} companion {source_path}: {error}")
                        companion = Image.new("RGBA", expected_size, fallback)

                    if companion.size != expected_size:
                        print(f" [!] Vegetation {suffix} companion {source_path} is {companion.width}x{companion.height}, expected {expected_size[0]}x{expected_size[1]}.")
                        companion = Image.new("RGBA", expected_size, fallback)
                else:
                    companion = Image.new("RGBA", expected_size, fallback)

                companions.append(companion)

            output_path = os.path.join(output_dir, f"{output_name}{suffix}.png")
            if not has_companion:
                if os.path.isfile(output_path):
                    os.remove(output_path)
                continue

            try:
                atlas = Image.new("RGBA", atlas_size, fallback)
                for companion, position in zip(companions, positions):
                    atlas.alpha_composite(companion, position)
                atlas.save(output_path)
            except OSError as error:
                print(f" [!] Could not save vegetation {suffix} atlas for {output_name}: {error}")

    @staticmethod
    def _write_atlas(output_dir, output_name, north, west):
        atlas, ground_anchor_y, positions = Vegetation._compose_direction_atlas(north, west)
        atlas.save(os.path.join(output_dir, f"{output_name}.png"))
        with open(os.path.join(output_dir, f"{output_name}.json"), "w", encoding="utf-8") as metadata_file:
            json.dump({"panelWidth": atlas.width // 2, "panelHeight": atlas.height,
                       "groundAnchorY": ground_anchor_y}, metadata_file, indent=2)
        Vegetation._write_companion_atlases(output_dir, output_name, north[0].size, west[0].size,
                                           atlas.size, positions)

    @staticmethod
    def process():
        vegetation_objects = Vegetation.find_objects()
        small_composed = 0
        large_composed = 0
        failed_count = 0
        skipped_count = 0

        for _, metadata, dat_files in vegetation_objects:
            object_id = metadata["id"]
            edition, object_type, name = object_id.split(".", 2)
            object_name = f"{edition}.{name}"
            if not dat_files:
                print(f" [!] No extracted DAT sources found for {object_id}")
                skipped_count += 1
                continue

            output_dir = os.path.join(configuration.OUTPUT_DIR, object_type)
            os.makedirs(output_dir, exist_ok=True)
            for dat_name in dat_files:
                dat_stem = os.path.splitext(dat_name)[0]
                raw_object_dir = os.path.join(configuration.RAW_DIR, object_type, object_name, dat_stem)
                output_name = object_name
                if len(dat_files) > 1:
                    output_name = f"{output_name}-{dat_stem}"

                if object_type == "scenery_small":
                    try:
                        with open(os.path.join(raw_object_dir, "sprite_offsets.json"), "r", encoding="utf-8") as offsets_file:
                            offsets = json.load(offsets_file)
                        sprites = []
                        for direction in (1, 0):
                            info = offsets[str(direction)]
                            if (not isinstance(info, dict) or not isinstance(info.get("file"), str)
                                    or type(info.get("x")) is not int or type(info.get("y")) is not int):
                                raise ValueError(f"Invalid sprite offset for direction {direction}")
                            with Image.open(os.path.join(raw_object_dir, info["file"])) as source:
                                sprites.append((source.convert("RGBA"), info["x"], info["y"]))
                        Vegetation._write_atlas(output_dir, output_name, *sprites)
                    except (OSError, ValueError, KeyError, TypeError) as error:
                        print(f" [!] Could not compose vegetation atlas for {object_id}: {error}")
                        failed_count += 1
                        continue

                    small_composed += 1
                    continue

                if object_type != "scenery_large":
                    skipped_count += 1
                    continue

                direction_sprites = []
                for direction in (1, 0):
                    composite = Vegetation._compose_large_tree(metadata, raw_object_dir, direction)
                    if composite is None:
                        failed_count += 1
                    direction_sprites.append(composite)

                if any(sprite is None for sprite in direction_sprites):
                    continue

                north, west = direction_sprites
                try:
                    Vegetation._write_atlas(output_dir, output_name, north, west)
                except OSError as error:
                    print(f" [!] Could not save vegetation atlas for {object_id}: {error}")
                    failed_count += 1
                    continue

                large_composed += 1

        print(
            f"Vegetation image output: {small_composed} small-tree/shrub atlases composed, "
            f"{large_composed} large-tree/shrub atlases composed, {failed_count} failed, {skipped_count} skipped."
        )
        return small_composed + large_composed > 0 and failed_count == 0
