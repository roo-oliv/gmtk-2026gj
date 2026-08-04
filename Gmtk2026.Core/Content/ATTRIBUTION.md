# Audio attribution

Where every sound and track in this game came from, so the credits can be written from a record rather
than from memory. **Add the entry when you add the audio**, not later: a 0.5s clip is unidentifiable once
you have forgotten which track it was cut from, and a stock library's search will not find it for you.

Three origins, and the difference matters for what may be redistributed:

| Origin | Tool | Where | Redistributable |
| --- | --- | --- | --- |
| Synthesised for this game | `tools/build-sfx.py` | `Sounds/*.wav` | Freely — we made them |
| Licensed effects, clipped | `tools/clip-sfx.py` | `Sounds/*.wav` | **No** — licensed for use *in the game*, not as assets |
| Licensed music, clipped | `tools/clip-music.py` | `Music/*.ogg` | **No** — same, and these are whole tracks |

`Gameplay/GameSounds.cs` is the code-side surface (keys and volumes); this file is the provenance side.
An entry here should let someone re-derive the exact file: source, master format, and the clip region as
tool arguments.

Effects are `SoundEffect`s (decoded PCM, `PlaySoundRequest`). Music is `Song`s (compressed, streamed via
`MediaPlayer`), for a reason spelled out under Music below.

---

## Licensed — Epidemic Sound

Used under Rodrigo Oliveira's Epidemic Sound subscription. Epidemic Sound does not generally require
attribution, so the credits below are courtesy rather than obligation — but the *record* is not optional,
because "which licence covers this file?" must stay answerable.

The effects are anonymous library recordings; the four music tracks are **Jon Björk's** work, and that is
the entry most worth carrying into the credits.

### Effects

- **`coin.wav`** — "Objects, Coin, Money, Coins In Hand, Movement"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/42a3c5e1-d2c6-4a94-94e8-b2307d599f90/
  - Rights: Epidemic Sound (the master's embedded `ICOP`; its `ICMT` reads `No TDM`, Epidemic's
    text-and-data-mining reservation — noted because it travels with the file)
  - Master: `ES_Objects, Coin, Money, Coins In Hand, Movement - Epidemic Sound.wav`,
    2ch 24-bit PCM 96000Hz 1.300s
  - Clip: `python3 tools/clip-sfx.py "<master>" --out coin --start 59%` — source frames
    73632..124800, downmixed to mono, resampled to 44100Hz, 3ms/5ms edge fades, **no gain change**
    (volume is `GameSounds.CoinVolume`)
  - Note: the coin body starts **121ms into the clip**; the first 121ms is quiet coin-handling
    noise. Cutting at `--start 67%` instead lands on the transient if that pre-roll ever reads as lag.

- **`chest-pay.wav`** — "Objects, Coin, Money, Coins, Drop Into Purse Or Wallet"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/e1108182-2347-476d-9d6a-4d5f71b73803/
  - Rights: Epidemic Sound (embedded `ICOP`; `ICMT` reads `No TDM`)
  - Master: `ES_Objects, Coin, Money, Coins, Drop Into Purse Or Wallet - Epidemic Sound.wav`,
    2ch 24-bit PCM 96000Hz 0.408s
  - Clip: `python3 tools/clip-sfx.py "<master>" --out chest-pay` — the whole track, downmixed to mono,
    resampled to 44100Hz, 3ms/5ms edge fades, **no gain change** (volume is `GameSounds.ChestPayVolume`)
  - Note: the audible event ends at 230ms; the remaining 178ms is silence, kept only because trimming it
    changes nothing you can hear. The downmix retains 87% of the loudest channel (a wide stereo image
    collapsing slightly, not cancellation).
  - Plays layered under the synthesised `chest.wav` on the same `ChestOpened` message — see
    `GameSounds.ChestPay`.

