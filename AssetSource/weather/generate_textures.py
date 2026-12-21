#!/usr/bin/env python3
"""Generate seamless packed rain normals/opacity and a snow alpha mask."""

from __future__ import annotations

import math
import random
import struct
import zlib
from pathlib import Path

SIZE = 512
OUT = Path(__file__).resolve().parents[2] / "RCT3DViewer" / "Assets" / "Weather"


def set_max(mask: bytearray, x: int, y: int, value: int) -> None:
    index = (y % SIZE) * SIZE + (x % SIZE)
    if value > mask[index]:
        mask[index] = value


def draw_rain(seed: int) -> bytearray:
    rng = random.Random(seed)
    mask = bytearray(SIZE * SIZE)
    for _ in range(1150):
        x = rng.randrange(SIZE)
        y = rng.randrange(SIZE)
        length = rng.randrange(12, 72)
        width = rng.choices((0, 1, 2), (70, 27, 3))[0]
        opacity = rng.randrange(95, 231)
        for step in range(length):
            fade = min(1.0, step / 3.0, (length - 1 - step) / 5.0)
            if fade <= 0:
                continue
            for dx in range(-width, width + 1):
                radial = 1.0 if width == 0 else max(0.0, 1.0 - abs(dx) / (width + 1))
                set_max(mask, x + dx, y + step, int(opacity * fade * radial))
    return mask


def draw_snow(seed: int) -> bytearray:
    rng = random.Random(seed)
    mask = bytearray(SIZE * SIZE)
    for _ in range(850):
        cx = rng.randrange(SIZE)
        cy = rng.randrange(SIZE)
        radius = rng.choices((1, 2, 3, 4), (24, 45, 25, 6))[0]
        opacity = rng.randrange(100, 241)
        for dy in range(-radius, radius + 1):
            for dx in range(-radius, radius + 1):
                distance = math.sqrt(dx * dx + dy * dy)
                if distance <= radius + 0.25:
                    coverage = max(0.0, min(1.0, radius + 0.5 - distance))
                    set_max(mask, cx + dx, cy + dy, int(opacity * coverage))
    return mask


def pack_rain(mask: bytearray) -> bytearray:
    # Periodic Gaussian smoothing keeps normal gradients continuous at repeat seams.
    height = [0.0] * (SIZE * SIZE)
    weights = (1, 2, 1)
    for y in range(SIZE):
        for x in range(SIZE):
            height[y * SIZE + x] = sum(
                mask[((y + dy) % SIZE) * SIZE + (x + dx) % SIZE]
                * weights[dx + 1] * weights[dy + 1]
                for dy in range(-1, 2) for dx in range(-1, 2)
            ) / (16.0 * 255.0)

    pixels = bytearray()
    for y in range(SIZE):
        for x in range(SIZE):
            nx = (height[y * SIZE + (x - 1) % SIZE] - height[y * SIZE + (x + 1) % SIZE]) * 3.0
            ny = (height[((y - 1) % SIZE) * SIZE + x] - height[((y + 1) % SIZE) * SIZE + x]) * 3.0
            inverse_length = 1.0 / math.sqrt(nx * nx + ny * ny + 1.0)
            pixels.extend((round((nx * inverse_length * 0.5 + 0.5) * 255),
                           round((ny * inverse_length * 0.5 + 0.5) * 255), mask[y * SIZE + x]))
    return pixels


def write_png(path: Path, pixels: bytearray, channels: int) -> None:
    if channels not in (3, 4) or len(pixels) != SIZE * SIZE * channels:
        raise ValueError("Expected a complete RGB or RGBA image.")
    raw = bytearray()
    stride = SIZE * channels
    for y in range(SIZE):
        raw.append(0)
        raw.extend(pixels[y * stride:(y + 1) * stride])
    def chunk(tag: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 2 if channels == 3 else 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 9))
    png += chunk(b"IEND", b"")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(png)


def main() -> None:
    write_png(OUT / "rain.png", pack_rain(draw_rain(132904)), 3)
    snow = bytearray()
    for opacity in draw_snow(610203):
        snow.extend((255, 255, 255, opacity))
    write_png(OUT / "snow.png", snow, 4)
    print(f"Generated rain.png and snow.png in {OUT}")


if __name__ == "__main__":
    main()
