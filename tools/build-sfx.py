#!/usr/bin/env python3
"""
build-sfx.py — synthesise this game's sound effects as 16-bit mono WAVs.

    python3 tools/build-sfx.py

WHY SYNTHESISE RATHER THAN SOURCE CLIPS
The brief was "only free sounds, and I need to know the origin so I can credit it". Generating them
answers that completely and permanently: the origin is this script, the licence question does not arise,
there is nothing to attribute, and no third-party terms can change later. It also means every sound is
TWEAKABLE — if the coin is too bright, edit a number here and re-run, which is not true of a downloaded
clip.

Licensed material is the other route and sounds richer, which is why some of these have since been
REPLACED by clips (tools/clip-sfx.py) — see Content/ATTRIBUTION.md for which, and `LICENSED`
below for the guard that stops this script overwriting them.

The synthesis is deliberately sfxr-shaped, because that is the palette an 8px pixel-art game wants:
short envelopes over square / triangle / noise, with pitch sweeps. Nothing here is longer than 0.3s —
these play constantly, and length is what turns a sound effect into an irritation.

Everything is deterministic: the noise generator is seeded per sound, so re-running produces byte-identical
files and the repo sees no churn.
"""

import math
import os
import struct
import wave

RATE = 22050          # plenty for short blips, and a quarter the size of 44.1k stereo
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "Gmtk2026.Core", "Content", "Sounds")

# Sounds this script no longer owns: they were replaced by licensed clips (tools/clip-sfx.py), and the
# recipes below are kept only as a fallback. Writing over one would destroy audio that cost money and
# a licence to obtain, replace it with a beep, and report success — so `render` refuses. Names must
# match Content/ATTRIBUTION.md, which is where the replacement is recorded.
LICENSED = {"coin", "chest"}


class Rng:
    """A tiny deterministic LCG, so 'noise' is reproducible across runs and machines."""

    def __init__(self, seed):
        self.state = seed & 0xFFFFFFFF

    def next_float(self):
        self.state = (1103515245 * self.state + 12345) & 0x7FFFFFFF
        return (self.state / 0x3FFFFFFF) - 1.0


def envelope(i, n, attack=0.01, release=0.6):
    """Linear attack into exponential-ish decay, in fractions of the sound's length."""
    t = i / n
    if t < attack:
        return t / attack
    d = (t - attack) / max(1e-6, 1.0 - attack)
    return max(0.0, (1.0 - d)) ** (1.0 / max(1e-6, release) * 1.2)


def square(phase, duty=0.5):
    return 1.0 if (phase % 1.0) < duty else -1.0


def render(name, seconds, fn, volume=0.35):
    if name in LICENSED:
        print(f"  {name}.wav  SKIPPED — a licensed clip owns this sound (see Content/ATTRIBUTION.md)")
        return
    n = int(RATE * seconds)
    samples = []
    for i in range(n):
        v = fn(i, n) * envelope(i, n) * volume
        samples.append(max(-1.0, min(1.0, v)))
    path = os.path.join(OUT, name + ".wav")
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(b"".join(struct.pack("<h", int(s * 32767)) for s in samples))
    print(f"  {name}.wav  {seconds*1000:.0f}ms")


def tone_sweep(f0, f1, duty=0.5, shape=square):
    """A pitch sweep — the workhorse: rising reads as gain, falling as impact."""
    def fn(i, n):
        t = i / n
        f = f0 + (f1 - f0) * t
        return shape(i * f / RATE, duty) if shape is square else shape(i * f / RATE)
    return fn


def noise_burst(seed, tilt=0.0):
    """Filtered noise. `tilt` > 0 darkens over time (a thud), < 0 brightens (a hiss)."""
    rng = Rng(seed)
    state = [0.0]

    def fn(i, n):
        t = i / n
        raw = rng.next_float()
        # One-pole low-pass whose cutoff moves with the envelope, which is what makes noise read as a
        # material (wood, cloth, stone) rather than as static.
        k = max(0.05, min(0.95, 0.55 - tilt * t))
        state[0] += k * (raw - state[0])
        return state[0]
    return fn


def mix(*parts):
    def fn(i, n):
        return sum(p(i, n) for p in parts) / len(parts)
    return fn


def sine(f0, f1):
    def fn(i, n):
        t = i / n
        f = f0 + (f1 - f0) * t
        return math.sin(2 * math.pi * i * f / RATE)
    return fn


def main():
    os.makedirs(OUT, exist_ok=True)
    print(f"writing {os.path.relpath(OUT, ROOT)}")

    # A coin: two quick rising square notes, the classic pickup arpeggio. Bright, tiny.
    def coin(i, n):
        half = n // 2
        f = 988 if i < half else 1319
        return square(i * f / RATE, 0.5)
    render("coin", 0.12, coin, volume=0.22)

    # A chest: a wooden knock (dark noise) under a rising open-up figure, so it reads as a lid.
    render("chest", 0.28, mix(noise_burst(7, tilt=0.8), sine(300, 620)), volume=0.30)

    # The swing: a short airy whoosh. Brightening noise, no tone — a whiff should not sound like a hit.
    render("swing", 0.11, noise_burst(11, tilt=-0.5), volume=0.16)

    # The hit: a hard, falling crack. Noise for the impact, a dropping square for the weight.
    render("hit", 0.10, mix(noise_burst(23, tilt=0.5), tone_sweep(440, 150, 0.5)), volume=0.30)

    # Taking damage: lower and longer than a hit, so it is never mistaken for one you landed.
    render("hurt", 0.20, mix(tone_sweep(300, 90, 0.35), noise_burst(31, tilt=0.7)), volume=0.30)

    # Landing: a soft, very short thud. This plays on every jump, so it is the quietest sound here.
    render("land", 0.08, noise_burst(41, tilt=1.0), volume=0.13)

    # An enemy dying: a falling two-tone with a noise tail — resolution, not impact.
    render("enemy-death", 0.26, mix(tone_sweep(520, 120, 0.25), noise_burst(53, tilt=0.6)), volume=0.26)

    print("done — add each to Content.mgcb (SoundEffect) and see Gameplay/GameSounds.cs")


if __name__ == "__main__":
    main()