- **`chest-open.wav`** — "Magic, Spell, Cold, Whoosh 04"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/c6d6881d-721e-48a0-9ddd-182595e769da/
  - Rights: Epidemic Sound (embedded `ICOP`; `ICMT` reads `No TDM`)
  - Master: `ES_Magic, Spell, Cold, Whoosh 04 - Epidemic Sound.wav`, 2ch 24-bit PCM 96000Hz **5.756s**
  - Clip: `python3 tools/clip-sfx.py "<master>" --out chest-open --end 1.4s --peak 0.9` — source frames
    0..134400, downmixed to mono, resampled to 44100Hz, 3ms/5ms edge fades, **normalised +11.3 dB (x3.67)**
  - Why normalised, when nothing else here is: the master peaks at **0.242**, and
    `PlaySoundRequest.Volume` only attenuates — so at any `GameSounds` setting this sound could never
    exceed 24% amplitude, roughly 12dB under the sounds it plays with. A quiet master has to be raised at
    bake time or it cannot be mixed at all. The noise floor rose by the same factor; the master is clean
    enough that this is inaudible.
  - Why 1.4s of 5.756s: everything audible is over by ~1.0s and the rest is a 4.8s tail below 0.005
    (under 0.019 even after the boost). The chest ceremony itself is only 0.595s.
  - Starts on the chest's **third animation frame**, not on `ChestOpened` — `SoundEffectsSystem.Update`
    watches the sprite's `FrameIndex` for `ChestSprites.OpenSoundFrame`.

- **`chest.wav`** — "Objects, Household, Clothing, Item On Hanger, Put Into Wardrobe"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/9eaeba85-bea9-4107-ba21-bd29c471bc64/
  - Rights: Epidemic Sound (embedded `ICOP`; `ICMT` reads `No TDM`)
  - Master: `ES_Objects, Household, Clothing, Item On Hanger, Put Into Wardrobe - Epidemic Sound.wav`,
    2ch 24-bit PCM 96000Hz 0.919s
  - Clip: `python3 tools/clip-sfx.py "<master>" --out chest` — the whole track, downmixed to mono,
    resampled to 44100Hz, 3ms/5ms edge fades, **no gain change** (volume is `GameSounds.ChestVolume`)
  - **Replaced the synthesised `chest.wav`** (a wooden knock under a 300–620Hz rise). Four contacts at
    ~150 / 200 / 350 / 500ms, done by 600ms — a sequence of clatter rather than one knock, which is why it
    reads as a lid.
  - Its first 140ms are near-silent, and that is load-bearing here rather than a defect: `chest-pay` owns
    the moment of payment at 0ms, so this arrives after it instead of on top of it. If the cascade is ever
    retimed, that pre-roll is the thing to trim.

- **`flame-collect.wav`** — "Fire, Misc, Cigarette, Cigar, Burn 04"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/9265c71e-5730-4da3-baad-17c84526ab18/
  - Rights: Epidemic Sound (embedded `ICOP`; `ICMT` reads `No TDM`)
  - Master: `ES_Fire, Misc, Cigarette, Cigar, Burn 04 - Epidemic Sound.wav`, 2ch 24-bit 96000Hz 1.568s
  - Clip: `--out flame-collect --end 0.9s` — mono, 44100Hz, 3ms/5ms fades, no gain change
  - Plays at the moment a blue fire is TOUCHED. The flame itself is not credited until its specks reach
    the HUD (`FlameFlightSystem`), so this sound and the count deliberately happen at different times.

- **`flame-ignite.wav`** — "Fire, Ignite, Gas, Flame, Small 01"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/90b8f5f8-ae45-4c23-bbb3-0723820fac45/
  - Rights: Epidemic Sound (embedded `ICOP`; `ICMT` reads `No TDM`)
  - Master: `ES_Fire, Ignite, Gas, Flame, Small 01 - Epidemic Sound.wav`, 2ch 24-bit 96000Hz 0.230s
  - Clip: the whole track — mono, 44100Hz, 3ms/5ms fades, no gain change
  - One per flame actually SPENT in a heal (`FlameConsumed`), i.e. per blue turning red. Never for a
    flame that was mid-burn when the key came up.

