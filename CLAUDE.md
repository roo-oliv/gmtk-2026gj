# CLAUDE.md — Gmtk2026

A GMTK 2026 jam game on the **MonoDreams** engine (code-first, ECS-pure 2D; MonoGame on desktop,
KNI/BlazorGL on web). The engine is **vendored as source you own** under
`Gmtk2026.Core/MonoDreams/<module>/` — not a NuGet. Read and edit it in place.

## Read before non-trivial work

1. **`docs/engine/CORE_TENETS.md`** — engine-wide invariants (ECS purity, hierarchy/transform,
   the rendering pipeline order, physics/collision stages, the reference pipeline). Most
   "surprising" bugs are a violated tenet. Load this for any task that adds/changes a component,
   system, message, screen, or factory.
2. **`Gmtk2026.Core/MonoDreams/<module>/docs/premises.md`** — per-module load-bearing invariants,
   for each module you touch. (`docs/overview.md` alongside it is the wiring tour.)
3. When you spawn a subagent for module work, **pass those doc paths in its prompt** — subagents
   don't auto-load this file.

## Architecture (the short version)

- **ECS on DefaultEcs.** Components = pure data (`…Component`), systems = logic (`…System`),
  messages = pub/sub events (no suffix). Before adding a component, check for one to extend — the
  engine avoids component sprawl.
- **The screen owns pipeline order.** Systems make no assumption about what ran before them; the
  screen registers them in the right order. Canonical order: input → game logic → physics
  (Movement → Velocity → Detection → Resolution → Commit) → hierarchy → camera → cursor → render
  (Culling → SpritePrep → YSort → TextPrep → MeshPrep → MasterRender) last.
- **One draw component.** `DrawComponent` (Sprite/Text/NinePatch/Mesh) + `MasterRenderSystem` is
  the only renderer. Never call `SpriteBatch` outside the prep→master path; never add a parallel
  render/draw component.
- **`GameRoot.cs`** (in Core) is the entry Game: it builds a `ViewportManager` + `Camera` (virtual
  res 1280x720), a `DefaultParallelRunner`, a `SpriteBatch`, and a `ScreenController`. It registers
  **`Screens/GameplayScreen.cs`** for BOTH modes and gates on `MONODREAMS_EDITOR=1` (set → the same
  screen composes the editor overlay and boots Paused). `Screens/PlaygroundScreen.cs` remains the
  minimal reference screen; copy it to make new game screens; register them in `GameRoot`.
- **The editor runs over `Screens/GameplayScreen.cs`** (there is no separate editor screen): under
  the flag it composes the full `EditorOverlay` (toolbar, gizmo, selection, undo/redo, inspector,
  panels, layers, paint, rules editor, native `.mdscene` save/load) via two
  `EditorPipelineRegistrar`s over the REAL gameplay world — gameplay/physics/camera-follow are
  `Freeze`-gated in Edit, so ▶ Play runs the actual game (player included) in the inset viewport
  and Restart reloads scene + code content (one-level undoable via a world snapshot). PPMondwest
  chrome font, `DefaultEditorKeys` as `editor.keys`, HiDPI + resizable window in `GameRoot`, and a
  resolved project context (`Content/game.mdproj`) so **Save writes `Content/Levels/<id>.mdscene`
  into the source tree**. Code-built content (player/HUD) is NOT `SceneObjectComponent`-tagged —
  only editor-authored entities serialize.
- **Scene layers are the authoring model** (`core.SceneLayer` entities): the Entities panel lists
  layers first, each row leading with MESH glyphs — the ACTIVE radio (the placement/brush target;
  the row body only selects), eye, padlock — plus an `(indexed)`/`(hud)` kind suffix; the panel's
  toolbar has **+ Add** (Empty Entity / Entity Layer / Indexed Layer) and **focus** (centre view on
  selection). Placements parent to the active layer with `SpriteInfo.LayerDepth` as a WITHIN-layer
  key (final depth derives from layer order via `SceneLayerSystem` in both screens' draw prep —
  reordering rewrites nothing); an active Indexed layer swaps the shelf to its value cards (+ a
  `+ New` index card) and the colored paint view. Triggers/markers stay layer-less. A
  `screenSpace` "HUD" layer groups the code-built HUD texts; `HudPreviewSystem` shows them inside
  the camera frame while Paused (the real HUD pass is untouched in Play/plain runs).
