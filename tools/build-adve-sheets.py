#!/usr/bin/env python3
"""Bake the adve tileset (egordorichev's asset pack) into the game sheet.

Reads Content/ArtSrc/Adve/tiles.png (8px tiles, 24 columns x 21 rows) and writes
Content/Art/Terrain/Adve.png: the tileset verbatim PLUS two appended rows of
enemy sprites so one texture serves terrain, decor slices, and enemy skins:

    row 21 (y168): duck, bot, worm, mushroom  — facing RIGHT (as authored)
                   + the drip (col 4, 8x16, spans rows 21-22; symmetric, no mirror)
    row 22 (y176): duck, bot, worm, mushroom  — mirrored (facing LEFT)

Gameplay/AdveSprites.cs is the code half of this layout — keep the two in sync.
The terrain autotile rules address the ORIGINAL rows (0-20), so appending rows
never disturbs them. Decor palette cards come from Adve.png.slices.json.

Run from the repo root:  python3 tools/build-adve-sheets.py
"""

import os

from PIL import Image, ImageOps

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Gmtk2026.Core", "Content", "ArtSrc", "Adve", "tiles.png")
OUT = os.path.join(ROOT, "Gmtk2026.Core", "Content", "Art", "Terrain", "Adve.png")

T = 8
CRITTERS = [(22, 0), (23, 0), (23, 1), (5, 0)]  # duck, bot, worm, mushroom (col,row)
DRIP = (22, 10)  # 8x16, symmetric

# The pack's dark background is a PAINTED palette index (15 = rgb 14,7,27), not the file's declared
# tRNS index (0, an unused hot-pink slot) — so a plain RGBA convert bakes it OPAQUE and every prop
# and enemy renders inside a dark box. It has to be keyed out here.
#
# It cannot be keyed out globally: the terrain blocks' INTERIOR fill is that same index, and solid
# ground must stay solid (transparent interiors would show the level background through rock). So
# the six 5x5 block frames below keep their fill and everything else — props, streams, lava/water
# caps, the enemy rows — becomes transparent.
BACKGROUND_INDEX = 15
TERRAIN_BLOCKS = [(1, 1), (9, 1), (1, 8), (9, 8), (1, 15), (9, 15)]  # top-left cell of each 5x5 frame
BLOCK_SPAN = 5

source = Image.open(SRC)
assert source.size == (192, 168), f"unexpected tiles.png size {source.size}"
assert source.mode == "P", f"expected a palette image, got {source.mode}"
indices = source.load()
tiles = source.convert("RGBA")


def in_terrain_block(x, y):
    cx, cy = x // T, y // T
    return any(bx <= cx < bx + BLOCK_SPAN and by <= cy < by + BLOCK_SPAN for bx, by in TERRAIN_BLOCKS)


keyed = 0
pixels = tiles.load()
for y in range(tiles.height):
    for x in range(tiles.width):
        if indices[x, y] == BACKGROUND_INDEX and not in_terrain_block(x, y):
            pixels[x, y] = (0, 0, 0, 0)
            keyed += 1
print(f"keyed out {keyed} background pixels (terrain block fills preserved)")

sheet = Image.new("RGBA", (192, 168 + 2 * T), (0, 0, 0, 0))
sheet.paste(tiles, (0, 0))
for i, (c, r) in enumerate(CRITTERS):
    sprite = tiles.crop((c * T, r * T, (c + 1) * T, (r + 1) * T))
    sheet.paste(sprite, (i * T, 168))
    sheet.paste(ImageOps.mirror(sprite), (i * T, 168 + T))
drip = tiles.crop((DRIP[0] * T, DRIP[1] * T, (DRIP[0] + 1) * T, (DRIP[1] + 2) * T))
sheet.paste(drip, (4 * T, 168))

sheet.save(OUT)
print(f"wrote {os.path.relpath(OUT, ROOT)} ({sheet.width}x{sheet.height})")