- **`flame-burn.wav`** — "Fire, Burst, Flare Up, Grainy Flames, Moving"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/4f390adb-bc1c-470b-bc74-d0b7855ce9a1/
  - Rights: Epidemic Sound (embedded `ICOP`; `ICMT` reads `No TDM`)
  - Master: `ES_Fire, Burst, Flare Up, Grainy Flames, Moving - Epidemic Sound.wav`, 2ch 24-bit 96000Hz 5.437s
  - Clip: `--out flame-burn --start 0.15s --end 2.15s --fade-in 12 --fade-out 12` — the sustained middle
    of the burn, mono, 44100Hz, no gain change
  - **The only LOOPING sound effect in the game**, hence the only one on an `AudioSourceComponent`
    instead of a fire-and-forget `PlaySoundRequest`: a one-shot has no handle to stop when the key comes
    up. It runs while flames are actually being consumed and stops on either refusal — a fire roaring
    through "you are already full" would say the heal was working.
  - Why 0.15–2.15s of 5.437s: the master's strong sustained region. Consuming lasts at most ~1.5s
    (a stock of 5 at 0.3s each), so the loop point is rarely reached; the 12ms edge fades exist so that
    when it is, the wrap is not a click.

- **`heal-denied.wav`** — "User Interface, Alert, Notification, Video Game, Negative, Denied, Error"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/2c9bd6e5-d7db-4730-afbd-d6eeefb5492d/
  - Rights: Epidemic Sound. **This master carries no `LIST`/`INFO` chunk** (it is an edited export, per the
    `0000-0176` in its filename), so unlike every other entry here the title and rights are taken from the
    filename and the URL rather than read out of the file. Worth knowing if it is ever re-derived.
  - Master: `ES_User Interface, Alert, Notification, Video Game, Negative, Denied, Error - Epidemic Sound
    - 0000-0176.wav`, 2ch 24-bit 96000Hz 0.176s
  - Clip: `--out heal-denied --peak 0.85` — the whole track (already trimmed at source), mono, 44100Hz,
    **normalised +4.7 dB (x1.72)**: the master peaks at 0.496, which would have capped it ~6dB under the
    sounds it plays beside, and `PlaySoundRequest.Volume` only attenuates.
  - Answers `HealDenied` — published ONCE per attempt on the frame a refusal begins, not once per frame.
    Only the not-enough-flames refusal sounds; full hearts answers by shaking. A refusal that lands while a
    won heart is still flashing is swallowed, so a success never gets an error tone stacked on it.

- **`heal-success.wav`** — "Magic, Shimmer, Potion Of Healing, Consume, Full HP, Positive 06"
  - Source: https://www.epidemicsound.com/sound-effects/tracks/6d567cb6-ddff-4bd6-8e45-fa575d8b5cfc/
  - Rights: Epidemic Sound (embedded `ICOP`; `ICMT` reads `No TDM`)
  - Master: `ES_Magic, Shimmer, Potion Of Healing, Consume, Full HP, Positive 06 - Epidemic Sound.wav`,
    2ch 24-bit 96000Hz 3.682s
  - Clip: `--out heal-success --end 1.6s --peak 0.8` — mono, 44100Hz, **normalised +17.7 dB (x7.63)**
  - The biggest boost in the bank, and it needed it: the master peaks at **0.117**, so at any `GameSounds`
    volume it would have played at 12% amplitude — inaudible beside everything else. A 24-bit master has the
    headroom for it. Trimmed at 1.6s because the audible shimmer is over by ~1.2s.
  - Answers `HeartRestored`, layering over the fourth `flame-ignite`: the ignite is the flame going out,
    this is the heart arriving.

### Music — all four tracks by Jon Björk

