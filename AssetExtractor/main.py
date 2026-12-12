import argparse
import configuration
import os
import sys

from exporters.PathRailings import PathRailings
from exporters.Paths import Paths
from exporters.RideStations import RideStations
from exporters.Terrain import Terrain
from exporters.Vegetation import Vegetation
from exporters.BaseBlocks import BaseBlocks
from exporters.Scenery import Scenery
from exporters.Vehicles import Vehicles
from exporters.WallSprites import WallSprites
from exporters.Walls import Walls
from exporters.Water import Water
from exporters.UiSprites import export_ui
from exporter import Exporter


def extract_all():
    # Extract game sprites
    print("Extracting sprites...")

    if not os.path.exists(configuration.RAW_DIR):
        os.makedirs(configuration.RAW_DIR)

    extract_g1()

    print("\nExtraction complete.")

def extract_g1():
    GAME_G1_PATH = os.path.join(configuration.GAME_PATH, "Data", "g1.dat")
    RAW_DIR_G1 = os.path.join(configuration.RAW_DIR, "g1")

    start_index = 0
    end_index = 35000

    print(f"\nExtracting sprites from {GAME_G1_PATH} across indices {start_index} to {end_index}...")

    if not os.path.exists(RAW_DIR_G1):
        os.makedirs(RAW_DIR_G1)

    for idx in range(start_index, end_index + 1):
        raw_png = os.path.join(RAW_DIR_G1, f"sprite_{idx}.png")

        if not os.path.exists(raw_png):
            Exporter.export_index(GAME_G1_PATH, idx, raw_png)
        
def main():
    parser = argparse.ArgumentParser(description="Extract and process game sprites.")
    exports = parser.add_mutually_exclusive_group()

    exports.add_argument(
        "--extract-all",
        help="Extract all assets",
    )

    exports.add_argument(
        "--export-terrain",
        action="store_true",
        help="Export terrain surfaces",
    )

    exports.add_argument(
        "--export-terrain-sides",
        action="store_true",
        help="Export terrain sides",
    )

    exports.add_argument(
        "--export-water",
        action="store_true",
        help="Export square indexed water sprite references.",
    )

    exports.add_argument(
        "--export-paths",
        action="store_true",
        help="Export raw and square footpath surface sprites.",
    )

    exports.add_argument(
        "--export-path-railings",
        action="store_true",
        help="Export footpath railing sprites and square platform references.",
    )

    exports.add_argument(
        "--export-vegetation",
        help="Export vegetation",
    )

    exports.add_argument(
        "--export-base-blocks",
        action="store_true",
        help="Export built-in base-block scenery sprites and metadata to RAW_DIR for inspection.",
    )

    exports.add_argument(
        "--export-scenery",
        action="store_true",
        help="Extract non-vegetation small and large scenery and export first-sprite references.",
    )

    exports.add_argument(
        "--export-wall-sprites",
        action="store_true",
        help="Export all original RCT2 Brick Wall sprites for review.",
    )

    exports.add_argument(
        "--export-walls",
        action="store_true",
        help="Export one square reference and recolour mask per installed wall object.",
    )

    exports.add_argument(
        "--export-vehicle", metavar="OBJECT_PATH",
        help="Export the four primary flat-track views for every car in a ride object.",
    )

    exports.add_argument(
        "--export-station", choices=("plain",),
        help="Export plain ride entrance and exit sprite layers.",
    )

    exports.add_argument("--export-ui", action="store_true", help="Export the park UI sprite atlas.")
    parser.add_argument("--ui-openrct2", help="OpenRCT2 executable used for sprite export.")
    parser.add_argument("--ui-g1", help="RCT2 Data\\g1.dat.")
    parser.add_argument("--ui-g2", help="OpenRCT2 data\\g2.dat.")
    parser.add_argument("--ui-output", help="Destination directory for the UI atlas.")
    parser.add_argument(
        "--vehicle-metadata", metavar="METADATA_PATH",
        help="Ride object JSON metadata when the vehicle source is not a .parkobj file.",
    )

    args = parser.parse_args()

    if args.vehicle_metadata and not args.export_vehicle:
        parser.error("--vehicle-metadata requires --export-vehicle")
    ui_args = (args.ui_openrct2, args.ui_g1, args.ui_g2, args.ui_output)
    if args.export_ui:
        if not all(ui_args):
            parser.error("--export-ui requires --ui-openrct2, --ui-g1, --ui-g2 and --ui-output")
        return 0 if export_ui(*ui_args) else 1
    if any(ui_args):
        parser.error("--ui-* arguments require --export-ui")

    if args.extract_all:
        return 0 if extract_all() else 1

    if args.export_terrain_sides:
        return 0 if Terrain.export_all_sides() else 1

    if args.export_terrain:
        return 0 if Terrain.export_all() else 1

    if args.export_water:
        return 0 if Water.export() else 1

    if args.export_paths:
        return 0 if Paths.export_all() else 1

    if args.export_path_railings:
        return 0 if PathRailings.export_all() else 1

    if args.export_vegetation:
        return 0 if Vegetation.run() else 1

    if args.export_base_blocks:
        return 0 if BaseBlocks.export_raw() else 1

    if args.export_scenery:
        return 0 if Scenery.export_all() else 1

    if args.export_wall_sprites:
        return 0 if WallSprites.export_brick_wall() else 1

    if args.export_walls:
        return 0 if Walls.export_all() else 1

    if args.export_vehicle:
        return 0 if Vehicles.export_vehicle(args.export_vehicle, args.vehicle_metadata) else 1

    if args.export_station == "plain":
        return 0 if RideStations.export_plain() else 1

    print("\nHello World!")
    return 0


if __name__ == "__main__":
    sys.exit(main())
