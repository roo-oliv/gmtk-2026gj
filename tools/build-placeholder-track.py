#!/usr/bin/env python3
"""
build-placeholder-track.py — bake `tools/placeholder-track.ogg`, the silent stand-in the content build
substitutes for a licensed music track that is not on this machine.

    python3 tools/build-placeholder-track.py

WHY THIS EXISTS
The five music tracks are licensed Epidemic Sound masters and this repo is public, so
`Content/Music/*.ogg` is gitignored (see Content/ATTRIBUTION.md). But `Content.mgcb` has a
`#begin Music/<name>.ogg` block for each of them and **MGCB hard-fails on a missing input** — five
`The source file '…ambient-calm.ogg' does not exist!` errors — so a fresh clone could not build the
content at all, let alone run. `Content/MusicPlaceholders.targets` fixes that by copying this file
over any track that is absent, so MGCB always has an input; the build then WARNS (GMTK0001) naming
every track it stood in for, and the game runs silent where that track would have played.

WHY IT IS COMMITTED RATHER THAN ENCODED DURING THE BUILD
Two reasons, and the second is the load-bearing one:

1. A valid .ogg needs a real encoder, and the only one we can count on is the ffmpeg MGCB itself
   bundles (`find_ffmpeg` below, reused from clip-music.py — the same binary that builds Songs). But
   that binary arrives with the `dotnet-mgcb` tool, which the content build restores *during* the
   build. Depending on it to produce the input to that same build is a chicken-and-egg the first
   build on a fresh machine should not have to win. A `Copy` needs nothing.
2. A COMMITTED file has a stable hash, which is how the build recognises a placeholder it wrote
   earlier and keeps warning about it. Encoding at build time would produce different bytes per
   ffmpeg version, and then "is this file real music or our silence?" would need a marker file
   beside it — extra state that can go stale, in exchange for nothing.

So the encoder runs HERE, once, and its output is 3.7 KB of silence we own outright — no licence, no
attribution, nothing to redistribute. Re-run this only if the file is lost or its shape must change;
a re-run changes the hash, which is harmless (the build re-derives it every time) but does mean any
placeholder already sitting in Content/Music stops being recognised as one. Delete those.

WHY SILENCE AND NOT A TONE
It is what a missing track should sound like. A placeholder beep would be worse than the absence it
stands for, and it would survive into a build somebody ships.

The silence itself is written by Python's `wave` module rather than by ffmpeg's `anullsrc`: MGCB's
ffmpeg is a minimal build (clip-music.py documents its muxer list) and generating input is a lavfi
feature we should not assume it has. Transcoding a .wav to vorbis is the one thing it certainly does
— it is exactly what SongProcessor uses it for.
"""

import importlib.util
import os
import subprocess
import wave

TOOLS = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(TOOLS)
OUT = os.path.join(TOOLS, "placeholder-track.ogg")

# Long enough that MediaPlayer's loop is not restarting a stream several times a second (it plays this
# with IsRepeating), short enough to stay a rounding error in the repo. Nothing hears it either way.
SECONDS = 2.0
RATE = 44100          # 48000 also works; what must NOT reach MGCB is loudnorm's 192kHz (see clip-music.py)
CHANNELS = 1


def _find_ffmpeg():
    """clip-music.py's own resolver — PATH first, then MGCB's bundled build. Loaded by path because
    the filename is hyphenated, so `import clip_music` cannot reach it."""
    spec = importlib.util.spec_from_file_location(
        "clip_music", os.path.join(TOOLS, "clip-music.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.find_ffmpeg()


def main():
    ffmpeg = _find_ffmpeg()
    scratch = os.path.join(TOOLS, ".placeholder-silence.wav")
    try:
        with wave.open(scratch, "wb") as w:
            w.setnchannels(CHANNELS)
            w.setsampwidth(2)
            w.setframerate(RATE)
            w.writeframes(b"\x00\x00" * int(RATE * SECONDS) * CHANNELS)

        # -q:a 0 because there is nothing to preserve; silence compresses to almost nothing anyway.
        subprocess.run([ffmpeg, "-hide_banner", "-loglevel", "error", "-y", "-i", scratch,
                        "-c:a", "libvorbis", "-q:a", "0", OUT], check=True)
    finally:
        if os.path.exists(scratch):
            os.remove(scratch)

    print(f"wrote: {os.path.relpath(OUT, ROOT)}  {SECONDS:g}s silence  {os.path.getsize(OUT)} bytes")
    print(f"       ffmpeg: {ffmpeg}")
    print("     Content/MusicPlaceholders.targets hashes this file to recognise the placeholders it")
    print("     wrote, so a new hash un-recognises any placeholder already in Content/Music.")


if __name__ == "__main__":
    main()
