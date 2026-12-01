import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from PIL import Image


# Indices are local to g1.dat or g2.dat in the pinned OpenRCT2 SpriteIds.h.
SPRITES = [
    ("pause", "g1", 5597), ("pause-pressed", "g1", 5598),
    ("file", "g1", 5599), ("file-pressed", "g1", 5600),
    ("view", "g1", 5621), ("view-pressed", "g1", 5621),
    ("next", "g1", 23189),
    ("sunny", "g1", 23190), ("partly-cloudy", "g1", 23191),
    ("cloudy", "g1", 23192), ("rain", "g1", 23193),
    ("heavy-rain", "g1", 23194), ("thunder", "g1", 23195),
    ("snow", "g2", 110), ("heavy-snow", "g2", 112), ("blizzard", "g2", 114),
    ("rating-low", "g1", 23197), ("rating-high", "g1", 23198),
]
CELL = 64
COLUMNS = 4


def export_ui(executable, g1, g2, output):
    try:
        sources = {"g1": Path(g1), "g2": Path(g2)}
        for path in (Path(executable), *sources.values()):
            if not path.is_file():
                raise ValueError(f"File does not exist: {path}")
        destination = Path(output)
        destination.mkdir(parents=True, exist_ok=True)
        atlas = Image.new("RGBA", (COLUMNS * CELL, ((len(SPRITES) + COLUMNS - 1) // COLUMNS) * CELL))
        metadata = {}
        with tempfile.TemporaryDirectory() as temporary:
            for i, (name, source, index) in enumerate(SPRITES):
                png = Path(temporary) / f"{name}.png"
                result = subprocess.run([executable, "sprite", "export", str(sources[source]), str(index), str(png)],
                                        capture_output=True, text=True, check=False)
                if result.returncode != 0:
                    raise ValueError(f"Could not export {name} ({source} index {index}): {result.stderr.strip()}")
                match = re.search(r'\{\s*"x"\s*:\s*(-?\d+)\s*,\s*"y"\s*:\s*(-?\d+)\s*\}', result.stdout)
                if match is None:
                    raise ValueError(f"Missing sprite offsets for {name}: {result.stdout.strip()}")
                with Image.open(png) as image:
                    if name in ("pause", "pause-pressed", "file", "file-pressed", "view", "view-pressed"):
                        if image.mode != "P" or image.getpalette() is None:
                            raise ValueError(f"Expected indexed toolbar sprite: {name}")
                        palette = image.getpalette()
                        # OpenRCT2 maps primary shades 243-254 to light blue 130-141 or dark green 142-153.
                        first_shade = 142 if name in ("view", "view-pressed") else 130
                        for shade in range(12):
                            palette[(243 + shade) * 3:(244 + shade) * 3] = palette[(first_shade + shade) * 3:(first_shade + shade + 1) * 3]
                        image.putpalette(palette)
                    sprite = image.convert("RGBA")
                if not (0 < sprite.width <= CELL and 0 < sprite.height <= CELL):
                    raise ValueError(f"Unexpected size for {name}: {sprite.size}")
                x, y = (i % COLUMNS) * CELL, (i // COLUMNS) * CELL
                atlas.paste(sprite, (x, y))
                metadata[name] = {"x": x, "y": y, "width": sprite.width, "height": sprite.height,
                                  "offsetX": int(match.group(1)), "offsetY": int(match.group(2))}
        atlas.save(destination / "ui-sprites.png")
        (destination / "ui-sprites.json").write_text(json.dumps({"version": 1, "sprites": metadata}, indent=2), encoding="utf-8")
        print(f"UI sprites written to {destination}")
        return True
    except (OSError, ValueError) as error:
        print(f"UI sprite extraction failed: {error}", file=sys.stderr)
        return False
