# Scene staging and frame capture

How to put the game into a chosen situation on the first frame, film it at 60 fps, and turn the
result into a GIF — without playing for twenty minutes first, and without rediscovering any of the
traps below.

Everything here is **off unless an environment variable turns it on**, and "off" means *absent from
the pipeline* rather than *registered and inert*: with the variables unset neither the staging system
nor the capture system is constructed at all, so a shipped run cannot stage or capture anything.

| Variable | Values | What it does |
| --- | --- | --- |
| `MONODREAMS_SCENE_STAGE` | `boss` · `chest` · `inventory` · `loaded` | Stages a named scene once, a few frames in |
| `MONODREAMS_SCREENSHOT` | `1` (or `png`) · `raw` | PNG verification shots, or raw frames for video |
| `MONODREAMS_SCREENSHOT_INTERVAL` | seconds (`0` = every frame) | Overrides either mode's interval |
| `MONODREAMS_SCREENSHOT_MAX_FRAMES` | frame count | Stops capturing after N frames — **use this with `raw`** |
| `MONODREAMS_DEBUG_DIR` | a path | Where the log, the replay plan and the frames live |
| `MONODREAMS_SEED` | integer | Pins the generated world, so a take is repeatable |

Code: [`Gmtk2026.Core/Gameplay/Systems/SceneStagingSystem.cs`](../Gmtk2026.Core/Gameplay/Systems/SceneStagingSystem.cs),
[`Gmtk2026.Core/MonoDreams/debug/System/ScreenshotCaptureSystem.cs`](../Gmtk2026.Core/MonoDreams/debug/System/ScreenshotCaptureSystem.cs),
[`tools/frames-to-gif.py`](../tools/frames-to-gif.py). Registration is in
`Gmtk2026.Core/Screens/GameplayScreen.cs` (`logic.stage` and `screenshots`).

---

## The scenes

```bash
MONODREAMS_SCENE_STAGE=boss dotnet run --project Gmtk2026.Desktop
```

### `boss`

Her beside the Necromancer with a loaded spell build, and a fight that will survive being filmed.

