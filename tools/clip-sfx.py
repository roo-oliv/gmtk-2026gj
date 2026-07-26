#!/usr/bin/env python3
"""
clip-sfx.py — cut a portion out of a source WAV and install it as a game sound effect.

    python3 tools/clip-sfx.py SOURCE.wav --out coin --start 59%
    python3 tools/clip-sfx.py SOURCE.wav --envelope          # just look, write nothing

The companion to build-sfx.py: that one SYNTHESISES sounds, this one CLIPS licensed/free ones. Both
land 16-bit mono PCM in Content/Sounds/, which is what Content.mgcb's WavImporter reads.

WHY A SCRIPT AND NOT AN AUDIO EDITOR
The cut is then a recorded, re-runnable fact — the exact region lives in Content/ATTRIBUTION.md
next to the source URL, so "which 0.5s of that track is this?" has an answer months later, and a
different cut is one number away. It also gets three things right that hand-trimming gets wrong:

  * MICRO-FADES. Cutting at an arbitrary sample lands mid-waveform, and the instantaneous jump from
    silence to that value IS a click — audible, and it reads as a broken file rather than as a cut.
    A few milliseconds of ramp at each boundary costs nothing and removes it.
  * ANTI-ALIASED RESAMPLING. Naive rate conversion (drop/duplicate samples, or linear interpolation)
    folds everything above the new Nyquist back down into the audible band as a metallic buzz. Source
    material is routinely 96kHz; the game runs 44.1k. The windowed-sinc kernel below is band-limited
    by construction, so the fold cannot happen.
  * PHASE-CHECKED DOWNMIX. Summing a wide-stereo source to mono can CANCEL rather than combine. The
    downmix measures for it and says so instead of silently handing back a thinner sound.

GAIN IS NOT APPLIED BY DEFAULT. Per-sound balance belongs in Gameplay/GameSounds.cs, which mixes every
sound against how OFTEN it fires — a decision that cannot be made one file at a time.

`--peak` is the exception, and it exists because the game's volume knob only ATTENUATES:
PlaySoundRequest.Volume is [0, 1], so a source that peaks at 0.24 can never play louder than 0.24 no
matter what GameSounds says — about 12dB under everything else, which in practice means inaudible under
the sounds it is layered with. A quiet master has to be raised here or it cannot be mixed at all. Pass
`--peak` only for that reason; do not use it to balance sounds against each other.
"""

import argparse
import math
import os
import struct
import wave

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DIR = os.path.join(ROOT, "Gmtk2026.Core", "Content", "Sounds")

TARGET_RATE = 44100
# 22050 is right for build-sfx.py's square-wave blips (nothing up there to lose) and wrong for a
# recording: a real coin's brightness lives at 10-16kHz, which a 22050 file cuts off entirely.

FADE_IN_MS = 3.0
FADE_OUT_MS = 5.0

# Kernel width in zero crossings each side. 16 is well past the point where more taps stop being
# audible and only cost time; the whole point is that the kernel, not the ratio, sets the bandwidth.
LOBES = 16
CUTOFF_FRACTION = 0.45  # of the LOWER of the two Nyquists — a little guard band below it


# --------------------------------------------------------------------------- reading