> **The `.ogg` files are NOT in the repository.** They are licensed Epidemic Sound masters, and this
> repo is public — the licence covers shipping them inside the game, not redistributing the audio as
> source. `.gitignore` excludes `Content/Music/*.ogg`.
>
> **A fresh clone still builds and runs.** It used not to: `Content.mgcb` has a `#begin Music/<name>.ogg`
> block for each track and MGCB hard-fails on a missing input, so a clone hit five
> `The source file '…ambient-calm.ogg' does not exist!` errors and could not build the content at all —
> the project was unusable by anyone but its owner. `Content/MusicPlaceholders.targets` now copies
> `tools/placeholder-track.ogg` (2s of silence we generated, `tools/build-placeholder-track.py`) over any
> absent track, warns **GMTK0001** naming each one on every build, and never touches a real file. The
> game runs silent where that track would have played; `tools/publish-itch.sh` refuses to package a tree
> with a placeholder in it.
>
> To restore the real audio, take the masters listed below and re-run `tools/clip-music.py` with the exact
> arguments recorded for each track — the tool is deterministic, so the result is byte-identical to what
> shipped, and the next build picks it up over the placeholder.


These are **`Song`s, not `SoundEffect`s**: committed as `.ogg` under `Content/Music/`, built by
`OggImporter` + `SongProcessor`, streamed at runtime through `MediaPlayer` (`Gameplay/IMusicPlayer.cs`,
driven by `AmbientMusicSystem`). Stereo 16-bit PCM costs **5.76 MB per minute**, so these 7.5 minutes as
`SoundEffect`s would have been **82.6 MB** of content in a game whose whole web build is 19 MB. As Songs
they are **6.7 MB**. Baked with `tools/clip-music.py`.

**Jon Björk is the one named artist in this game.** If the credits name anybody, it is him.

Two things that apply to all four, and to any track added later:

- **Loudness-matched to −18 LUFS (EBU R128), not peak-matched.** Their masters measured −20.1, −15.2,
  −18.7 and −14.9 LUFS — a 5.2 LUFS spread. Peak-matching would have made each cycle boundary a volume
  jump as much as a music change. This is why one `GameSounds.AmbientVolume` can govern all of them.
  **Bake new tracks the same way** or they will not sit with these.
- **Trailing silence is trimmed.** Every adapted master ended with 2–10s of silence, which inside a
  looping bed is not a rest, it is a gap. Each `--end` below is where the audio actually stops.

| File | Track | Cycle | Kept | Built |
| --- | --- | --- | --- | --- |
| `ambient-calm.ogg` | Untamed Tides | 0 — no multiplier yet | 63.0s | 1.06 MB |
| `ambient-storm.ogg` | Storm Rising | 1 — first multiplier | 116.4s | 1.89 MB |
| `ambient-chaos.ogg` | Chaotic Collusion | 2 — second | 101.2s | 1.62 MB |
| `ambient-war.ogg` | The Great War | 3 and beyond | 150.2s | 2.42 MB |

- **`ambient-calm.ogg`** — "Untamed Tides" (ISRC `SE5Q51815638`)
  - Source: https://www.epidemicsound.com/music/tracks/3da7be6f-38ee-3474-bd3e-8f307a068f1b/
  - Master: `ES_Untamed Tides - Jon Bjork.wav`, 2ch 24-bit 48kHz, 115.000s
  - Clip: `--end 63 --fade-out 5` — measured −20.1 LUFS
  - Why 1:03: the first minute is the quiet ambient section; at **64s the track opens up** into something
    that is not a background bed. This is the only cut that lands mid-phrase, which is why its fade is
    **5s** where the others are 0.5s — the tail was the loudest part of the kept region, so it dips into
    the quiet opening rather than splicing onto it.

- **`ambient-storm.ogg`** — "Storm Rising"
  - Source: https://www.epidemicsound.com/music/tracks/5013f7ab-6c62-3f91-8be3-f97060302f6d/
  - Master: `ES_Storm Rising - Jon Bjork - Adapted 2026-07-26 at 06.30.50 UTC.wav`, 2ch 16-bit 48kHz, 126.090s
  - Clip: `--end 116.4 --fade-out 0.5` — measured −15.2 LUFS; **8.9s of trailing silence removed**

