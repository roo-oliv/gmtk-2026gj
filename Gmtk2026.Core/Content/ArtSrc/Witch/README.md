# ArtSrc/Witch — the witch character originals

The artist-authored sheets for the player character, exactly as drawn (kept OUTSIDE
`Content/Art/` so the editor palette doesn't scan them as placeable cards):

| Sheet | Frames | Notes |
|---|---|---|
| `witch_idle.png` | 4x 32x32 | bob cycle — frames 1 and 3 are identical (A,B,C,B) |
| `witch_walk.png` | 2x 32x32 | |
| `witch_jump.png` | 7x 32x64 | the jump ARC is drawn into the tall cells (takeoff, rise x2, apex, fall x2, land) |
| `witch_attack_forward.png` | 3x 64x64 | witch-only swing POSES: windup / swing / recover, one per swing phase |
| `witch_attack_forward_sfx.png` | 3x 64x64 | the slash EFFECT alone, frame-aligned with the poses (frame 0 empty — the windup is body-only) |

The game does NOT read these directly. `tools/build-witch-atlas.py` bakes them into TWO
sheets under `Content/Art/Characters/` (uniform 64x40 cells, feet-baselined, mirrored
left-facing row — the render path has no sprite flip; `Gameplay/WitchSprites.cs` is the
code half of both layouts, keep them in sync):

- `witch-atlas.png` — the player body. The jump arc is stripped (physics owns the arc;
  frames are picked by vertical velocity), and the swing poses are picked by the swing
  phase clock — body, effect, and damage window share one clock, with facing locked to
  the swing (Hollow Knight).
- `witch-slash-fx.png` — the slash effect (crescent + trail) from the sfx sheet's
  frames 1-2. It renders as its own entity with the swing direction locked at the
  press, so turning or jumping mid-swing never moves the cast effect.

**Anchor rule for both 64x64 sheets**: the witch stands legs-centered on x=16 with her
feet on the frame's bottom row; only the bottom 40 rows are baked. Keep pose and sfx
frames aligned on that anchor and everything recomposes in game exactly as drawn. If
the sfx reach or height changes, remeasure `PlayerTuning.ForwardSlashSize/Center` (the
hitbox is matched to the drawn crescent by hand).

After editing a sheet here: `python3 tools/build-witch-atlas.py` (needs Pillow), rebuild
or press the editor's Refresh, done.