- **The editor has top-level WORKSPACES** (window top bar's left tab strip, Blender-style):
  `Level Editor` and `Autotile Rules` (`EditorShellStateComponent.ActiveWorkspace`). The rules
  workspace is a full view — rule-set list (one per `TilePaintValue`, `+ New Rule Set…`), the 16
  exposure cases (visual) or the DSL string (toggle), and the tileset binding (`Change Tileset…`
  picker) — with LIVE undoable edits (`PaintValueEditCommand`; no Save/Cancel). Undo/Redo/Refresh
  right-anchor in the top bar; collider verbs live in the entity menu's Collider ▸ submenu.
- **Level authoring (pixel-art wave).** `Gameplay/GameplayLayers.cs` is the ONE authoring surface both
  screens share: the `GameLayer` draw-band map (LDtk-style named layers), the palette's art bands, the
  gameplay-marker `TriggerType`s (Solid Box / Thorns / Gate / Exit / spawns — colliders + `gmtk.*`
  components authored separately from art), and the `file:`-key texture resolution (SOURCE
  `Content/Art/` first — drop a PNG, toolbar Refresh, place; no rebuild — then the output copy, then
  **the MGCB content key for the same path minus its extension**, which is how `file:` keys render in
  a BROWSER, where there is no filesystem: every `Content/Art/**` PNG has a `#begin` block in
  `Content.mgcb`, so the same keys resolve from `.xnb` on web with nothing rewritten).
  `Content/Art/MANIFEST.md` documents the artist conventions: `(32x32)` filenames auto-slice into
  tile cards, `Name.anim/` folders become ONE animated card (`core.SpriteAnimation` +
  `SpriteAnimationSystem` — Freeze-gated in Edit so sprites hold frame 0; ▶ Play previews). Editor
  defaults: snap ON, 8px grid shown (the adve terrain's tile size), drag paints tile-per-cell. `GameplayScreen`'s scene reader wires
  the `PrefabExpander` + `file:` loader, so editor-authored scenes (prefab instances included) boot in
  the game — keep those seams if you touch the reader.
- **Terrain painting (LDtk IntGrid-style).** An ACTIVE Indexed layer's value cards paint logical
  cells (Dirt / Moss / Stone / Dark / Snow / Copper / Lava / Water / Eraser — the adve 8px pack,
  `GameplayLayers.BlockRules` generating each flavor's 16-case rules) with a colored paint-view
  overlay. Clicking a layer row's BODY selects AND activates it (the radio glyph is the explicit
  verb); layers open COLLAPSED so the layer list is never buried under one layer's members.
  `core.TileGrid` serializes cells + values ONLY —
  `TileGridBakeSystem` (registered in BOTH screens) derives autotiled tile sprites (16-case exposure
  rule DSL — `GameplayLayers.TerrainAutotileRules`) and GREEDY-MERGED colliders (never per-cell:
  flush-adjacent colliders seam-catch swept AABBs) as `BakedProductComponent` children that never
  serialize and re-derive on every load (asset/rule edits re-skin the world). Game components attach
  per value via `GameplayLayers.ConfigureTileCollider`. Toolbar Refresh = rescan art + re-skin placed
  `file:` sprites + re-bake grids.
- **The world is GENERATED at runtime from STOCKED LAYOUTS, one new world per run**
  (`Gameplay/Generation/` — `WorldSpec` dials, `RoomTemplate` the layout stock, `WorldGenerator` pure
  logic, `WorldGenSystem` the ECS boundary). An 8x4 lattice of slots = **880x320 cells / 7040x2560px**
  (~10x the old hand-painted arena) starts as solid bedrock; each slot takes a hand-authored
  `RoomTemplate` — a closed box of ASCII at 4 cells per character (24x16 chars per slot; `gallery` is
  2 slots wide, `well` 2 tall, which is where the big areas come from) — and only the connectors
  actually used get opened, so enclosure is structural and every room is a shape someone designed.
  A spanning tree over the slots (+35% extra edges for loops) becomes floor-level tunnels and
  **Z-shaped vertical corridors** (a leg down from the upper room's floor, a landing along the
  `VerticalBand` of bedrock between the rooms, a hole through the lower room's ceiling) — the dogleg
  is what absorbs the fact that a ceiling door and a floor door are rarely in the same column; carving
  one shaft over the union of the two instead cut openings up to 158 cells wide and took out both
  rooms' floors. 5 biome bands (Grove/Hollow/Foundry/Deep/Frost) each carry their own rock flavor,
  enemy table (~290 spawn markers) and decoration set; spawn is bottom-left, exit top-right. Seeded
  (`MONODREAMS_SEED` pins a layout; `RunReset` advances it) and dumpable as a text map with
  `MONODREAMS_WORLD_MAP=1` — read a seed's level design without playing it. `MONODREAMS_SCENE=<id>`
  boots an authored `.mdscene` instead (the `proto` arena still plays and edits); generated entities
  carry `SceneObjectComponent`, so the editor can Save a layout it likes into a real level.
- **A layout is PROVEN, not eyeballed — two checks, both cheap enough to run every generate.**
  `JumpReachability` simulates the real controller arc (jump speed / var-jump / gravity / run at the
  game's own 60Hz step, sweeping the body box) and BFSes standable cells: "the space is connected" and
  "the player can get there" are different claims and only the second one matters. `LevelDesignRules`
  is the same idea for SHAPE instead of skin — named placement rules over cells, with `DesignLimits`
  in player units: `squeeze` (an open pocket too short for a body — the stacked-platforms-with-a-slit
  bug, which reachability CANNOT see because a cell nobody can stand in is not a cell it wants),
  `aisle` (too narrow to walk in, not merely to fit in), `headroom` (a surface you can arrive at and
  not jump from), `thin` (a slab under 3 cells in both axes — the thin-walls look, caught as geometry),
  `perch` (a surface too short to land on). Both run over every stocked layout once per process (by
  NAME, so a bad layout is an authoring bug in the log) and over the finished world. Every slab the
  generator paints is offered to `LevelDesignRules.CanPlacePlatform` FIRST, and a `Cleanup` pass erodes
  slivers and fills dead pockets that corridor cuts leave behind. The numbers that follow from the
  jump: a tier is 8 cells up (the jump clears ~10) but only ~8.8 cells ACROSS at that height, so tiers
  stagger by their own length and never overlap the tier below — overlapping tiers a tier apart leave
  exactly 4 cells of air, and a 4-cell-thick slab is the thinnest the rules allow, which is why the
  lowest tier of every layout is attached to the floor and shaft staircases alternate between the two
  halves of the shaft.
- **Decoration is CONTEXTUAL** (`WorldGenerator.Decorate` → `WorldDecor` → `WorldGenSystem.BuildDecor`):
  chosen by what a cell IS, not sprinkled. Fringes hang from overhangs and only where the rock has one
  (the adve pack draws a drip/creeper/icicle row under each block's 5x5 frame, so `BiomeSpec.FringeRow`
  tracks its `Flavor`; stone/dark/copper have none and light themselves with wall torches instead),
  tufts and pots sit on standable floor, and a fall of water or lava pours from a ceiling into the pool
  or floor beneath it. Pools are template glyphs (`~` lava, `,` water) in the FLOOR row, which makes
  them recessed basins by construction — one cell of liquid at the bottom of a 3-cell pit, because the
  pack draws liquid as a surface line and stacking two rows draws two stripes with a gap. Decor is
  sprites on the Decor band with no collider and no gameplay meaning, so it can never invalidate a
  reachability verdict.
- **Terrain STREAMS, so world size costs nothing per frame.** One entity per painted cell is what
  caps world size (80k cells = 80k transforms walked by culling); `TileGridBakeSystem` bakes tile
  SPRITES per 16-cell chunk around `FocusBounds` (the camera's view + a margin, wired by the screen)
  and disposes chunks that leave, so live sprite entities track the VIEW, not the world. Colliders do
  NOT stream (merged rects are already few — ~390 for 80k cells — and cutting them at chunk borders
  would reintroduce the seams the merge exists to avoid). Enemies beyond
  `PlayerTuning.EnemyActivationRadius` sleep (behaviour skipped, collider disabled, state intact).
  And each chunk bakes as ONE TEXTURED MESH (`TileGridBakeSystem.BatchChunks`, on for this game): ~50
  entities and draws instead of ~4k sprites, so culling/sprite-prep/sorting stop scaling with cell
  count — the cost is that batched terrain does not Y-sort or take scene-layer depth remapping.
  Measured desktop frame over this world: **5.0ms -> 1.5ms** (289 enemies, 6400x2400px).
  Enemy AI probes read the grid, not the collider list (`TerrainProbe`); baked tiles are unparented
  and `CullingExemptComponent` (the streamer owns their lifetime and visibility) — those three
  together are most of the win, and each was found with `MONODREAMS_PROFILE=1`.
- **ONE PIXEL SIZE, everywhere.** All art is drawn 1:1 (an 8px terrain tile is 8 world px, a 32px
  enemy cell is 32) and the camera magnifies everything by `GameplayLayers.CameraZoom` (**3** — the view
  is 427x240 world px, so sprites read big and you see less of the room), so one art pixel is exactly 3
  screen pixels — in the world AND in the HUD, where art is drawn at `GameplayLayers.HudPixelScale`
  to match (the life meter's 8px flame is 24px on the HUD target, the same size as the identical flame
  lying on the ground; it used to be drawn at 4x while the world ran at 2x). **The two constants move
  together**; the enemy chase radius is sized against the view too, so it moves with them. Scale is only half
  of it: sprite positions AND the camera snap to whole world pixels
  (`SpritePrepSystem(pixelPerfectRendering: true)` + `CameraSyncSystem(pixelSnap: true)`, both opt-in
  engine flags), because the view transform is `(world - camera) * zoom + centre` — a fractional camera
  or a sprite mid-arc otherwise renders the same art pixel 1px wide here and 3px there. Verify with a
  screenshot: every run of a solid art colour must be an EVEN number of pixels.
- **The bestiary is two hand-drawn kinds** (`EnemyKind`, `Gameplay/EnemySprites.cs`): the **skeleton**
  walks (patrols, flips at walls and ledges, and walks the player down inside
  `PlayerTuning.EnemyChaseRadius` — no jump, no flight, so a ledge ends the chase) and the **skull**
  floats (drifts around its post, homes in, and rides a sine bob that doubles as its anti-wedging
  nudge). Adding one is a value in `EnemyKind` + a branch in `EnemyBehaviorSystem` + a row in
  `EnemySpawnSystem.Stats` + a weight in each `BiomeSpec.Enemies` + a palette card in
  `GameplayLayers.TriggerTypes`. **Facing is a sprite flip**, not a baked mirrored row —
  `SpriteInfoComponent.FlipHorizontally` was added to the engine's sprite path for it (and for coins).
  Colliders are the BODY (8x14, the player's width), never the 32px art cell: both creatures wear a
  blue flame that reaches outside their silhouette and it is FX.
- **Everything a hit knocks loose is `DebrisSystem`**, which LISTENS rather than being called:
  `AttackSystem` publishes `EnemyStruck` per connecting blow (coins — `EnemyComponent.CoinsPerHit`, so
  chipping at something tough pays as you go) and `EnemyDied` per kill; `WorldCycleSystem` publishes
  the same death with `Rewards: false` when the countdown culls the world, so the floor fills with
  bodies that paid nothing. A kill also sheds ONE blue life fire, nudged ~8px along the blow. Coins and
  corpses **have no colliders**: they arc under gravity, find the floor with a tile-grid lookup
  (`TerrainProbe.TryGroundBelow`), and then stop being physics entirely — a coin swaps its tumble clip
  for the resting glint and waits to be walked into. Coins **stack on each other** (a resting coin
  claims an 8px column slot over the surface it landed on; the slot counts occupants and a collected
  coin gives its place back), and `PlayerTuning.MaxLiveCoins` caps the uncollected change because every
  piece is still a transform the culling pass walks. **Bodies that have SETTLED can be smashed** by any
  swing (`AttackSystem.SmashCorpsesIn`, boxed off `EnemySprites.CorpseHitbox` since a corpse has no
  collider) — purely a toy: it deals nothing and does not count as a hit, and the settled-only gate is
  what stops each kill's remains evaporating in its own follow-through.
- **`ParticleBurstSystem` is the cheap FX seam**: publish `ParticleBurst(position, colour)` and get a
  dozen specks that fan out, fall, fade and vanish in a third of a second. Each speck is a plain sprite
  over the shared 1x1 white pixel, so a burst batches into draws that were happening anyway — no vertex
  buffer, no per-frame mesh rebuild, no new draw call. No collision, no gameplay, no RNG (the fan comes
  from the speck index plus a position salt, so a replayed run looks the same). Smashed bodies throw
  `EnemySprites.BoneColor`; the rule for a new caller is to pass the colour of whatever came apart.
- **Web rendering is 1:1 at the virtual resolution.** The canvas backbuffer is fixed at 1280x720
  (`wwwroot/index.html`, `GAME_WIDTH/HEIGHT` — keep in sync with `GameRoot.VirtualWidth/Height`) and
  CSS scales it to the window with `image-rendering: pixelated`, whole-number scales preferred. Sizing
  the backbuffer to the window (the BlazorGL template's default) both resampled fractionally AND
  ignored `devicePixelRatio`, so a 2x display got a smooth-upscaled soft image. A window at least
  1280x720 gets an exact integer scale.

## Build & verify

```bash
dotnet build Gmtk2026.sln                              # Core + Desktop (desktop backend)
dotnet run   --project Gmtk2026.Desktop                # run desktop
dotnet build Gmtk2026.Web -p:MonoDreamsPlatform=web    # web (global -p: required; needs wasm-tools)
```

The platform backend is the global `$(MonoDreamsPlatform)` property (`desktop` default / `web`),
selected by the head, never baked into Core. The web head is excluded from the default `.sln`
build on purpose (its property must be passed globally at restore).

The content pipeline is wired for **both** heads: the shared `Gmtk2026.Core/Content/Content.mgcb`
builds via `MonoGame.Content.Builder.Task` (desktop) and the KNI builder (web, with a macOS/Linux
FreeImage/freetype shim). A bitmap font (`Fonts/UAV-OSD-Sans-Mono-72-White`) is bundled and loads at
runtime. Add assets by dropping them under `Content/` + a `#begin … /build:` block in the `.mgcb`
(bitmap fonts need the `BitmapFontImporter`, already `/reference:`-d). `MONODREAMS_SCREENSHOT=1` dumps
frames to the debug dir. **`MONODREAMS_PROFILE=1` prints a per-system frame-time table** every 2s
(`SystemProfiler`, timed at the `GatedSystem` seam every pipeline entry passes through) plus the
update+draw envelope — the way to find which system is eating a frame, identically on desktop and in
the browser. On the WEB head the URL's query string IS the environment
(`?MONODREAMS_PROFILE=1&MONODREAMS_SEED=42`), and the log goes to the browser console; note the tab
must be FOREGROUND or the browser throttles requestAnimationFrame and the game does not tick at all.
Log level is Debug on desktop / Info on web (a console.log per line is expensive there) —
`MONODREAMS_LOG_LEVEL=debug` overrides. Build desktop once before web (the web content build borrows `dotnet-mgcb`
native libs from the cache). Details: `docs/engine/web-targeting.md` and the two head csprojs.

**Shipping to itch.io is `tools/publish-itch.sh`** (`docs/publishing-itch.md`) — three channels to
`roooliv/witch-v-necromancer`: `html5` (19MB), `osx-arm64` (91MB), `osx-x64` (85MB). Each is ASSERTED
before it can ship, because every one of these failures leaves the BUILD SUCCEEDING and the upload dead:
`<base href="./">` in `Gmtk2026.Web/wwwroot/index.html` must stay relative (itch serves from
`html-classic.itch.zone/html/<build-id>/`, never a domain root, so an absolute base points the Blazor
loader at the CDN root and every `_framework/` fetch 404s); `index.html` at the upload root; `Content/`
actually populated (the content build is a separate MSBuild path and can no-op while the build reports
success); the hand-versioned `nkast.Wasm.*` interop shims resolving; and for mac, the arch matching the
RID plus an ad-hoc signature (Apple Silicon will not execute an unsigned arm64 binary). `--push` is
opt-in — the local steps are reversible, the push is not. Blazor's pre-compressed `*.br`/`*.gz` are
PRUNED (itch does not negotiate `Content-Encoding`, so they were a third of the upload that nobody
downloads — 28MB -> 19MB). Verify the web build BEFORE going public with `tools/serve-web-build.py`,
which serves it at itch's `/html/<id>/` SUBPATH and prints every 404 — the obvious `python3 -m
http.server` test serves from a root, the one layout itch never uses, so it passes while the real upload
is broken. **Two traps, both already sprung**: the desktop head's content-pipeline `PackageReference`s
had assets flowing, so every packaged build carried libassimp/libfreeimage/FFmpeg/Basisu/Crunch and
SharpDX's D3D compiler — ~25MB of authoring toolchain in a MAC game that only reads `.xnb` (now
`ExcludeAssets="all"`; MGCB runs out-of-process and reads the importer from the NuGet cache, so the
content build is unaffected — verified against a cleared `Content/bin`). And `codesign` must sign the
executable in the PLAIN publish dir before bundling: given a path inside `.app/Contents/MacOS` it adopts
the whole bundle and dies on what has to sit beside the executable — the `.anim` art folders read as
malformed nested bundles, the managed DLLs as unsigned code objects.

## Installed modules

`foundation, rendering, rendering-text, camera, cursor, ui, physics, collision, debug, audio,
level-loading, level-editor` (see `monodreams.json`). Each lives at
`Gmtk2026.Core/MonoDreams/<module>/` with its own docs. `level-loading` + `level-editor` give
native `.mdscene` loading and the in-game editor; they were **decoupled from LDtk** in this repo
(see below).

## Known engine gaps found while scaffolding (alpha CLI registry)

These are real upstream issues found while scaffolding, documented in `docs/NEXT-STEPS.md`:

- **`level-loading` LDtk coupling — FIXED in this repo.** `EntitySpawnRequest`/`CurrentLevelComponent`
  and `LevelLoadRequestSystem` were typed on LDtk runtime types (`LayerInstance`, `LDtkLevel`,
  `LDtkWorld`) despite the boot path being native-only. We own the source, so the coupling was
  removed: `EntitySpawnRequest` dropped its `LayerInstance Layer` member, `CurrentLevelComponent`
  now holds a plain level-id string, and `LevelLoadRequestSystem` is native-only (its ctor is now
  `(World, Func<string,bool>? tryLoadNativeScene)` — the `content`/`enableLegacyLdtkFallback`
  params are gone). No LDtk NuGet, no vendored LDtk. If you re-run `monodreams add level-loading`
  from upstream, re-apply this decoupling.
- **`dialogue` won't compile standalone** — its `YarnSpinner{Importer,Processor,Writer}` need the
  build-time `MonoGame.Framework.Content.Pipeline` (desktop) / KNI content-pipeline (web) package,
  which the module doesn't inject. Not installed; see NEXT-STEPS §2.
- **CLI-scaffolded `WebPlatformServices` was missing `IPlatformServices.ExportScene`** — the web
  template lagged the interface. Fixed here (returns contents as the documented out-of-band
  fallback). If you re-scaffold a web head with the current CLI, re-apply this.

## Conventions

- Components end in `Component`, systems in `System`, messages have no suffix.
- `TransformComponent` is the single spatial component (position/rotation/scale/origin + parent).
- Entities that render need: `TransformComponent` + type source (e.g. `SpriteInfoComponent`) +
  `DrawComponent` + `VisibleComponent` (added by `CullingSystem` for the Main target).
- `Logger` (`MonoDreams.State.Logger`) replaces `Console.WriteLine`; it's initialized in
  `GameRoot.Initialize()` and writes to `<basedir>/debug/monodreams_*.log`.