* **The build**, granted as real items: `+4` flat hearts and `+4` flame slots with a `x1.25` flame
  multiplier (**9 hearts, 12 flame slots** — visibly wider rows than a real run's), **4 orbiting
  fires**, **4 seekers**, plus sword damage, attack speed, crit and heal speed. The pools come up
  full except for two deliberately empty flame slots (see below).
* **He is padded to `x8` his base health** (60 → 480). A stacked spell build does about 10 dps, so an
  unpadded fight is over in five seconds; padded it is about forty-five, which is a take.
* **Eight nearby bodies are relocated onto her floor** at ±96, ±136, ±176, ±216 px and hardened to
  countdown tier 3 (the tint comes free — `EnemyBehaviorSystem` paints `Palette.EnemyTier(Tier)`
  every frame). Skeletons stand, skulls hover.
* **22 coins and 5 blue flames on the floor**, thrown and placed through the same messages the game
  itself uses, so they are the real objects.
* She is placed **132 px from him**, always on whichever side of him the floor has more room.

### `chest`

Her standing at the nearest unopened **diamond (`H`) chest**, 30 px from its base — inside
`PlayerTuning.InteractRadius` (70) — with `cost + 15` coins, so the balloon reads black (affordable)
and `E` opens it immediately. Which spot holds the diamond is rolled per run, so pin
`MONODREAMS_SEED` to film the same one twice. With no diamond dealt anywhere it stages the nearest
chest of any tier and says so in the log.

### `inventory`

**One copy of every item in the game** (37 of them) plus a second copy of every third one, so the
grid shows stacks as well as variety, and the page raised on the Inventory tab. `Esc` closes it and
the staged run plays on.

Pool-widening items (`MaxHearts`, `HeartsMult`, `MaxFlames`, `FlamesMult`) are deliberately **never
duplicated**: they stack multiplicatively at the top of the table, and one extra copy of each took
the row to **48 hearts** — a strip 1728 px wide across a 1280 px screen. One copy of everything is
already 17 hearts and 16 flame slots, which is as wide as both rows can be drawn.

### `loaded`

A broad, generous build (40 items across every stat) dropped into **otherwise normal play** — the
only scene that does *not* arm the run, relocate anything, or suppress the countdown ceremony. She
still starts in the tutorial and walks out of it herself. This is the one for feel-testing item
stacking.

### Notes that apply to all of them

* Staging happens **once, at boot**. A staged run is not a normal run: press `R` and the reset wipes
  the loadout back to a real start. Re-launch to re-stage.
* A staged boss fight is a **real fight** — she can die. Capture promptly.
* A mistyped scene name is an **error that stages nothing**, never a silent fallback: a typo
  otherwise looks exactly like a broken harness.
* The coin litter publishes `EnemyStruck`, so you will hear two hit sounds at stage time. That is the
  cost of the coins being real coins.

---

## Capture modes

### `MONODREAMS_SCREENSHOT=1` — PNGs (unchanged)

One PNG every 0.5 s into the debug directory, encoded off the main thread, with camera position, zoom
and player pose in the filename so a shot can be mapped to world coordinates. This is the mode for
*verifying* something, and the right one almost always.

**It cannot keep up with the game.** Encoding a 1280x720 PNG costs far more than a 16.6 ms frame, so
capturing every frame drags the game to ~15-26 fps and the "video" is of a game in slow motion.

### `MONODREAMS_SCREENSHOT=raw` — raw RGBA, every frame

One uncompressed **RGBA8888** blob per frame, written synchronously, named so the directory is
self-describing and needs no manifest:

```
raw_<counter:06>_<width>x<height>_<milliseconds:08>.rgba
```

Measured on this game at 1280x720 during a staged boss fight (332 enemies, Release): **~57 fps
sustained**, ~200 MB/s. Everything PNG mode does that costs anything is skipped, and each omission
matters: no encode, **no staging `Texture2D`** and therefore no 3.5 MiB upload per frame, and no
distinct-colour pass over 921,600 pixels. What is left is `GetBackBufferData`, one reinterpreting
memcpy (`MemoryMarshal.AsBytes` over the pixel span — a per-pixel conversion loop would cost more
than the rest put together), and the write.

The write is **synchronous on purpose**: a background writer cannot keep up with the producer, and a
queue of 3.5 MiB buffers is how a capture ends in an OOM instead of a video.

#### Disk cost — read this before you start one

| | |
| --- | --- |
| One frame at 1280x720 | **3.5 MiB** |
| One second at 60 fps | **~211 MiB** |
| A 10-second take | **~2.1 GB** |
| A 20-second take | **~4.2 GB** |

So: **always pass `MONODREAMS_SCREENSHOT_MAX_FRAMES`** (600 frames is ten seconds), always capture
into a scratch directory, and delete it once the GIF exists. The system logs its running total every
120 frames and stops itself cleanly if the disk fills.

---

## Recording a take

```bash
SCRATCH=/tmp/take
mkdir -p "$SCRATCH"

# 1. Optional: a scripted input plan, so the take is repeatable and the game exits on its own.
cat > "$SCRATCH/input_replay.json" <<'JSON'
{ "description": "boss take", "commands": [
  { "action": "right",  "type": "press",   "time": 1.0 },
  { "action": "right",  "type": "release", "time": 1.6 },
  { "action": "attack", "type": "press",   "time": 1.8 },
  { "action": "attack", "type": "release", "time": 1.9 },
  { "action": "jump",   "type": "press",   "time": 3.0 },
  { "action": "jump",   "type": "release", "time": 3.2 } ] }
JSON

# 2. Capture. Release, so the frame budget is the game's and not the debugger's.
MONODREAMS_DEBUG_DIR="$SCRATCH" \
MONODREAMS_SEED=42 \
MONODREAMS_SCENE_STAGE=boss \
MONODREAMS_SCREENSHOT=raw \
MONODREAMS_SCREENSHOT_MAX_FRAMES=600 \
dotnet run --project Gmtk2026.Desktop -c Release

# 3. Assemble.
python3 tools/frames-to-gif.py "$SCRATCH" -o boss.gif --fps 25 --scale 3

# 4. Delete the frames. They are gigabytes.
rm -f "$SCRATCH"/*.rgba
```

Playing by hand instead of scripting is fine — drop step 1 and close the window when you are done.
The replay plan's action names are the keys of the map in `GameplayScreen`'s constructor (`left`,
`right`, `up`, `down`, `jump`, `attack`, `interact`, `heal`, `confirm`, `reset`, `timer`, `map`,
`inventory`, `controls`, `close`); the game exits by itself when the plan drains.

---

## `tools/frames-to-gif.py`

```
python3 tools/frames-to-gif.py <frames-dir> -o out.gif [options]

  --fps N          output frame rate (default 25)
  --scale N        downscale factor (default 3)
  --width N        output width in pixels; overrides --scale
  --start S        seconds to skip from the start of the capture
  --duration S     seconds of capture to use
  --colors N       palette size, 2..256 (default 192)
```

**`--scale 3` is the default because it is this game's own zoom.** `GameplayLayers.CameraZoom` is 3,
so a 3x reduction of the 1280x720 backbuffer gives 427x240 — exactly one output pixel per **art**
pixel, which is the sharpest a GIF of this game can be and also the smallest.

Three rules are baked in, each of which was a visible artefact before it was a rule.

### Nearest-neighbour only for integer reductions

A stride of 3 picks the same source pixel in every frame, so the image is rock stable. A *fractional*
reduction (1280 → 480, say) picks a different pixel as the phase drifts, so single-pixel details blink
in and out between frames and the whole image shimmers. For those the tool area-averages instead
(Pillow's `BOX`): every output pixel is a mean, so it changes when the picture changes and not
otherwise.

The test is on the **factor**, not on divisibility of the output size — and that distinction is the
whole point. 1280 / 3 is 426.67, so 1280 is not a multiple of any 3x output width; but a stride of 3
still picks columns 0, 3, 6, …, 1278, which is 427 columns and *is* the exact nearest-neighbour
reduction. Testing `width % out_w == 0` instead sends the game's own default down the area-average
path and softens every pixel of art it exists to preserve. (Symptom when this is wrong: the GIF looks
slightly out of focus and is ~35% larger, because blurring invents colours.)

### One shared palette, no dither

Quantising each frame on its own gives each one a palette fitted to that frame, so flat regions creep
between slightly different colours as the animation runs — the "colour crawl" that makes a pixel-art
GIF look wet. The tool fits **one** palette over a spread of frames (24 by default, not just the
first: a take that starts in a dark room and ends in lava needs both colour populations in it) and
maps every frame against it. Dither is off for the same reason — an ordered dither pattern that moves
is noise that reads as motion.

### Time-based sampling, not index decimation

Taking every Nth file assumes the capture was even. It never quite is (a chunk bake, a GC, a window
event), so decimation turns one hitch into a lasting judder. Instead each output frame asks *which
captured frame was closest to time T*, which puts the wobble back where it belongs: one frame held
slightly longer.

GIF stores delays in hundredths of a second, so only `--fps 50 / 25 / 20 / 10` land on exact delays.
Anything else is rounded by every viewer and the tool says so.

---

## The traps, and why each one matters

Every item here cost an afternoon at least once. They are the reason this harness is in the repo
instead of being rebuilt from scratch each time.

**Grant through real items; never poke a maximum.** `PlayerStatsSystem` reconciles
`HealthComponent.Max` and `PlayerLoadoutComponent.FlameCapacity` **from the loadout every frame**, so
a directly-written maximum is overwritten before it is ever drawn. The same rule makes the orbiting
fires and the seekers appear on their own, since `SpellSystem` reconciles those from the item counts
too. Add `ItemDef`s and call `Recompute()`; that is the whole API.

**…and therefore fill the pools a frame LATER.** Because both pools are derived, filling them on the
frame the items are granted fills the *old* ones: 5 hearts of a pool about to become 9, 3 flames of a
row about to become 12. The build is correct, the meters look like a fresh run, and nothing anywhere
is wrong enough to log. `SceneStagingSystem` therefore stages on one frame and fills on the next.

**Stage AFTER the world is built, not before.** The world is generated during `Load`, but the
Necromancer arrives a frame later (`WorldGenSystem.PublishTutorialProps` defers him and the tutorial
props by a whole frame, because the systems that own spawned things sweep on the `RunReset` a rebuild
publishes), enemies are created on `EnemySpawnSystem`'s first update, and chest tiers are dealt on
`ChestSystem`'s. Stage before any of that and you either crash on a missing boss or watch your props
get swept by the very reset that built the room. The harness waits three frames.

**Suppress the countdown spell, or it takes the camera.** Arming the run is an *edge*
`CountdownSpellSystem` watches, and it answers by freezing the world and flying the camera across the
level to the Necromancer. Anything staged is filmed from the wrong end of the world unless that
system is switched off — which is what `suppressWhileStaged` is for, and why `GameplayScreen` holds
the ceremony in a local variable to hand it over.

**Arm `TutorialGate.Crossed`, or nothing moves and there is no HUD.** With
`TutorialGate.Holding` true, `EnemyBehaviorSystem` returns immediately and `WorldClockSystem` draws
no clock at all. A staged fight would be a still life with no countdown. (`loaded` deliberately does
not arm — it wants normal play.)

**Probe the tile grid for a flat runway; a coordinate is a guess.** The world is *generated*, so
"beside the boss" is not a position — it is wherever his floor happens to keep going.
`SceneStagingSystem.FlatSpan` walks outward from a reference column one cell at a time and only
accepts columns that are genuinely standable (solid immediately below, three cells of air above —
sampling the centre alone happily reports a spot whose head is in the ceiling). Without it the player
is dropped off a ledge and the enemies hang in mid-air.

**Keep the player inside `NecromancerSystem.RangeToSee` (260 px).** Cross it and `BossState.InRange`
goes false: his lifebar disappears, his flame patterns stop, and the battle music cuts. On camera
that reads as a broken boss rather than as a distance check. The standoff is 132 px and hard-clamped
to 200 even when the floor would allow more.

**Move a relocated enemy's `Home`, and commit its transform.** `Home` is its patrol post, so a
skeleton with a stale one immediately walks back to a room three screens away. And a teleport without
`CommitPosition()` leaves the next swept collision test sweeping the whole teleport line.

**Enemies far from the player are asleep.** Past `PlayerTuning.EnemyActivationRadius` (900 px)
behaviour is skipped and colliders are disabled, so a staged fight assembled out of "whatever was
nearby" is usually a fight with nothing in it. They have to be brought to her.

**Do not open the inventory on the staging frame.** An open menu freezes the whole `logic.game`
group — `PlayerStatsSystem` included — so raising the page immediately stops the very reconciliation
the next frame is waiting for, and the page reports a fresh run's pools beside a full item table. The
harness raises it after the fill.

**A raw capture is a firehose.** See the table above. `MONODREAMS_SCREENSHOT_MAX_FRAMES` exists
because a forgotten capture fills a disk in under a minute.