- **`ambient-chaos.ogg`** — "Chaotic Collusion"
  - Source: https://www.epidemicsound.com/music/tracks/7467a901-7e69-3dc8-b244-7875db0581b8/
  - Master: `ES_Chaotic Collusion - Jon Bjork - Adapted 2026-07-26 at 06.41.41 UTC.wav`, 2ch 16-bit 48kHz, 108.000s
  - Clip: `--end 101.2 --fade-out 0.5` — measured −18.7 LUFS; **6.7s of trailing silence removed**

- **`ambient-war.ogg`** — "The Great War"
  - Source: https://www.epidemicsound.com/music/tracks/c47590b2-ca0a-38f4-851d-407e65753702/
  - Master: `ES_The Great War - Jon Bjork - Adapted 2026-07-26 at 06.44.35 UTC.wav`, 2ch 16-bit 48kHz, 153.920s
  - Clip: `--end 150.2 --fade-out 0.5` — measured −14.9 LUFS; **2.7s of trailing silence removed**
  - Held for every cycle past the third: `AmbientMusicSystem` clamps rather than wrapping, because a long
    run should keep the most intense bed and silence would read as a bug.

- **`battle-necromancer.ogg`** — "Escalation"
  - Source: https://www.epidemicsound.com/music/tracks/f7257e44-d4c6-305b-9a48-fefd57788d1d/
  - Master: `ES_Escalation - Jon Bjork.wav`, 97.360s
  - Clip: `--end 93.5 --fade-out 0.5 --rate 44100` — measured -16.2 LUFS, matched to -18.0; **3.9s of
    trailing silence removed** (inside a loop that is a gap, not a rest)
  - Not a biome bed: this one plays only while the Necromancer's lifebar is up, and the biome ambient
    resumes the moment she walks out of his range.

## Synthesised — `tools/build-sfx.py`

No attribution owed and no third-party terms to track: the origin is a script in this repo, every
sound is deterministic (re-running is byte-identical), and each is a number away from being retuned.
Credit line if one is wanted at all: *"Sound effects generated procedurally for this game."*

- **`swing.wav`** — brightening noise whoosh, no tone (a whiff should not sound like a hit)
- **`hit.wav`** — noise crack over a falling square
- **`hurt.wav`** — lower and longer than `hit`, so it is never mistaken for one you landed
- **`land.wav`** — soft short thud; the quietest sound here, because it plays on every jump
- **`enemy-death.wav`** — falling two-tone with a noise tail

`build-sfx.py` still holds the recipes for a synthesised `coin` and `chest`, but **will not overwrite the
licensed ones** — its `LICENSED` set refuses to write any sound listed above. Re-running it is safe.

---

## Masters are deliberately NOT in this repo — and the music is a judgement call

This repository is **public**. A licensed master sitting in it is redistribution of the asset, which
the licence does not cover — so masters stay in local storage (`~/Downloads`, or wherever you keep
them) and only the short in-game clip is committed. The entries above record enough to re-cut from a
fresh download if a master is ever lost.

The **effects** are fractions of a second, which makes committing them unremarkable. The **music is
different in kind**: `Music/*.ogg` is ~9.9 MB of four essentially complete Jon Björk tracks, at 192kbps,
sitting downloadable in a public repository. That is a much closer thing to redistributing the asset than a
0.5s wardrobe clatter is, and it is worth a deliberate decision rather than drifting into it. The
alternative is one line — gitignore `Gmtk2026.Core/Content/Music/*.ogg` — at the cost that a fresh clone
builds silent until someone re-runs `clip-music.py` against the masters. Everything needed to do that is
recorded above.

That is the decision that was taken. The cost turned out to be worse than "builds silent" — MGCB fails on
a missing input, so it was "does not build" — which is what `Content/MusicPlaceholders.targets` exists to
correct: it stands 2s of our own silence in for an absent track and warns GMTK0001 about it on every
build. The clone builds and plays; only the music is missing, loudly.
