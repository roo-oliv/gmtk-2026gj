#!/usr/bin/env python3
"""Turn a directory of raw captured frames into a GIF.

The other half of MONODREAMS_SCREENSHOT=raw (see docs/scene-staging.md). The game
writes one uncompressed RGBA8888 blob per frame, named so the directory is
self-describing:

    raw_<counter:06>_<width>x<height>_<milliseconds:08>.rgba

and this reads them back, samples them in TIME, scales them, quantises every
frame against ONE palette, and writes an animated GIF.

Three rules are baked in, each of which was a visible artefact before it was:

  * NEAREST-NEIGHBOUR ONLY FOR INTEGER DOWNSCALES. A 3x reduction picks the same
    source pixel in every frame, so the image is stable. A fractional one (say
    1280 -> 480) picks a *different* pixel as the phase drifts, so single-pixel
    details blink in and out between frames and the whole image shimmers. For
    those, area-average instead: every output pixel is a weighted mean of the
    source, so it changes when the picture changes and not otherwise.

  * ONE SHARED PALETTE, NO DITHER. Quantising each frame on its own gives each
    one a palette fitted to that frame, so flat regions creep between slightly
    different colours as the animation runs — the "colour crawl" that makes a
    pixel-art GIF look wet. One palette computed over the whole take fixes every
    colour for the whole take. Dither is off for the same reason: an ordered
    dither pattern that moves is noise that reads as motion.

  * TIME-BASED SAMPLING, NOT INDEX DECIMATION. Taking every Nth file assumes the
    capture was even. It never quite is (a chunk bake, a GC, a window event), so
    decimation turns a hitch into a lasting judder. Instead each output frame
    asks "which captured frame was closest to time T?", which puts the wobble
    back where it belongs: one frame held slightly longer.

Usage
-----
    python3 tools/frames-to-gif.py <frames-dir> -o out.gif
    python3 tools/frames-to-gif.py <frames-dir> -o out.gif --scale 3 --fps 25
    python3 tools/frames-to-gif.py <frames-dir> -o out.gif --width 480 \
        --start 2.0 --duration 8.0 --colors 128

Defaults are chosen for this game: --scale 3 undoes GameplayLayers.CameraZoom
exactly (1280x720 -> 427x240, one output pixel per ART pixel) and is an integer
downscale, so it takes the nearest-neighbour path and stays sharp.

Requires Pillow and numpy (both already used by the other tools here).
"""

from __future__ import annotations

import argparse
import os
import re
import sys

try:
    import numpy as np
    from PIL import Image
except ImportError as exc:  # pragma: no cover - dependency hint
    sys.exit(f"needs Pillow and numpy: {exc}\n  pip3 install pillow numpy")


FRAME_RE = re.compile(r"^raw_(\d+)_(\d+)x(\d+)_(\d+)\.rgba$")

# GIF stores delays in hundredths of a second, so only frame rates that divide
# 100 land on an exact delay. Anything else is silently rounded by every viewer,
# which makes the playback speed subtly wrong and impossible to debug from the
# file. These are the useful ones.
EXACT_FPS = (50, 25, 20, 10)


class Frame:
    __slots__ = ("path", "index", "width", "height", "millis")

    def __init__(self, path: str, index: int, width: int, height: int, millis: int) -> None:
        self.path = path
        self.index = index
        self.width = width
        self.height = height
        self.millis = millis


def discover(directory: str) -> list[Frame]:
    """Every raw frame in the directory, in capture order."""
    frames: list[Frame] = []
    for name in os.listdir(directory):
        match = FRAME_RE.match(name)
        if not match:
            continue
        index, width, height, millis = (int(g) for g in match.groups())
        frames.append(Frame(os.path.join(directory, name), index, width, height, millis))
    frames.sort(key=lambda f: (f.millis, f.index))
    return frames


def check_geometry(frames: list[Frame]) -> tuple[int, int]:
    """One geometry for the whole take, or refuse. A resize mid-capture means two
    takes in one directory, and silently stretching the shorter one to match is a
    worse answer than saying so."""
    sizes = {(f.width, f.height) for f in frames}
    if len(sizes) != 1:
        sys.exit(f"frames have {len(sizes)} different sizes ({sorted(sizes)}) — the window was "
                 "resized mid-capture. Split the directory and assemble each take separately.")
    return sizes.pop()


