#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Generate the original bootleg-CD collage for the Ghost Archive skin."""
import argparse
from pathlib import Path
from random import Random
from math import cos, exp, sin
from PIL import Image, ImageDraw

r = Random(1907)
n = 480
noise = Image.new("L", (60, 60))
noise.putdata([r.randrange(256) for _ in range(3600)])
cloud = noise.resize((n, n), Image.Resampling.BICUBIC)
field = Image.new("RGB", (n, n))
field.putdata([
    (v, min(255, v + g), max(0, v - g // 2))
    for y in range(n) for x in range(n)
    for g in [int(70 * exp(-((x - 370) ** 2 + (y - 130) ** 2) / 17000))]
    for v in [max(0, min(255, int(4 + .29 * cloud.getpixel((x, y))
              + 146 * exp(-((x + y - 485) ** 2) / 6600) + r.randrange(-18, 18) - 12 * (y % 3 == 0))))]
])
d = ImageDraw.Draw(field)
# Broken forest silhouettes in the acid side of the exposure.
for x in range(7, 479, 13):
    base = r.randrange(135, 340)
    kink = x + r.randrange(-42, 28)
    d.line([(x, 479), (kink, base), (kink + r.randrange(-24, 21), base - 77)],
           fill=(10, 17, 12), width=r.randrange(2, 10))
    for j in range(3):
        yy = base + j * 31
        d.line([(kink, yy), (kink + r.randrange(-60, 61), yy - 38)],
               fill=(16, 26, 18), width=2)

# Offset pasted strips: one blown-out xerox, one green glass negative.
paper = field.crop((0, 50, 132, 405)).convert("L").point(lambda a: min(242, 174 + a // 2))
field.paste(paper.convert("RGB"), (19, 61))
for y, dx, w in [(84, -21, 174), (174, 35, 177), (335, 28, 220), (402, -12, 180)]:
    field.paste(field.crop((136, y, 136 + w, y + 23)), (136 + dx, y + 9))
d = ImageDraw.Draw(field)
# Orbital etching and scratched chain, drawn from original curves.
for i in range(5):
    pts = [(int(90 + (44 + i * 8) * cos(t / 18) + 20 * sin(t / 9)),
            int(182 + (69 + i * 8) * sin(t / 18) + 11 * cos(t / 4)))
           for t in range(115)]
    d.line(pts, fill=(33 + i * 16, 38 + i * 16, 35 + i * 17), width=1)
for i in range(16):
    x = 41 + i * 3 + int(11 * sin(i / 1.7))
    y = 116 + i * 17
    d.ellipse((x, y, x + 33, y + 11), outline=(53, 56, 51), width=1)

# An original four-point chrome sigil with interlaced arcs, not a traced emblem.
star = [(315, 58), (330, 156), (356, 174), (422, 192), (358, 204),
        (332, 233), (313, 377), (293, 232), (271, 207), (214, 191),
        (272, 174), (293, 151)]
d.polygon([(x+7, y+6) for x, y in star], fill=(7, 20, 12))
d.polygon(star, fill=(177, 187, 175), outline=(242, 245, 227), width=2)
for i, p in enumerate(star):
    q = star[(i + 1) % len(star)]
    d.polygon([p, q, (313, 192)], fill=((229, 237, 220), (44, 59, 53),
              (112, 128, 119), (182, 191, 180))[i % 4])
d.line([(315, 62), (311, 191), (313, 367)], fill=(245, 250, 235), width=2)
d.line([(219, 191), (311, 191), (414, 191)], fill=(233, 250, 228), width=1)
for xy in [(263, 145, 368, 243), (283, 123, 347, 266)]:
    d.ellipse(xy, outline=(195, 219, 177), width=1)
for x, y in [(166, 110), (185, 322), (422, 265), (112, 387)]:
    d.line((x-8, y, x+8, y), fill=(209, 224, 192), width=1)
    d.line((x, y-8, x, y+8), fill=(209, 224, 192), width=1)
# Indexed grain keeps the embedded skin well below the importer texture budget.
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--output", required=True, type=Path, help="write the original PNG texture here")
out = parser.parse_args().output
field.quantize(colors=112, dither=Image.Dither.FLOYDSTEINBERG).save(out, optimize=True)
