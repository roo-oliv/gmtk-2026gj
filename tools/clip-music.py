#!/usr/bin/env python3
"""
clip-music.py — trim, loudness-match and encode an ambient music track for the game.

    python3 tools/clip-music.py SOURCE.wav --analyse
    python3 tools/clip-music.py SOURCE.wav --out ambient-storm --end 116.4 --fade-out 0.4

The music counterpart to clip-sfx.py. They are separate tools because music is a genuinely different
asset, not a long sound effect:

WHY OGG AND NOT PCM LIKE THE EFFECTS
Stereo 16-bit 48kHz PCM costs **5.76 MB per minute**. The four ambient tracks are 7.5 minutes, which as
`SoundEffect`s would be **82.6 MB** of content in a game whose entire web build is 19 MB. So music goes
down the `Song` path instead: an `.ogg` in the repo, `OggImporter` + `SongProcessor` in Content.mgcb, and
`MediaPlayer` at runtime (`AmbientMusicSystem`). Same four tracks: ~6.6 MB. That is the whole reason this
file exists.

Note SongProcessor RE-ENCODES its input, so a committed .ogg is a first generation and the built one is a
second. That is why `--quality` here defaults well ABOVE the pipeline's output bitrate: cascading two lossy
encodes is only audible when the first one is already lean.

WHY LOUDNORM AND NOT PEAK NORMALISATION
clip-sfx.py matches PEAKS, which is right for one-shots. Tracks swap mid-game at cycle boundaries, and
peak-matching two pieces of music does NOT make them equally loud — a dense track and a sparse pad can
share a peak and be 10dB apart perceptually. This measures EBU R128 loudness (two-pass) and matches that
instead, so the swap is a change of music and not a change of volume.

FFMPEG comes from MGCB's own NuGet package when it is not on PATH — the same binary the content pipeline
uses to build Songs, so if the game's content builds, this tool runs.
"""

import argparse
import glob
import json
import os
import re
import shutil
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DIR = os.path.join(ROOT, "Gmtk2026.Core", "Content", "Music")

# Above the pipeline's own output (Quality=Medium lands near 117kbps) so the second generation is not
# encoding artefacts of the first. q6 is roughly 192kbps.
DEFAULT_QUALITY = 6

# -18 LUFS is a quiet-ish bed: this plays continuously under the effects, and the mix is finished in
# GameSounds.AmbientVolume rather than here.
DEFAULT_LUFS = -18.0
TRUE_PEAK_CEILING = -1.5   # dBTP, so the vorbis encode has room and never clips on decode


def find_ffmpeg():
    """PATH first, then MGCB's bundled build."""
    found = shutil.which("ffmpeg")
    if found:
        return found
    platform_dir = {"darwin": "osx", "linux": "linux"}.get(sys.platform, "windows-x64")
    pattern = os.path.expanduser(
        f"~/.nuget/packages/dotnet-mgcb/*/tools/*/any/{platform_dir}/ffmpeg")
    candidates = sorted(glob.glob(pattern))
    if candidates:
        return candidates[-1]
    raise SystemExit("no ffmpeg on PATH and none in the dotnet-mgcb NuGet package — "
                     "install one (brew install ffmpeg) or build the content once to populate the cache")


def run(args, capture=True):
    result = subprocess.run(args, capture_output=capture, text=True)
    if result.returncode != 0:
        sys.stderr.write((result.stderr or "") + "\n")
        raise SystemExit(f"ffmpeg failed ({result.returncode})")
    return (result.stderr or "") + (result.stdout or "")


# MGCB's bundled ffmpeg is a MINIMAL build: its muxer list is asf/audiotoolbox/ipod/mov/mp3/mp4/ogg/wav
# only, so the usual `-f null -` for an analysis pass fails with "Requested output format 'null' is not
# known". Analysis therefore mixes to wav and throws it away.
DISCARD = ["-f", "wav", "-y", os.devnull]


def probe(ffmpeg, path):
    """Duration, peak level and where the audio actually stops."""
    log = run([ffmpeg, "-hide_banner", "-i", path,
               "-af", "volumedetect,silencedetect=noise=-50dB:d=0.5"] + DISCARD)
    duration = None
    match = re.search(r"Duration: (\d+):(\d+):([\d.]+)", log)
    if match:
        h, m, s = match.groups()
        duration = int(h) * 3600 + int(m) * 60 + float(s)
    peak = None
    match = re.search(r"max_volume: (-?[\d.]+) dB", log)
    if match:
        peak = float(match.group(1))
    # The last silence that runs to the end of the file is the trailing dead air — the thing that turns
    # a loop into a loop with a gap in it. Note silencedetect CLOSES that final run at the file's end
    # (silence_end == duration) rather than leaving it open, so "was there a closing end?" is not the
    # test; "does the last run reach the end?" is.
    starts = [float(x) for x in re.findall(r"silence_start: ([\d.]+)", log)]
    ends = [float(x) for x in re.findall(r"silence_end: ([\d.]+)", log)]
    trailing = None
    if starts:
        reaches_end = len(starts) > len(ends) or (
            duration is not None and ends and abs(ends[-1] - duration) < 0.1)
        if reaches_end:
            trailing = starts[-1]
    return duration, peak, trailing


def measure_loudness(ffmpeg, path, trim):
    """Pass 1 of loudnorm: what IS this (region's) loudness."""
    log = run([ffmpeg, "-hide_banner", "-i", path,
               "-af", f"{trim}loudnorm=I={DEFAULT_LUFS}:TP={TRUE_PEAK_CEILING}:print_format=json"]
              + DISCARD)
    match = re.search(r"\{[^{}]*\"input_i\"[^{}]*\}", log, re.S)
    if not match:
        raise SystemExit("could not read loudnorm's measurement pass")
    return json.loads(match.group(0))


