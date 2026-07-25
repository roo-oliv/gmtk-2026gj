#!/usr/bin/env python3
"""Bake the witch character sheets into the player atlas + the slash FX sheet.

Reads the artist originals from Content/ArtSrc/Witch/ and writes two sheets the
game addresses by source rectangle (Gameplay/WitchSprites.cs mirrors both layouts):

1. Content/Art/Characters/witch-atlas.png — the player body.
   16 columns x 2 rows of 96x40 cells (row 0 faces RIGHT as authored, row 1 is
   the per-cell horizontal mirror — the engine's render path has no sprite flip,
   so left-facing frames are baked).

       cols  0-3   idle    (witch_idle.png, 4x 32x32)
       cols  4-5   walk    (witch_walk.png, 2x 32x32)
       cols  6-12  jump    (witch_jump.png, 7x 32x64 — see below)
       cols 13-15  attack  (witch_attack_forward.png, 3x 96x64, witch-only swing
                            poses: windup / swing / recover, one per swing phase)

   THE CELL IS 96 WIDE because of the reworked forward slash: the crescent now
   reaches 60px past her centre (it was 46), which is what brings the forward
   range in line with the up/down swings. She herself only needs ~31px — the
   rest of the cell is room for the effect she casts, and pose and effect share
   one cell so they keep composing exactly as drawn.

   Every frame is pasted so her FEET land on one shared row (FEET_ROW = 35),
   which is exactly where the collider's bottom edge sits — so the collider is
   bottomed at her feet in every single frame and the body never drifts against
   it. Alignment is by FEET, not by the opaque bounding box: on the rising jump
   frames her legs tuck up and the BROOM hangs ~3px below her boots, so a
   bbox-bottom paste would rest the broom on the baseline and float her body
   upward — a visible 3px stutter across the rise/apex frames. Rows 36-39 are
   left free precisely so that dangling broom has somewhere to go.

   The arc the artist baked into witch_jump.png's tall cells is REMOVED by the
   same alignment: physics drives the real jump. In game the jump frames are
   picked by vertical velocity, and the attack poses by the swing-phase clock
   (PlayerAnimationSystem) — never on a timer of their own.

2. Content/Art/Characters/witch-slash-fx.png — the detached slash effect.
   2 columns x 2 rows of the SAME 96x40 cell/anchor geometry (col 0 crescent,
   col 1 trail; row 1 mirrored), taken from witch_attack_forward_sfx.png
   (3x 96x64, frame-aligned with the pose sheet; frame 0 is empty — the windup
   shows the body pose only — so only frames 1-2 are baked). The effect renders
   as its own entity with the swing direction locked at the press, so a
   mid-swing turn or jump never moves the already-cast crescent (Hollow Knight
   behavior).

Every sheet shares one anchor: legs centred on x=16, feet on FEET_ROW. The FX is
aligned to the feet of the body pose it was drawn over (it has no feet of its
own), so pose and effect recompose exactly as the artist drew them.

Run from the repo root:  python3 tools/build-witch-atlas.py
"""

import hashlib
import os

from PIL import Image, ImageOps

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Gmtk2026.Core", "Content", "ArtSrc", "Witch")
OUT = os.path.join(ROOT, "Gmtk2026.Core", "Content", "Art", "Characters", "witch-atlas.png")

CELL_W, CELL_H = 96, 40
COLS, ROWS = 16, 2

# Her feet sit on this row in EVERY frame — the row whose bottom edge is the
# collider's bottom edge (WitchSprites.Origin*.Y = FEET_ROW + 1 - halfColliderH).
# The rows below it are slack for the broom, which dangles under her boots on the
# rising jump frames.
FEET_ROW = 35

# The broom's bristle colours. They are excluded when locating "the feet" so a
# dangling broom never becomes the alignment baseline.
BROOM = {(254, 174, 52), (234, 212, 170)}


