#!/usr/bin/env python3
"""
build-bitmap-font.py — rasterise a TTF into the (.fnt + .png) pair this project's content pipeline
already builds, so a font drop needs no new importer and no engine change.

    python3 tools/build-bitmap-font.py ~/Downloads/PixelOperator8.ttf --size 8

The pipeline's text path is MonoGame.Extended's BitmapFont (`content.Load<BitmapFont>(...)`), fed by
BitmapFontImporter from a **BMFont XML** descriptor plus a texture page. It does NOT read TTFs, and the
alternative — MonoGame's .spritefont route — produces a SpriteFont, a type nothing in the render path
accepts. Converting up front is therefore both the smaller change and the one that keeps working on the
web head, where the same .fnt goes through the KNI builder untouched.

WHY THE OUTPUT IS THRESHOLDED
FreeType antialiases by default, which is right for a display face and wrong for a pixel font: grey
edge pixels are exactly the "fake pixels" this game's one-pixel-size rule exists to forbid. Every glyph
here is rendered and then thresholded to fully opaque or fully transparent, so the atlas holds hard
pixels. Rasterise at the face's DESIGN size (8 for PixelOperator8) and scale by whole numbers in game;
rasterising at 12 or 20 would reintroduce the blur from the other direction.

    --size N       pixel size to rasterise at (use the face's design size)
    --out-dir      default Gmtk2026.Core/Content/Fonts
    --name         asset base name (default: the TTF's stem)
    --chars        override the character set

The pair is named "<name>.png" + "<name>-fnt.fnt", matching the existing fonts: the "-fnt" suffix keeps
the .fnt's content key distinct from the .png's, since MGCB keys drop the extension.
"""

import argparse
import os
import sys
from pathlib import Path
from xml.sax.saxutils import escape, quoteattr

try:
    from PIL import Image, ImageDraw, ImageFont
except ImportError:
    sys.exit("Pillow is required: python3 -m pip install Pillow")

# Printable ASCII, plus the handful of non-ASCII marks the game's own strings use. The em dash is the
# one that matters — it appears in menu and status text; an arrow like → is only ever in code comments.
DEFAULT_CHARS = "".join(chr(c) for c in range(32, 127)) + "—–·×…°"

ATLAS_MAX_WIDTH = 512
GLYPH_PAD = 1           # transparent gutter, so neighbouring glyphs cannot bleed into a sample
ALPHA_THRESHOLD = 128


