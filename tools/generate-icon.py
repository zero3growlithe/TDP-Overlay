#!/usr/bin/env python3
"""Builds Assets/app.ico for TDP Overlay.

Every size is drawn natively at 8x and downsampled, then the ICO container is assembled by
hand (ICONDIR + 16-byte entries + PNG payloads) so each entry keeps its own quality.

Usage: python3 tools/generate-icon.py
"""
import os
import struct

from PIL import Image, ImageDraw

SIZES = [16, 24, 32, 48, 64, 128, 256]
SCALE = 8

BACKGROUND = (20, 24, 33, 255)
BORDER = (76, 154, 255, 255)
BOLT = (46, 204, 113, 255)
BOLT_EDGE = (255, 255, 255, 90)

BOLT_POINTS = [
    (0.600, 0.070),
    (0.270, 0.560),
    (0.470, 0.560),
    (0.380, 0.930),
    (0.730, 0.410),
    (0.530, 0.410),
]


def render(size):
    canvas = size * SCALE
    image = Image.new("RGBA", (canvas, canvas), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)

    margin = canvas * 0.045
    radius = canvas * 0.22
    draw.rounded_rectangle(
        [margin, margin, canvas - margin, canvas - margin],
        radius=radius,
        fill=BACKGROUND,
        outline=BORDER,
        width=max(1, int(round(canvas * 0.055))),
    )

    points = [(x * canvas, y * canvas) for x, y in BOLT_POINTS]
    draw.polygon(points, fill=BOLT, outline=BOLT_EDGE)

    return image.resize((size, size), Image.Resampling.LANCZOS)


def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    output = os.path.join(root, "Assets", "app.ico")
    os.makedirs(os.path.dirname(output), exist_ok=True)

    payloads = []
    for size in SIZES:
        image = render(size)
        buffer = os.path.join(root, "tools", "_icon_%d.png" % size)
        image.save(buffer, format="PNG")
        with open(buffer, "rb") as handle:
            payloads.append((size, handle.read()))
        os.remove(buffer)

    header = struct.pack("<HHH", 0, 1, len(payloads))
    offset = len(header) + 16 * len(payloads)
    entries = b""
    body = b""
    for size, data in payloads:
        dimension = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", dimension, dimension, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
        body += data

    with open(output, "wb") as handle:
        handle.write(header + entries + body)
    print("wrote %s (%d bytes, %d sizes)" % (output, os.path.getsize(output), len(payloads)))


if __name__ == "__main__":
    main()