def frames(sheet, frame_w, frame_h):
    im = Image.open(os.path.join(SRC, sheet)).convert("RGBA")
    assert im.width % frame_w == 0 and im.height == frame_h, f"{sheet}: {im.size} not a {frame_w}x{frame_h} strip"
    return [im.crop((c * frame_w, 0, (c + 1) * frame_w, frame_h)) for c in range(im.width // frame_w)]


def feet_row(frame):
    """The lowest opaque row that is NOT broom — i.e. the bottom of her boots."""
    lowest = None
    for y in range(frame.height):
        for x in range(frame.width):
            pixel = frame.getpixel((x, y))
            if pixel[3] > 0 and pixel[:3] not in BROOM:
                lowest = y
    assert lowest is not None, "frame has no body pixels"
    return lowest


def cell_from(frame, feet=None):
    """A CELL_W x CELL_H cell holding `frame` shifted so its feet land on FEET_ROW.
    Pass `feet` to align a frame to ANOTHER frame's feet (the slash FX is aligned to
    its paired body pose, so effect and body keep the exact offset they were drawn with)."""
    cell = Image.new("RGBA", (CELL_W, CELL_H), (0, 0, 0, 0))
    dy = FEET_ROW - (feet if feet is not None else feet_row(frame))
    cell.paste(frame, (0, dy), frame)
    return cell


atlas = Image.new("RGBA", (COLS * CELL_W, ROWS * CELL_H), (0, 0, 0, 0))
col = 0


def place(frame, feet=None):
    """Paste one frame into the next atlas column, feet on FEET_ROW."""
    global col
    atlas.paste(cell_from(frame, feet), (col * CELL_W, 0))
    col += 1


for f in frames("witch_idle.png", 32, 32):
    place(f)
for f in frames("witch_walk.png", 32, 32):
    place(f)
for f in frames("witch_jump.png", 32, 64):
    place(f)
for f in frames("witch_attack_forward.png", 96, 64):
    place(f)
assert col == COLS, f"laid out {col} cells, expected {COLS}"

# Row 1: per-cell mirror (left-facing).
for c in range(COLS):
    cell = atlas.crop((c * CELL_W, 0, (c + 1) * CELL_W, CELL_H))
    atlas.paste(ImageOps.mirror(cell), (c * CELL_W, CELL_H))

os.makedirs(os.path.dirname(OUT), exist_ok=True)
atlas.save(OUT)

digests = [hashlib.md5(atlas.crop((c * CELL_W, 0, (c + 1) * CELL_W, CELL_H)).tobytes()).hexdigest()[:8]
           for c in range(COLS)]
print(f"wrote {os.path.relpath(OUT, ROOT)} ({atlas.width}x{atlas.height})")
print("cell digests (duplicates = identical frames):", " ".join(digests))

# ---- The slash FX sheet: sfx frames 1 (crescent) and 2 (trail); frame 0 is the empty windup. ----
FX_OUT = os.path.join(ROOT, "Gmtk2026.Core", "Content", "Art", "Characters", "witch-slash-fx.png")

sfx = frames("witch_attack_forward_sfx.png", 96, 64)
poses = frames("witch_attack_forward.png", 96, 64)
assert sfx[0].getchannel("A").getbbox() is None, "sfx frame 0 should be the empty windup"
fx = Image.new("RGBA", (2 * CELL_W, 2 * CELL_H), (0, 0, 0, 0))
for i, frame in enumerate(sfx[1:]):
    # Aligned to the BODY pose it was drawn over, never to its own pixels — the effect
    # has no feet, and it must keep the exact offset the artist drew it at.
    fx.paste(cell_from(frame, feet=feet_row(poses[i + 1])), (i * CELL_W, 0))
for c in range(2):
    cell = fx.crop((c * CELL_W, 0, (c + 1) * CELL_W, CELL_H))
    fx.paste(ImageOps.mirror(cell), (c * CELL_W, CELL_H))
fx.save(FX_OUT)
print(f"wrote {os.path.relpath(FX_OUT, ROOT)} ({fx.width}x{fx.height})")