def render_glyph(font, ch, canvas, margin):
    """Draw one glyph and return (bitmap, xoffset, yoffset) with offsets in BMFont's frame.

    BMFont measures yoffset down from the TOP of the line, which is what Pillow's "la"
    (left-ascender) anchor also does — so the ink bbox relative to the draw origin IS the offset pair,
    with no ascent arithmetic to get subtly wrong.
    """
    canvas.paste((0, 0, 0, 0), (0, 0) + canvas.size)
    draw = ImageDraw.Draw(canvas)
    draw.text((margin, margin), ch, font=font, fill=(255, 255, 255, 255), anchor="la")

    # Threshold before measuring, so faint antialiased fringes do not inflate the glyph box.
    pixels = canvas.load()
    for y in range(canvas.size[1]):
        for x in range(canvas.size[0]):
            r, g, b, a = pixels[x, y]
            pixels[x, y] = (255, 255, 255, 255) if a >= ALPHA_THRESHOLD else (0, 0, 0, 0)

    box = canvas.getbbox()
    if box is None:
        return None, 0, 0
    x0, y0, x1, y1 = box
    return canvas.crop(box), x0 - margin, y0 - margin


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("ttf")
    ap.add_argument("--size", type=int, required=True)
    ap.add_argument("--out-dir", default="Gmtk2026.Core/Content/Fonts")
    ap.add_argument("--name")
    ap.add_argument("--chars", default=DEFAULT_CHARS)
    args = ap.parse_args()

    ttf = Path(args.ttf).expanduser()
    if not ttf.is_file():
        sys.exit(f"no such font: {ttf}")

    name = args.name or ttf.stem
    out_dir = Path(args.out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    font = ImageFont.truetype(str(ttf), args.size)
    ascent, descent = font.getmetrics()
    line_height = ascent + descent

    # A .notdef signature, so a character the face lacks is REPORTED rather than silently shipped as a
    # tofu box. U+E000 is private-use and no real font maps it.
    def signature(ch):
        mask = font.getmask(ch, mode="L")
        return mask.size, bytes(mask)

    notdef = signature("")

    margin = args.size * 2
    canvas = Image.new("RGBA", (args.size * 4 + margin * 2, args.size * 4 + margin * 2), (0, 0, 0, 0))

    glyphs, missing = [], []
    for ch in args.chars:
        if ch != "" and signature(ch) == notdef:
            missing.append(ch)
            continue
        bitmap, xoff, yoff = render_glyph(font, ch, canvas, margin)
        glyphs.append({
            "char": ch,
            "id": ord(ch),
            "bitmap": bitmap,
            "xoffset": xoff if bitmap else 0,
            "yoffset": yoff if bitmap else 0,
            "xadvance": int(round(font.getlength(ch))),
        })

    # Shelf-pack into rows. 8px glyphs over ~100 characters land in a single small page.
    x = y = row_h = 0
    page_w = 0
    for glyph in glyphs:
        if glyph["bitmap"] is None:
            glyph["x"] = glyph["y"] = 0
            continue
        w, h = glyph["bitmap"].size
        if x + w > ATLAS_MAX_WIDTH:
            x = 0
            y += row_h + GLYPH_PAD
            row_h = 0
        glyph["x"], glyph["y"] = x, y
        x += w + GLYPH_PAD
        row_h = max(row_h, h)
        page_w = max(page_w, x)
    page_h = y + row_h

    page = Image.new("RGBA", (max(1, page_w), max(1, page_h)), (0, 0, 0, 0))
    for glyph in glyphs:
        if glyph["bitmap"] is not None:
            page.paste(glyph["bitmap"], (glyph["x"], glyph["y"]))

    png_name = f"{name}.png"
    fnt_name = f"{name}-fnt.fnt"
    page.save(out_dir / png_name)

    # BMFont XML, matching the existing fonts' shape exactly (no <kernings> block — the importer does
    # not require one and neither shipped font has it).
    parts = [
        '<?xml version="1.0" encoding="UTF-8"?>',
        "<font>",
        f'<info face={quoteattr(name)} size="{args.size}" bold="0" italic="0" charset="" unicode="1"'
        ' stretchH="100" smooth="0" aa="1" padding="0,0,0,0" spacing="1,1"/>',
        f'<common lineHeight="{line_height}" base="{ascent}" scaleW="{page.size[0]}"'
        f' scaleH="{page.size[1]}" pages="1" packed="0"/>',
        f"<pages><page id=\"0\" file={quoteattr(png_name)}/></pages>",
        f'<chars count="{len(glyphs)}">',
    ]
    for glyph in glyphs:
        w, h = glyph["bitmap"].size if glyph["bitmap"] is not None else (0, 0)
        parts.append(
            f'<char id="{glyph["id"]}" x="{glyph["x"]}" y="{glyph["y"]}" width="{w}" height="{h}"'
            f' xoffset="{glyph["xoffset"]}" yoffset="{glyph["yoffset"]}"'
            f' xadvance="{glyph["xadvance"]}" page="0" chnl="15"/>'
            f"<!-- {escape(glyph['char']) if glyph['char'] != ' ' else ' '} -->"
        )
    parts += ["</chars>", "</font>"]
    (out_dir / fnt_name).write_text("".join(parts), encoding="utf-8")

    print(f"{name}: {len(glyphs)} glyph(s) at {args.size}px -> "
          f"{page.size[0]}x{page.size[1]} page, lineHeight {line_height}, base {ascent}")
    print(f"  {out_dir / png_name}")
    print(f"  {out_dir / fnt_name}")
    if missing:
        print(f"  NOT IN THIS FACE (skipped): {' '.join(missing)}")
    print(f"  content keys: Fonts/{name}  and  Fonts/{name}-fnt")


if __name__ == "__main__":
    main()