def pick_by_time(frames: list[Frame], fps: float, start: float, duration: float | None
                 ) -> list[Frame]:
    """The frame nearest each output instant — see the module docstring on why this
    is not `frames[::n]`."""
    first = frames[0].millis + int(start * 1000)
    last = frames[-1].millis
    if duration is not None:
        last = min(last, first + int(duration * 1000))
    if last < first:
        sys.exit(f"--start {start}s is past the end of the capture "
                 f"({(frames[-1].millis - frames[0].millis) / 1000:.2f}s long).")

    times = [f.millis for f in frames]
    step = 1000.0 / fps
    picked: list[Frame] = []
    cursor = 0
    t = float(first)
    while t <= last + 0.5:
        # The captures are sorted, and the wanted times only move forward, so the
        # search is a single walk over the list rather than a scan per output frame.
        while cursor + 1 < len(times) and abs(times[cursor + 1] - t) <= abs(times[cursor] - t):
            cursor += 1
        picked.append(frames[cursor])
        t += step
    return picked


def load_rgb(frame: Frame, width: int, height: int) -> np.ndarray:
    """One raw blob as an (h, w, 3) uint8 array. Alpha is dropped: the backbuffer's
    alpha is whatever the final composite left there and a GIF has no use for it."""
    expected = width * height * 4
    with open(frame.path, "rb") as handle:
        data = handle.read()
    if len(data) != expected:
        sys.exit(f"{os.path.basename(frame.path)} is {len(data)} bytes, expected {expected} "
                 f"for {width}x{height} RGBA. A truncated frame means the capture was killed "
                 "mid-write; delete the last file and retry.")
    return np.frombuffer(data, dtype=np.uint8).reshape(height, width, 4)[:, :, :3]


