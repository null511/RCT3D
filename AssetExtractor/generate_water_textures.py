#!/usr/bin/env python3
"""Generate a deterministic seamless, linear-data water normal texture."""

import math
import random
from pathlib import Path

from generate_weather_textures import SIZE, write_png

OUT = Path(__file__).resolve().parents[1] / "RCT3DViewer" / "Assets" / "Water"


def generate_normals() -> bytearray:
    rng = random.Random(730219)
    slopes_x = [0.0] * (SIZE * SIZE)
    slopes_y = [0.0] * (SIZE * SIZE)
    for mode in range(96):
        band = mode % 3
        limit = (4, 12, 36)[band]
        kx = rng.randrange(-limit, limit + 1)
        ky = rng.randrange(1, limit + 1)
        frequency = math.hypot(kx, ky)
        amplitude = (0.055, 0.036, 0.022)[band] / frequency
        phase = rng.random() * math.tau
        # Integer frequencies and periodic derivatives make every mip repeatable.
        sin_x = [math.sin(math.tau * kx * x / SIZE) for x in range(SIZE)]
        cos_x = [math.cos(math.tau * kx * x / SIZE) for x in range(SIZE)]
        sin_y = [math.sin(math.tau * ky * y / SIZE + phase) for y in range(SIZE)]
        cos_y = [math.cos(math.tau * ky * y / SIZE + phase) for y in range(SIZE)]
        for y in range(SIZE):
            for x in range(SIZE):
                gradient = amplitude * (cos_x[x] * cos_y[y] - sin_x[x] * sin_y[y])
                index = y * SIZE + x
                slopes_x[index] += kx * gradient
                slopes_y[index] += ky * gradient

    pixels = bytearray()
    for nx, ny in zip(slopes_x, slopes_y):
        inverse_length = 1.0 / math.sqrt(nx * nx + ny * ny + 1.0)
        pixels.extend(round((component * inverse_length * 0.5 + 0.5) * 255)
                      for component in (-nx, -ny, 1.0))
    return pixels


if __name__ == "__main__":
    write_png(OUT / "normal.png", generate_normals(), 3)
    print(f"Generated normal.png in {OUT}")