def read_wav(path):
    """Any PCM or float WAV -> (channels as lists of floats in [-1,1], rate, description).

    Python's `wave` module refuses WAVE_FORMAT_EXTENSIBLE (fmt tag 0xFFFE) outright, and that is what
    a 24-bit file from a stock library normally is — so the chunks are walked by hand here. 24-bit is
    the case `wave` could not have handled anyway: it has no sample width for it.
    """
    with open(path, "rb") as f:
        data = f.read()
    if data[:4] != b"RIFF" or data[8:12] != b"WAVE":
        raise SystemExit(f"{path}: not a RIFF/WAVE file")

    fmt = pcm = None
    info = {}
    off = 12
    while off + 8 <= len(data):
        cid = data[off:off + 4]
        size = struct.unpack("<I", data[off + 4:off + 8])[0]
        body = data[off + 8:off + 8 + size]
        if cid == b"fmt ":
            fmt = body
        elif cid == b"data":
            pcm = body
        elif cid == b"LIST" and body[:4] == b"INFO":
            p = 4
            while p + 8 <= len(body):
                sid = body[p:p + 4].decode("ascii", "replace")
                ssz = struct.unpack("<I", body[p + 4:p + 8])[0]
                info[sid] = body[p + 8:p + 8 + ssz].rstrip(b"\x00").decode("utf-8", "replace")
                p += 8 + ssz + (ssz & 1)
        off += 8 + size + (size & 1)
    if fmt is None or pcm is None:
        raise SystemExit(f"{path}: missing fmt or data chunk")

    tag, channels, rate = struct.unpack("<HHI", fmt[:8])
    bits = struct.unpack("<H", fmt[14:16])[0]
    if tag == 0xFFFE:  # extensible: the real format is the first 2 bytes of the subformat GUID
        if len(fmt) < 40:
            raise SystemExit(f"{path}: extensible fmt chunk too short for a subformat")
        tag = struct.unpack("<H", fmt[24:26])[0]
    if tag not in (1, 3):
        raise SystemExit(f"{path}: unsupported format tag {tag} (only PCM and IEEE float)")

    width = bits // 8
    frames = len(pcm) // (width * channels)
    out = [[0.0] * frames for _ in range(channels)]
    for c in range(channels):
        col = out[c]
        base = c * width
        stride = width * channels
        if tag == 3 and bits == 32:
            for i in range(frames):
                col[i] = struct.unpack_from("<f", pcm, base + i * stride)[0]
        elif bits == 16:
            for i in range(frames):
                col[i] = struct.unpack_from("<h", pcm, base + i * stride)[0] / 32768.0
        elif bits == 24:
            for i in range(frames):
                o = base + i * stride
                v = pcm[o] | (pcm[o + 1] << 8) | (pcm[o + 2] << 16)
                col[i] = (v - 0x1000000 if v & 0x800000 else v) / 8388608.0
        elif bits == 32:
            for i in range(frames):
                col[i] = struct.unpack_from("<i", pcm, base + i * stride)[0] / 2147483648.0
        elif bits == 8:  # 8-bit PCM is unsigned, unlike every other width
            for i in range(frames):
                col[i] = (pcm[base + i * stride] - 128) / 128.0
        else:
            raise SystemExit(f"{path}: unsupported bit depth {bits}")

    kind = "float" if tag == 3 else "PCM"
    return out, rate, f"{channels}ch {bits}-bit {kind} {rate}Hz {frames / rate:.3f}s", info


# --------------------------------------------------------------------------- processing

def to_mono(channels):
    """Average the channels, and check the average did not cancel them."""
    if len(channels) == 1:
        return channels[0], None
    n = len(channels[0])
    mono = [sum(c[i] for c in channels) / len(channels) for i in range(n)]
    # Compare the downmix's energy against the loudest single channel's. A true stereo pair of the
    # same event lands near 1.0; anti-phase content collapses toward 0 and the sound goes thin.
    def rms(xs):
        return math.sqrt(sum(x * x for x in xs) / max(1, len(xs)))
    best = max(rms(c) for c in channels)
    ratio = rms(mono) / best if best > 0 else 1.0
    return mono, ratio


def resample(samples, src_rate, dst_rate):
    """Windowed-sinc resampling. Returns `samples` untouched when the rates already match."""
    if src_rate == dst_rate:
        return samples
    cutoff = CUTOFF_FRACTION * min(src_rate, dst_rate)   # Hz
    fc = cutoff / src_rate                               # cycles per source sample
    half_width = LOBES / (2.0 * fc)                      # source samples each side
    step = src_rate / dst_rate
    n_src = len(samples)
    n_out = int(n_src / step)
    out = [0.0] * n_out
    for k in range(n_out):
        centre = k * step
        i0 = max(0, int(math.ceil(centre - half_width)))
        i1 = min(n_src - 1, int(math.floor(centre + half_width)))
        acc = 0.0
        wsum = 0.0
        for i in range(i0, i1 + 1):
            t = i - centre
            x = 2.0 * fc * t
            sinc = 1.0 if x == 0.0 else math.sin(math.pi * x) / (math.pi * x)
            # Blackman window over the kernel's own support, not the signal's.
            u = 0.5 * (1.0 + t / half_width)
            w = 0.42 - 0.5 * math.cos(2 * math.pi * u) + 0.08 * math.cos(4 * math.pi * u)
            g = sinc * w
            acc += samples[i] * g
            wsum += g
        # Per-output normalisation: the kernel straddles a different fraction of the grid at every
        # output position, and without this the gain wobbles (and the clip's edges fade).
        out[k] = acc / wsum if wsum != 0 else 0.0
    return out