def main():
    ap = argparse.ArgumentParser(description="Trim, loudness-match and encode an ambient track.")
    ap.add_argument("source")
    ap.add_argument("--out", help="track name (writes Content/Music/<name>.ogg)")
    ap.add_argument("--start", type=float, default=0.0, metavar="SEC")
    ap.add_argument("--end", type=float, default=None, metavar="SEC",
                    help="cut here; default is the end of the file. Trim trailing SILENCE — inside a "
                         "loop it is a gap, not a rest.")
    ap.add_argument("--fade-out", type=float, default=0.4, metavar="SEC",
                    help="ramp at the cut. Short when the track already ends on its own decay; SECONDS "
                         "when the cut lands mid-phrase and the wrap would otherwise be a splice.")
    ap.add_argument("--fade-in", type=float, default=0.0, metavar="SEC")
    ap.add_argument("--lufs", type=float, default=DEFAULT_LUFS)
    ap.add_argument("--rate", type=int, default=48000, metavar="HZ",
                    help="output sample rate; must be set explicitly because loudnorm leaves the stream "
                         "at its internal 192kHz otherwise (see the aresample note below)")
    ap.add_argument("--quality", type=int, default=DEFAULT_QUALITY, help="libvorbis -q:a")
    ap.add_argument("--source-url", default="")
    ap.add_argument("--analyse", action="store_true",
                    help="report duration / peak / trailing silence and write nothing")
    args = ap.parse_args()

    ffmpeg = find_ffmpeg()
    duration, peak, trailing = probe(ffmpeg, args.source)
    print(f"source: {os.path.basename(args.source)}")
    print(f"        ffmpeg: {ffmpeg if shutil.which('ffmpeg') else '(MGCB bundle) ' + ffmpeg}")
    print(f"        {duration:.3f}s  peak {peak:+.1f} dBFS")
    if trailing is not None:
        print(f"        audio stops at {trailing:.3f}s -> {duration - trailing:.2f}s of trailing "
              f"silence{'  <== trim it, or the loop has a gap' if duration - trailing > 0.5 else ''}")

    if args.analyse:
        return
    if not args.out:
        raise SystemExit("--out is required unless --analyse is given")

    end = args.end if args.end is not None else duration
    kept = end - args.start
    print(f"\ncut:    {args.start:.3f}s .. {end:.3f}s  ({kept:.3f}s kept)")

    trim = f"atrim=start={args.start}:end={end},asetpts=N/SR/TB,"
    measured = measure_loudness(ffmpeg, args.source, trim)
    print(f"loudness: measured {float(measured['input_i']):+.1f} LUFS "
          f"(peak {float(measured['input_tp']):+.1f} dBTP) -> target {args.lufs:+.1f} LUFS")

    fades = ""
    if args.fade_in > 0:
        fades += f"afade=t=in:st=0:d={args.fade_in},"
    if args.fade_out > 0:
        fades += f"afade=t=out:st={max(0.0, kept - args.fade_out)}:d={args.fade_out},"

    # linear=true makes it a single measured gain rather than a compressor riding the track — the
    # dynamics the composer wrote are the point of an ambient bed.
    loudnorm = (f"loudnorm=I={args.lufs}:TP={TRUE_PEAK_CEILING}:linear=true"
                f":measured_I={measured['input_i']}:measured_TP={measured['input_tp']}"
                f":measured_LRA={measured['input_lra']}:measured_thresh={measured['input_thresh']}"
                f":offset={measured['target_offset']}")

    # MANDATORY, not tidiness: loudnorm runs at 192kHz internally for true-peak detection and does NOT
    # resample back, so its output stream really is 192kHz. MGCB's audio reader rejects that with
    # "Failed to open file <name>. Ensure the file is a valid audio file and is not DRM protected." —
    # a message that says nothing about sample rates, which is why this comment exists.
    loudnorm += f",aresample={args.rate}"

    os.makedirs(OUT_DIR, exist_ok=True)
    path = os.path.join(OUT_DIR, args.out + ".ogg")
    run([ffmpeg, "-hide_banner", "-loglevel", "error", "-y", "-i", args.source,
         "-af", trim + fades + loudnorm,
         "-c:a", "libvorbis", "-q:a", str(args.quality), path])

    size = os.path.getsize(path)
    _, out_peak, _ = probe(ffmpeg, path)
    print(f"wrote:  {os.path.relpath(path, ROOT)}  {kept:.3f}s  "
          f"{size / 1024 / 1024:.2f} MB  q{args.quality} (~{size * 8 / kept / 1000:.0f} kbps)  "
          f"peak {out_peak:+.1f} dBFS")
    print(f"        as PCM this would have been {kept * 48000 * 4 / 1024 / 1024:.1f} MB")

    print("\n--- for Content/ATTRIBUTION.md ---")
    print(f"- **`{args.out}.ogg`**")
    if args.source_url:
        print(f"  - Source: {args.source_url}")
    print(f"  - Master: `{os.path.basename(args.source)}` ({duration:.3f}s)")
    print(f"  - Clip: `--start {args.start:g} --end {end:g} --fade-out {args.fade_out:g}` "
          f"({kept:.3f}s kept), loudness-matched to {args.lufs:+.1f} LUFS "
          f"(from {float(measured['input_i']):+.1f}), vorbis q{args.quality}")


if __name__ == "__main__":
    main()