def plan_scale(width: int, height: int, scale: float | None, out_width: int | None
               ) -> tuple[int, int, int | None]:
    """Output size, and the STRIDE when the reduction is an exact integer one.

    The test is on the FACTOR, not on divisibility of the output size, and that
    distinction is the whole point. 1280 / 3 is 426.67, so 1280 is not a multiple
    of any 3x output width — but a stride of 3 still picks columns 0, 3, 6, …,
    1278, which is 427 columns and is exactly the nearest-neighbour reduction we
    want. Testing `width % out_w == 0` instead sends the game's own default (3x,
    which undoes CameraZoom) down the area-average path and softens every pixel
    of art it was supposed to preserve.
    """
    factor = width / out_width if out_width is not None else (scale if scale else 1.0)
    if factor >= 1.0 and abs(factor - round(factor)) < 1e-9:
        stride = int(round(factor))
        return -(-width // stride), -(-height // stride), stride   # ceil division
    if out_width is not None:
        return out_width, max(1, round(height * out_width / width)), None
    return max(1, round(width / factor)), max(1, round(height / factor)), None


def resample(rgb: np.ndarray, out_w: int, out_h: int, stride: int | None) -> Image.Image:
    """Nearest for an exact integer reduction, area-average otherwise."""
    height, width = rgb.shape[:2]
    if out_w == width and out_h == height:
        return Image.fromarray(np.ascontiguousarray(rgb))
    if stride is not None:
        # Strided pick — literally nearest-neighbour, and free. Made contiguous
        # because the slice is a view and Pillow reads the buffer directly.
        return Image.fromarray(np.ascontiguousarray(rgb[::stride, ::stride]))
    # BOX is Pillow's area average: every output pixel is the mean of the source
    # box it covers, which is what stops sub-pixel detail flickering frame to frame.
    return Image.fromarray(np.ascontiguousarray(rgb)).resize((out_w, out_h), Image.Resampling.BOX)


def build_palette(images: list[Image.Image], colors: int, samples: int) -> Image.Image:
    """ONE palette for the whole take.

    Fitted over a spread of frames rather than over the first one: a take that
    starts on a dark room and ends in lava needs both in the palette, and a
    palette fitted to frame 0 would band the second half. The frames are stacked
    into a single tall image so the median cut sees them as one colour population.
    """
    if len(images) <= samples:
        chosen = images
    else:
        step = len(images) / samples
        chosen = [images[min(len(images) - 1, int(i * step))] for i in range(samples)]

    width, height = chosen[0].size
    stack = Image.new("RGB", (width, height * len(chosen)))
    for i, image in enumerate(chosen):
        stack.paste(image, (0, i * height))
    # MEDIANCUT with no dither: the palette is a fixed set of colours, and the
    # per-frame mapping below must not add a moving pattern on top of it.
    return stack.quantize(colors=colors, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("directory", help="directory of raw_*.rgba frames")
    parser.add_argument("-o", "--output", required=True, help="the .gif to write")
    parser.add_argument("--fps", type=float, default=25.0,
                        help="output frame rate (default 25; 50/25/20/10 land on exact GIF delays)")
    parser.add_argument("--scale", type=float, default=3.0,
                        help="downscale factor (default 3 — undoes GameplayLayers.CameraZoom, so one "
                             "output pixel is one art pixel)")
    parser.add_argument("--width", type=int, default=None,
                        help="output width in pixels; overrides --scale")
    parser.add_argument("--start", type=float, default=0.0, help="seconds to skip from the capture")
    parser.add_argument("--duration", type=float, default=None, help="seconds of capture to use")
    parser.add_argument("--colors", type=int, default=192,
                        help="palette size, 2..256 (default 192)")
    parser.add_argument("--palette-samples", type=int, default=24,
                        help="frames sampled to fit the shared palette (default 24)")
    args = parser.parse_args()

    if not os.path.isdir(args.directory):
        sys.exit(f"not a directory: {args.directory}")
    if not 2 <= args.colors <= 256:
        sys.exit("--colors must be between 2 and 256")
    if args.fps <= 0:
        sys.exit("--fps must be positive")

    frames = discover(args.directory)
    if not frames:
        sys.exit(f"no raw_*.rgba frames in {args.directory}. Capture with "
                 "MONODREAMS_SCREENSHOT=raw MONODREAMS_DEBUG_DIR=<dir>.")

    width, height = check_geometry(frames)
    span = (frames[-1].millis - frames[0].millis) / 1000.0
    captured_fps = (len(frames) - 1) / span if span > 0 else 0.0
    print(f"{len(frames)} frames, {width}x{height}, {span:.2f}s captured "
          f"({captured_fps:.1f} fps average)")

    if args.fps > captured_fps + 0.5 and captured_fps > 0:
        print(f"  note: --fps {args.fps:g} is above the capture's own {captured_fps:.1f} fps, so "
              "frames will be repeated. Lower --fps or capture faster.")
    if int(args.fps) not in EXACT_FPS or args.fps != int(args.fps):
        print(f"  note: {args.fps:g} fps is {1000.0 / args.fps:.2f}ms a frame, which GIF rounds to "
              f"{max(1, round(100.0 / args.fps)) * 10}ms. Use one of {EXACT_FPS} for exact timing.")

    picked = pick_by_time(frames, args.fps, args.start, args.duration)
    out_w, out_h, stride = plan_scale(width, height, args.scale, args.width)
    print(f"{len(picked)} output frames at {out_w}x{out_h}, "
          + (f"nearest-neighbour (exact 1/{stride} reduction)" if stride
             else "area-averaged (fractional reduction — nearest would shimmer)"))

    # Decoded once, kept as RGB: the palette pass needs to see them all before any
    # of them can be mapped, so there is nothing to stream.
    images = [resample(load_rgb(frame, width, height), out_w, out_h, stride) for frame in picked]

    palette = build_palette(images, args.colors, max(1, args.palette_samples))
    quantised = [image.quantize(palette=palette, dither=Image.Dither.NONE) for image in images]

    delay = max(10, round(100.0 / args.fps) * 10)   # ms, on GIF's 10ms grid
    quantised[0].save(
        args.output,
        save_all=True,
        append_images=quantised[1:],
        duration=delay,
        loop=0,
        optimize=False,   # every frame is a full frame; the shared palette is the compression
        disposal=1,
    )
    size_mb = os.path.getsize(args.output) / (1024 * 1024)
    print(f"wrote {args.output}: {len(quantised)} frames, {delay}ms each "
          f"({len(quantised) * delay / 1000:.2f}s), {args.colors} colours, {size_mb:.2f} MiB")


if __name__ == "__main__":
    main()
