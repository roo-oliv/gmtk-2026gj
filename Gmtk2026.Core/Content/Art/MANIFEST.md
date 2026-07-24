# Content/Art — the game's art drop folder

The editor's **Assets palette** scans this folder (recursively) on boot and on the toolbar's
**Refresh** button. In a dev run it reads the SOURCE tree directly — **drop a PNG here, press
Refresh in the running editor, place it. No rebuild.** Scenes reference this art with `file:Art/…`
keys; the game resolves them source-first in dev and from the build-output copy otherwise
(`Content/Art/**` is copied beside the executable at build).

## Conventions (each file becomes a palette card)

| You drop | The palette shows |
|---|---|
| `anything.png` | one placeable sprite (label = file stem) |
| `sheet (32x32).png` | one card **per 32×32 tile**, auto-sliced row-major (`r00c00`, `r00c01`, …). Any `(WxH)` marker works; the sheet must divide evenly. |
| `sheet.png` + `sheet.png.slices.json` | one card per named region — `{"regions":[{"name":"trunk","x":0,"y":0,"w":32,"h":48}]}` (overrides the `(WxH)` auto-grid) |
| `Name.anim/` folder of PNGs | **one animated card** — the folder is one animation, frames in natural-numeric filename order (01.png, 02.png, …). Placing it creates a sprite + `core.SpriteAnimation` (0.12s/frame, looping — editable in the Inspector). Animations are frozen in Edit (sprites hold frame 0); press ▶ Play to preview. |

- **Bands**: the palette's band selector (Background / BackDecor / Terrain / Decor / Foreground)
  picks the draw layer a placement lands on; the little chip on each card pins a permanent
  per-asset band (stored in `asset-bands.json` here).
- **Grid**: snap is ON at 32px by default (the grid overlay shows it; toggle via the snap toolbar
  button / Overlays menu). Hold-drag paints one tile per grid cell.
- **Markers/collision**: gameplay markers (Solid Box, Thorns, Exit, spawns, …) live in the
  palette's *Triggers* section — colliders are authored separately from art, LDtk-style.
- **Paint tab (terrain painting)**: the shelf's third tab paints LOGICAL cells — **Wall** (autotiled
  from `Terrain (32x32).png`, solid colliders merged automatically) and **Spikes** (hazard) — with a
  colored block overlay while the tab is active (switch to Assets to see the real art). Hold-drag
  paints; Eraser removes; one stroke = one undo. Rules ("if the tile above is not wall → ground
  top") live on the grid's values — Inspector-editable, reference mapping in
  `GameplayLayers.TerrainAutotileRules`. Swap the tileset PNG + press Refresh and the whole painted
  terrain re-skins.
- **Shipping**: `file:` keys are the fast authoring loop. Before a web/console ship, graduate
  final art into `Content.mgcb` and swap keys to content keys (Save warns about remaining
  `file:` keys; the scene lint lists them).

## Credits

The starter samples (`Terrain (32x32)`, palms, chest, clouds, spikes) are from **Pixel Frog —
"Treasure Hunters"** (free asset pack) as working stand-ins for the game's own art. Replace at
will — delete a file and its cards vanish on the next Refresh.