def normalise(channels, target_peak):
    """Scale so the loudest sample across ALL channels lands on `target_peak`. Returns the gain.

    One gain for every channel, never per-channel: scaling a stereo pair independently moves the
    stereo image, which on a music bed is audible as the mix drifting sideways.

    Uniform, so nothing about the sound's shape changes — including the fades, which is why this runs
    before them. It does raise the noise floor by the same factor: fine for a clean studio master,
    not a way to rescue a noisy one.
    """
    peak = max((max((abs(s) for s in c), default=0.0) for c in channels), default=0.0)
    if peak <= 0.0:
        return 1.0
    gain = target_peak / peak
    for c in channels:
        for i in range(len(c)):
            c[i] *= gain
    return gain


def apply_fades(channels, rate, fade_in_ms, fade_out_ms):
    """Linear ramps at both edges.

    Milliseconds at the low end (a few) exist to kill the click of cutting mid-waveform. SECONDS at the
    high end are a different job: a looping ambient bed fades out so the wrap back to its start is a
    transition rather than a splice. Both are the same ramp; only the length carries the intent.
    """
    n = len(channels[0])
    fi = min(int(rate * fade_in_ms / 1000.0), n // 2)
    fo = min(int(rate * fade_out_ms / 1000.0), n // 2)
    for c in channels:
        for i in range(fi):
            c[i] *= i / fi
        for i in range(fo):
            c[n - 1 - i] *= i / fo
    return channels


def write_wav(path, channels, rate):
    """16-bit PCM, interleaved. `channels` is a list of equal-length sample lists."""
    clipped = 0
    n = len(channels[0])
    frames = bytearray()
    for i in range(n):
        for c in channels:
            v = int(round(c[i] * 32767.0))
            if v > 32767:
                v, clipped = 32767, clipped + 1
            elif v < -32768:
                v, clipped = -32768, clipped + 1
            frames += struct.pack("<h", v)
    with wave.open(path, "wb") as w:
        w.setnchannels(len(channels))
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes(bytes(frames))
    return clipped


# --------------------------------------------------------------------------- reporting

def envelope(samples, rate, bucket_ms=10.0, width=56, total_seconds=None, label_pct=True):
    bucket = max(1, int(rate * bucket_ms / 1000.0))
    total = total_seconds if total_seconds else len(samples) / rate
    lines = []
    for b0 in range(0, len(samples), bucket):
        peak = max(abs(s) for s in samples[b0:b0 + bucket])
        t = b0 / rate
        pct = f"{100.0 * t / total:5.1f}" if label_pct else "     "
        lines.append(f"  {t:5.2f}s {pct}  {peak:5.3f}  {'#' * int(peak * width)}")
    return "\n".join(lines)


def parse_position(text, frames, rate):
    """'59%' | '0.767s' | '767ms' | '73632' (frames) -> a frame index."""
    t = text.strip().lower()
    if t.endswith("%"):
        return int(round(frames * float(t[:-1]) / 100.0))
    if t.endswith("ms"):
        return int(round(rate * float(t[:-2]) / 1000.0))
    if t.endswith("s"):
        return int(round(rate * float(t[:-1])))
    return int(t)


def main():
    ap = argparse.ArgumentParser(description="Clip a source WAV into a game sound effect.")
    ap.add_argument("source")
    ap.add_argument("--out", help="sound name (writes Content/Sounds/<name>.wav)")
    ap.add_argument("--start", default="0%", help="cut start: 59%%, 0.767s, 767ms, or a frame index")
    ap.add_argument("--end", default="100%", help="cut end, same forms as --start")
    ap.add_argument("--rate", type=int, default=None,
                    help=f"output rate (default {TARGET_RATE}, or the SOURCE rate when --stereo is "
                         f"given: resampling minutes of music in pure Python is not practical, and a "
                         f"SoundEffect carries its own rate so it need not match the bank)")
    ap.add_argument("--fade-in", type=float, default=FADE_IN_MS, metavar="MS")
    ap.add_argument("--fade-out", type=float, default=FADE_OUT_MS, metavar="MS")
    ap.add_argument("--peak", type=float, default=None, metavar="0..1",
                    help="normalise to this peak — ONLY for a master too quiet to be mixed by "
                         "GameSounds' volume, which can only attenuate. See the module docstring.")
    ap.add_argument("--stereo", action="store_true",
                    help="keep both channels. For a MUSIC bed, where mono discards the width that is "
                         "most of the point; effects stay mono (half the bytes, and a game SFX is a "
                         "point event anyway).")
    ap.add_argument("--bucket", type=float, default=10.0, metavar="MS",
                    help="envelope bucket size; raise it for long files (10ms over 2 minutes is 12000 "
                         "rows of noise)")
    ap.add_argument("--source-url", default="", help="recorded in the printed attribution stanza")
    ap.add_argument("--envelope", action="store_true", help="print the SOURCE envelope and exit")
    args = ap.parse_args()

    channels, rate, described, info = read_wav(args.source)
    frames = len(channels[0])
    print(f"source: {os.path.basename(args.source)}")
    print(f"        {described}")
    for key, label in (("INAM", "title"), ("ICOP", "copyright"), ("IART", "artist"),
                       ("ICMT", "comment")):
        if info.get(key):
            print(f"        {label}: {info[key]}")

    mono, ratio = to_mono(channels)
    if ratio is not None:
        note = "" if ratio > 0.7 else "  <== channels partly CANCEL; check the result sounds full"
        print(f"        downmix retains {ratio * 100:.0f}% of the loudest channel's level{note}")

    out_rate = args.rate if args.rate else (rate if args.stereo else TARGET_RATE)

    if args.envelope:
        print(f"\nsource envelope ({args.bucket:g}ms peaks, {frames / rate:.3f}s total):")
        print(envelope(mono, rate, bucket_ms=args.bucket))
        return

    if not args.out:
        raise SystemExit("--out is required unless --envelope is given")

    a = parse_position(args.start, frames, rate)
    b = parse_position(args.end, frames, rate)
    a = max(0, min(a, frames))
    b = max(a, min(b, frames))
    print(f"\ncut:    {args.start} .. {args.end}  =  frames {a}..{b}  "
          f"({a / rate:.4f}s .. {b / rate:.4f}s, {(b - a) / rate:.4f}s kept)")

    out = [c[a:b] for c in channels] if args.stereo else [mono[a:b]]
    if out_rate != rate:
        out = [resample(c, rate, out_rate) for c in out]
    gain = None
    if args.peak is not None:
        gain = normalise(out, args.peak)
        print(f"gain:   x{gain:.2f} ({20 * math.log10(gain):+.1f} dB) to reach peak {args.peak:g}")
    out = apply_fades(out, out_rate, args.fade_in, args.fade_out)

    os.makedirs(OUT_DIR, exist_ok=True)
    path = os.path.join(OUT_DIR, args.out + ".wav")
    clipped = write_wav(path, out, out_rate)
    peak = max(max((abs(s) for s in c), default=0.0) for c in out)
    seconds = len(out[0]) / out_rate
    print(f"wrote:  {os.path.relpath(path, ROOT)}  "
          f"{len(out)}ch 16-bit PCM {out_rate}Hz {seconds:.3f}s  peak {peak:.3f}  "
          f"{os.path.getsize(path) / 1024 / 1024:.2f} MB")
    if clipped:
        print(f"        WARNING: {clipped} samples hit full scale and were clamped")

    print(f"\nresult envelope ({args.bucket:g}ms peaks):")
    print(envelope(out[0], out_rate, bucket_ms=args.bucket, label_pct=False))

    # The stanza for Content/ATTRIBUTION.md — printed rather than written, because the file is
    # prose meant to be read at credits time, not a generated table.
    print("\n--- for Content/ATTRIBUTION.md ---")
    print(f"- **`{args.out}.wav`** — {info.get('INAM', '(title unknown)')}")
    if args.source_url:
        print(f"  - Source: {args.source_url}")
    if info.get("ICOP"):
        print(f"  - Rights: {info['ICOP']}")
    print(f"  - Master: {described}")
    gain_note = (f"normalised to peak {args.peak:g} (x{gain:.2f})" if gain is not None
                 else "no gain change")
    channel_note = "kept stereo" if args.stereo else "downmixed to mono"
    rate_note = f"resampled to {out_rate}Hz" if out_rate != rate else f"kept at {out_rate}Hz"
    print(f"  - Clip: `--start {args.start} --end {args.end}` "
          f"(source frames {a}..{b}), {channel_note}, {rate_note}, "
          f"{args.fade_in:g}ms/{args.fade_out:g}ms fades, {gain_note}")


if __name__ == "__main__":
    main()
