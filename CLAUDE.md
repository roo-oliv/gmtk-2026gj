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
- **The Necromancer STANDS ON THE EXIT, and that is a reachability decision.** He began in the BOSS room,
  which nothing guarantees you can reach: measured over 30 seeds once `VerifyTutorial` started checking him,
  **he was unreachable on 10 of them** — a third of runs unwinnable, silently. The exit is the one cell the
  repair machinery actively works for (`VerifyAndRepair` slides it within its room, forces passages into
  stranded rooms, and as a last resort moves it to the farthest reachable room), so standing him there
  inherits all of it. It also collapsed two objectives into one: touching the exit used to bank the clock as
  a bonus for the next world, and a world with both a boss and a finish line asks the player which is the
  point. `WorldMarkerKind.Exit` now builds NO entity — it survives purely as the generator's repair target.
- **Chest spots are cleared off the Necromancer's ground** (`BossClearCells`, 3). Chests are dealt across a
  room's standable cells with no idea that one of them is now the boss's tile, so one could land ON him —
  drawing in front of his sprite and parking its cost balloon and E prompt across the middle of the fight.
  A whole apron is cleared rather than the single cell, because the balloon draws above the chest and the
  activation reach is generous. Observed on roughly one seed in three.
- **The tutorial shaft aims at a room's FLOOR, not at open space.** The old rule — rise until every column of
  the opening is open — sounds like "until you break into a room" and is not: when the ten columns straddle a
  bottom room's WALL, that row is never fully open, the scan sails past the room and stops at the floor of
  the one ABOVE, so the player emerges a storey too high in mid-world. `FindBottomRoomFloor` looks for a run
  of standable cells (open, solid directly beneath) in the lowest band of rooms, nearest the world centre,
  which enforces the invariant for free: the entrance can never be above the lowest rooms' ground because it
  IS one of their grounds.
- **THE REPAIR PASS MUST KNOW ABOUT THE PLATE, and this was the single biggest correctness bug in the
  generator.** `VerifyAndRepair` BFSes from the player's spawn to find stranded rooms and cut passages into
  them — but the spawn is now in the tutorial, the exit plate is a COLLIDER the grid cannot represent, and
  the shaft punches a hole through the room floor to reach it. So the BFS reached about **271 cells** (the
  tutorial and nothing else), concluded nearly every room in the world was stranded, had no reachable anchor
  to cut passages FROM, and did nothing. Seeding it from the plate as well — with that one row treated as
  solid, which is exactly what the player experiences — is the whole fix. Measured over 46 seeds, before and
  after: **the exit went from unreachable-or-relocated on a large minority of seeds to reachable on 30/30**,
  and the unreachable Necromancer from **10 in 30 to 0** — so every run is now completable. STRANDED ROOMS
  ARE NOT FIXED: 21 seeds in 30 still cut off between 1 and 6 rooms, whose chests can never be collected,
  because `ForceConnect` only anchors on lattice-ADJACENT rooms and a cluster stranded together has no
  reachable neighbour to cut in from. `PlateAware` is shared by the repair and the check so the two cannot
  disagree about what the world looks like.
- **`VerifyTutorial` runs TWO BFS passes, and the second one exists because the plate is invisible.** The exit
  plate is a collider, and the shaft punches a hole through the room floor to reach it — so read off the raw
  grid the world looks like a gap she falls straight back through, which reported two seeds in thirty as
  unwinnable that play perfectly. The second pass starts from the plate with that one row treated as SOLID,
  which is exactly what happens in play. It cannot be folded into the first: those same cells must stay
  PASSABLE for the climb that got her there.
- **The NECROMANCER is the world's exit condition** (`NecromancerSystem`, `NecromancerSprites`,
  `NecromancerComponent`) — one per world, standing on the boss room's floor, and **deliberately not an
  `EnemyComponent`**. He does not patrol, chase, sleep outside the activation radius, or get culled by the
  countdown he is the one casting, and his health is two orders off a skeleton's; every one of those would
  have become an "unless it is the boss" branch in the busiest code in the game. He therefore has his own
  component, his own system, and a hook of his own in `AttackSystem` (`DamageBossIn`) — a hit on him pays no
  coins and leaves no body, and what it really buys is resetting his regeneration clock. Contact damage IS
  shared: `EnemyContactSystem.Hurts` accepts either component and reads the damage off whichever, so walking
  into a boss feels exactly like walking into a skeleton, only bigger. He wears the SPELLCAST strip for the
  whole fight rather than an idle, because the thing he is doing to the world and the thing he is doing to
  the player are the same act. **Five seconds unharmed and he heals** (`RegenPerSecond`), which is what stops
  the fight being winnable by hitting him once every twenty seconds from total safety.
- **`BossState.InRange` is ONE answer to three questions** — is the lifebar up, is the battle music playing,
  are his flame patterns running. Computed once in `NecromancerSystem` against `RangeToSee` (260px, a bit over
  one 427px view) so the three can never disagree about whether a fight is happening. The lifebar itself is
  three tinted quads in WORLD space following him (the chest balloon's rule: it belongs to him, so the camera
  should carry it), built once and repositioned — never rebuilt per frame — and snapped to whole pixels like
  everything else.
- **His attacks are TELEGRAPHED, and the telegraph is the fairness** (`NecromancerAttackSystem`,
  `BossFireSprites`). Two patterns — a ring of six flames orbiting him at 40px (just outside a forward
  swing's reach, so the ring IS what stands between her and sword range) and aimed volleys that fly slower
  than she runs. Every flame appears first as the WHITE flame for 0.5s, dealing nothing, in exactly the place
  the purple one will occupy, and becomes purple in place: ONE entity changing state, because spawning a
  replacement is how a telegraph ends up a pixel out and stops being a promise. The swap must set
  `SpriteAnimationComponent.FrameIndex = -1` — `ApplyFrame` only runs when the resolved index CHANGES, and
  since both strips are 8px cells in a row the index often resolves the same on both, which would leave a
  flame drawing white while already damaging. Flames carry NO collider: giving them one on the Enemy layer
  would make them enemies to the sword, the minimap and the countdown cull, so the overlap test is done in
  the system and it publishes the same `PlayerDamaged` everything else does.
- **A one-way plate's collider is dropped by half its thickness** so its TOP FACE is flush with the surface
  line, not centred on it. Centred, the plate stood 1.3px proud of the floor either side of it and reads as a
  WALL: walking right, she was stopped dead at the left lip of the attack-down pit and could not finish the
  tutorial without jumping. Verified by walking the course with no jumps past the step — she now crosses the
  lid grounded and unbroken.
- **A run is a LADDER of worlds** (`WorldProgress`): beating him regenerates everything one world deeper,
  keeping her items and multipliers. The dials compound (`Index` as the exponent, the same shape as her own
  item stacking, which is what keeps the two in a conversation) and are deliberately lopsided — count x1.1,
  strength x1.2, **health x1.3**. Health climbs fastest because damage is the stat her items answer most
  directly; without an enemy pool growing faster than linearly, world three is easier than world one.
  `HealGateArmed` is world 0 only — by world two she has demonstrably healed, and a wall repeating a lesson
  she has passed is just a wall.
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
  to match (the flame row's 8px flame is 24px on the HUD target, the same size as the identical flame
  lying on the ground; it used to be drawn at 4x while the world ran at 2x). **The two constants move
  together**; the enemy chase radius is sized against the view too, so it moves with them. Scale is only half
  of it: sprite positions AND the camera snap to whole world pixels
  (`SpritePrepSystem(pixelPerfectRendering: true)` + `CameraSyncSystem(pixelSnap: true)`, both opt-in
  engine flags), because the view transform is `(world - camera) * zoom + centre` — a fractional camera
  or a sprite mid-arc otherwise renders the same art pixel 1px wide here and 3px there. Verify with a
  screenshot: every run of a solid art colour must be a MULTIPLE OF THE ZOOM (3) — measure exact-colour
  run lengths, not eyeballed edges.
- **TEXT obeys the pixel rule too, and it used to be the worst offender.** The game font is
  **PixelOperator8**, an 8px face (`GameplayLayers.FontKey`; Bold is the emphasis mechanism, since with
  one pixel size there is no smaller-type option) drawn at WHOLE multiples: `HudTextScale` **is**
  `HudPixelScale`, so a glyph pixel is exactly a terrain pixel; menu body text is 2, the countdown 6.
  Before this the game used a **72px** face at scales like 0.24/0.3 — a fractional downsample applied to
  every glyph on screen, i.e. precisely the fake pixels the zoom rule exists to prevent. Getting there
  took **three** things, and missing any one leaves text blurry while the art is sharp: an integer
  SCALE, `TextPrepSystem(pixelPerfectRendering: true)` for whole-pixel POSITIONS (centred text lands on
  half pixels constantly), and **`textSampler: SamplerState.PointClamp`** on both `MasterRenderSystem`s
  — the engine defaults text to `LinearClamp`, which was right for the downscaled 72px face and pure
  smear for an upscaled 8px one. Measured before the sampler fix: a stem that should be a solid 3px
  block read as `.:-=+++++++=-:.` across it.
- **A .ttf is a supported input**: `tools/build-bitmap-font.py <font.ttf> --size 8` rasterises it into
  the (`.png` + BMFont XML `.fnt`) pair the pipeline already builds, thresholding alpha so a pixel font
  stays hard-edged instead of antialiased. Rasterise at the face's DESIGN size and scale by whole
  numbers in game. The text path is MonoGame.Extended's `BitmapFont`, so MonoGame's `.spritefont` route
  is NOT an option — it yields a `SpriteFont`, a type nothing in the render path accepts. **The game
  font is proportional** (advances 4-9px), so any layout that lined columns up with runs of spaces
  breaks: the menu's Controls page draws one text entity PER COLUMN at a fixed x, which makes alignment
  structural and font-independent.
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
- **Chests are hand-drawn and their strip IS the unlock** (`Gameplay/ChestSprites.cs`): one 7-frame
  32x64 sheet per tier (diamond/gold/silver for H/M/L), read three ways — frame 0 held while LOCKED (the
  padlock still on), the whole strip played ONCE on unlock, the last frame held once OPEN. One-shot needs
  no extra state: `SpriteAnimationComponent.Loop = false` holds the final frame and clears `Playing`, so
  "opened" is just a skin at frame 6. The cell is 64 TALL because the padlock flies up out of frame; the
  chest body is always the bottom 22x16..20, and `Origin` is (16,53) rather than the cell centre because a
  chest marker's transform sits 11px above the floor (`surfaceY - 11` for a 22px marker), so anchoring
  11px above the art's base lands it on exactly the surface the placeholder quad stood on. The ACTIVATION
  region measures from that base (`ChestSprites.BaseOffset`), so reach is centred on the chest horizontally
  but starts at its bottom vertically — standing beside one reaches it, hanging above one does not — and
  `ChestBalloonSystem` uses the same anchor, because the balloon has to promise the chest E will open.
- **Opening a chest FREEZES first and shows the menu after** (`PauseGate.BeginCeremony`): the world stops on
  the spot, the lock breaks off and the lid swings in full view, and only then does the inventory come up —
  on the Inventory tab, where the new item is. That needed the pause SPLIT in two: `MenuOpen` (panel shown)
  vs `CeremonySeconds` (frozen, no panel), with `Frozen` the flag gameplay reads. The split is load-bearing,
  not cosmetic — `SpriteAnimationSystem` is itself pause-gated, so one flag would have frozen the very
  animation the menu waits on and deadlocked the ceremony. The animator therefore runs with
  `PausableSystem(runDuringCeremony: true)`: presentation continues while gameplay is already stopped, and
  stops once the panel is actually up. `MenuOverlaySystem` ticks the timer, being the only system that both
  writes the gate and runs outside it.
- **A cost balloon prices the chest you are standing at** (`ChestBalloonSystem`): a white card with a black
  rim, the spinning coin, and the cost — BLACK when the wallet covers it, RED when it does not, so
  affordability is a colour rather than a subtraction. Drawn in WORLD space on the Main target (it belongs
  to a chest, so the camera should carry it) at scale 1, which the camera zoom then makes the same pixel
  size as everything else. It is two tinted white-pixel quads (a black one a pixel larger behind a white
  one) plus the coin and the text — no balloon art, no nine-patch. **A text entity on the Main target must
  set `VisibleComponent` itself**: the render pass filters on it and `CullingSystem` derives bounds from
  `SpriteInfoComponent`, which text has none of — the first version drew an empty box, with nothing
  anywhere reporting a problem.
- **An always-on minimap** (`MiniMapSystem`) crops the same reduced world the map page draws, centred on
  the player, with the player a plain black dot at the centre — no blink, because on a crop that is always
  centred on you there is nothing to search for. It shows what the full map shows — enemies, chests, the
  exit — on the SAME dark backdrop, so the two read as one map at two zooms; marker sizes come from the
  shared `MapMarkers` so a chest cannot look important on one and incidental on the other. The black dot sits
  on a pale ring, because against the dark backdrop it would otherwise vanish into every unpainted room.
  Terrain rebuilds only on block crossings; MARKERS rebuild every frame (enemies move) but only for what is
  inside the crop, so it is a handful of quads rather than the world's ~300. **`WorldMapData` owns the
  reduction for both views**: reducing 113k cells is the expensive part, and deriving it twice would also
  let the two maps disagree about whether a corridor is open.
- **HP is HEARTS; flames are what BUY hearts back.** Two separate pools, drawn as two top-left rows —
  hearts above flames, the thing you protect over the thing you spend on it. Damage takes a whole heart
  (`HealthComponent`, max 5); a kill sheds a blue flame that lands in the carried stock
  (`PlayerLoadoutComponent.Flames`, max 5) instead of healing on contact, and **holding H** burns
  `PlayerTuning.FlamesPerHeart` (4) of them at one per `FlameConsumeSeconds` (0.3s) to restore one heart
  (`FlameHealSystem`). **A flame is paid at the END of its window, not the start** — that one choice is
  what makes releasing mid-burn keep the blinking flame while the fully-burnt ones are lost, so an
  abandoned heal costs exactly what it ate. Every refusal is still an answer: at full hearts all hearts
  blink, and with fewer than 4 flames the empty slots still needed blink instead (which is also what stops
  a 3-flame hold quietly eating all 3). The guard for that has to count flames ALREADY burnt toward the
  current heart — testing the stock alone aborts every heal at its third flame and eats two for nothing.
  Empty flame slots draw the RED fire at full brightness (`FireSprites.RedKey`, which had been unused since
  the meter dropped half-lives), not a dimmed blue ghost; a missing heart is the heart strip's frame 0
  re-tinted AND stopped, because a dim heart that kept beating would read as alive. `heart.png` is 6 frames
  whose rhythm lives in the DURATIONS (frame 0 holds 6x the base, frame 3 holds 3x), and live hearts beat in
  UNISON — one heartbeat shown five times, where the flames are phase-offset to look like separate flames.
  **H therefore no longer opens the Controls page; that moved to K.**
- **The two rows shake on DIFFERENT AXES, and that is the point.** Hearts nod vertically, flames judder
  horizontally, so the two refusals are distinguishable without reading which row moved — "you are already
  full" and "you cannot afford it" were otherwise the same animation twice. A refused heal shakes the whole
  PRICE (slots 0..`FlamesPerHeart-1`, the flames held plus the blinking empties) while blinking only the
  slots still missing: blink says "two more", shake says "this is what it costs". The working case
  (`Consuming`) never shakes — jittering it would read as a complaint. Offsets are a sine **quantised to
  whole ART pixels** (±1 art pixel = ±3 screen px at `HudPixelScale` 3), because an unquantised shake slides
  a third of a pixel at a time and breaks the one-pixel-size rule; the shake period (0.11s) is deliberately
  off the blink's (0.15s) so the two read as agitation rather than one effect pulsing. Every icon is placed
  every frame, which is what returns a shaken one to its row without anything remembering it moved.
- **A collected flame is CREDITED ON ARRIVAL, not on contact** (`FlameFlightSystem`) — the same rule as the
  coin flight. Touching a blue fire publishes `FlameCollected` and throws eight blue specks (the art's own
  two blues, sampled from `blue_fire.png`) from the pickup point to the slot it will light; the stock goes up
  when the LAST speck lands, so the row lighting up is the end of the animation. Two consequences that are
  load-bearing: flames still in the air are counted against the cap
  (`PlayerLoadoutComponent.FlamesInFlight`), or a player standing in a pile of fires collects past the cap
  and the surplus lands on a slot that does not exist; and the flight aims at the slot's RESTING centre
  (published once via `HudAnchors.FlameSlots`), so a landing speck is not chasing the horizontal judder. The
  world→HUD conversion happens once at launch through the camera's own view matrix, and the specks carry
  `VisibleComponent` + `CullingExemptComponent` themselves — culling reads world bounds and would strip a
  screen-space sprite.
- **ITEMS are Risk of Rain 2-shaped: one stat each, and copies COMPOUND** (`Items`, `ItemStat`,
  `PlayerLoadoutComponent.Recompute`). 23 items over tiers E..S, each raising exactly one of nine stats —
  a tooltip you read at a glance beats a build needing a spreadsheet, and the depth comes from stacking.
  **Multiplicative where it compounds, flat where it cannot**: continuous stats stack as `Π(1+magnitude)`
  (five +12% items = x1.76, verified), but hearts and flame slots are WHOLE ICONS in a row so they add, and
  crit CHANCE is additive and clamped at 100% because a compounding probability never reaches certainty.
  `PlayerStatsSystem` is the only thing that needs to be a system: it pushes the two INTEGER pools onto the
  components that own them, GRANTING a max-heart gain (an upgrade whose new slot arrives empty is homework,
  not a reward) and only CLAMPING on loss. Crit rolls ONCE PER SWING, not per enemy — a wide slash would
  otherwise be a per-target lottery worth more than its stated chance. Coin gain CARRIES its fraction, or
  every multiplier under x1.5 would truncate to nothing on a one-coin enemy.
- **A new item ANSWERS ITSELF** (`ItemGranted`, published by both grant sites): the panel opens unbidden, so it
  owes her "what did I get?" — that slot blinks and its tooltip is already open, and hovering any OTHER slot
  retires the forced one (a hovered slot always wins, or pointing elsewhere would feel broken). Held by NAME,
  not by slot index, because duplicates stack and a re-layout would drift an index. Cleared when she is back in
  the game (`!PauseGate.Frozen`) and NOT merely when the page is hidden: a chest grant arrives during the unlock
  CEREMONY, which is frozen with no panel up, so clearing on "not open" threw the highlight away in exactly the
  gap it was waiting out. A dropped-item pickup also has to set `PauseGate.Tab` — the gate defaults to Map and
  remembers the last page, so "auto-open the inventory" was opening the MAP.
- **The inventory is a GRID with a tooltip and a discard prompt** (`InventoryMenuSystem`): duplicates stack
  into one slot with a count, because nine identical rows tell you nothing and stop being readable exactly
  when the build gets interesting. All of it — slots, icons, tooltip, prompt — is ONE mesh of quads, so a full
  grid costs one draw; text cannot join a mesh, so labels are POOLED entities repositioned rather than
  created. Icons are `ItemIcons`: **8x8 pixel GRIDS authored as strings**, one quad per filled cell, keyed by
  STAT rather than by item so shape says what it does and tier colour says how much — and no art files.
  Cell size floors to whole pixels so an icon never lands off-grid. **Every `ItemStat` must have a grid**: `HeartsMult`
  and `FlamesMult` had none for weeks, so four items (two of them Legendary) drew as BLANK SLOTS, and it took
  a promo screenshot, a generated background and a parse of the file to notice. The multiplier pair reads as
  the flat icon's own object shrunk into a corner with a 3x3 multiply mark — and the sizes are not arbitrary:
  rendered at 8x8, a 6-wide heart with a lit interior reads as a BOWL, a 3-wide up-arrow reads as a CRUCIFIX,
  and a 4x4 multiply sign reads as a BOWTIE. Draw these, render them, and LOOK at them. **Esc is NOT the prompt's cancel**: the
  shell owns Esc and runs first, so it would close the whole menu; cancel is a button and clicking off the
  prompt also cancels.
- **ONE-WAY platforms are a FILTER, not a shape** (`CollisionLayers.OneWay`,
  `SolidCollisionResolutionSystem`). A contact on that layer resolves only when the body is falling AND its
  feet are above the platform's top — velocity alone lets her catch the lip on the way up, position alone lets
  a correction shove her up through it. Deciding it in the game's resolver keeps the engine ignorant of a game
  rule. Enemies are not active on the layer, which is what makes the tutorial's ceiling a door for her and a
  wall for everything else.
- **The tutorial is a COURSE in a band appended BELOW the finished world** (`TutorialRoom`, `TutorialLegend`,
  `TutorialSignSystem`, `HealGateSystem`) — a hand-shaped room, grown downward so every marker, room and decor
  already placed keeps its coordinates. `TutorialLegend.Entries` is the ONE authoring surface: each entry is a
  STATION — caption, key cap glyphs, a `TutorialProp`, and a `Span` of floor — and the room's width is DERIVED
  from the sum, ending just past the exit shaft (it used to span the whole world and leave 400 cells of empty
  hall nobody walked through). Adding a station lengthens the room instead of crowding the others. The props:
  a solid `JumpStep` that cannot be walked around, a `SkullPile` of six placed bodies, a `FloatingSkull` hung
  where a forward swing misses and an up-slash reaches, and a `PitSkeleton` sealed in an OPEN pocket under a
  one-way lid (open, because enemies draw in front of terrain — a buried one is drawn standing in the floor).
  Its exit shaft is carved by SEARCHING upward for a cell the world already left open, never a fixed coordinate;
  **the climb is ONE staircase stepping `LedgeRise` from the floor to the breakthrough**, and a step that lands
  on the ceiling line is NUDGED clear rather than skipped — skipping leaves twice the rise, and 13 cells is
  three more than the jump clears (a sealed box on every seed, the moment the room grew for the pit). Signs are
  drawn as KEY CAPS rather than text saying the key, and one station can be DEMANDED (`TutorialSignNudge`): its
  caption judders ±2 world px and its cap flashes. **Phase the judder off the wall clock, not off the nudge
  timer** — the timer is re-armed every frame the demand stands, so it holds a constant offset and the sign just
  looks misplaced.
- **The heal gate is the one lesson with a wall** (`HealGateSystem`): a dashed red line she cannot pass until
  she has bought a heart back. Dashed rather than solid so it reads as a rule of the tutorial and not as
  geometry; touching it NUDGES the HOLD-TO-HEAL sign instead of explaining itself, because the answer is written
  two paces back. Only `FlamesSettled(Fulfilled: true)` opens it — an abandoned heal spends the flames and buys
  nothing — plus full hearts, since a wall demanding a heal she cannot perform has no answer. And **the tutorial
  cannot be failed**: if the room runs dry while she still cannot afford a heart, the flames are laid out again
  where they were. "Can she afford it" is THREE numbers — held, in flight, and already burnt toward the heart in
  progress — and leaving the third out fires a restock 0.3s into every legitimate heal, the same escrow trap
  `FlameHealSystem`'s own guard documents. She starts one heart down with an EMPTY stock and the room lays out
  exactly `FlamesPerHeart` flames; `RunFlowSystem` reproduces that start rather than a full heal.
- **Tutorial props are published AFTER the rebuild's `RunReset`** (`WorldGenSystem._tutorialProps`), and that
  ordering is not cosmetic. The systems that own flames and bodies sweep everything they own on a reset, on
  their NEXT update rather than inside the publish — so placing props before the reset built the room and had it
  swept away one frame later, on every run after the first. Same shape as the bug that ate the signs (whose fix
  was to clear on `request.Index == 0`, i.e. tied to REBUILDING, not to the reset message). A placed body also
  carries NO `DebrisComponent`: the level already knows where its floor is, the component is what the sweep
  collects, and componentless-and-landed is exactly what `AttackSystem.SmashCorpsesIn` treats as smashable.
- **The tutorial is carved BEFORE the reachability checks, and `HandBuiltFromRow` protects it from them.**
  Carving last sounded right — the room breaks the placement rules on purpose — but carving DELETES the
  generator's spawn and installs its own, and she leaves through a shaft at the world's CENTRE rather than the
  bottom-left corner the generator spawns in. Every guarantee was therefore about a spawn the player never
  starts from, and reachability is not symmetric: measured over 24 seeds, **the exit was unreachable on 13 of
  them** and one opened into a 274-cell pocket. Verified from the real spawn, the existing repair machinery
  fixes all of it — at the cost of relocating the exit on ~1 seed in 6 (logged as a warning; a shorter run
  beats an unwinnable one). Two things had to be taught to keep off: `Cleanup`/`Carve`/`Paint` stop at
  `HandBuiltFromRow` (Cleanup erodes any solid run under `MinSolidRun`, which is precisely what the shaft's
  single-cell ledges are — it dissolved the whole staircase), and `Audit` stops there too, or the design reports
  itself as six `thin` defects every seed. That row is the BREAKTHROUGH, not the band top, because the shaft's
  upper ledges live in the world's own rows. `WorldGenerator.VerifyTutorial` is the check that found all of
  this; re-run it (i.e. just generate) after touching any of the above.
- **Healing is a COMMITMENT, enforced by three rules.** She must be STANDING ON GROUND (airborne is
  silent, not a refusal — a beep on every jump with the key down would be noise, and the sparkle art is
  drawn rising off a floor she is not on); she cannot run, jump or swing while flames go in
  (`PlayerControlSystem` and `AttackSystem` gate on `HealFeedback.Consuming` — H takes precedence); and a
  hit CANCELS it, latching via `HealLockedOut` until the key comes up, because a player who never releases
  would otherwise resume the instant she lands. Two things that bite: the gates read `Consuming` and not
  "is H down", or a REFUSED heal would freeze the player in place with no way out; and zeroing `vx` when
  the lock engages is not cosmetic, because the run block that normally applies ground friction is the very
  block being skipped — left alone she coasts across the room healing serenely. `FlameHealSystem` is
  therefore registered **before** `control`, so the lock reads this frame's state rather than last
  frame's and no heal leaks a frame of running.
- **The heal effect anchors on its own BASE, not the cell centre** (`WitchSprites.HealFx*`,
  `Content/Art/Characters/witch-healing-fx.png`): 5 frames of 32x32 whose ink fills rows 25..31, so the
  origin is `HealFxBaseRow - 9` — the art's ground line minus the collider's half-height, exactly the rule
  the atlas origins use (`FeetRow + 1 - 9`). Centring the CELL instead was the first attempt and visibly
  wrong: it put the ink at +9..+16 from her transform while her feet are at +9, so the whole effect sat in
  the 7px BELOW her boots and read as something lying on the floor in front of her. Verified by measuring a
  screenshot: the ink's bottom edge now lands on y 386 with her feet at 387 (it was 387..407 before). One
  long-lived entity made transparent between heals, like the slash effect, at depth 0.69 just under her.
- **A flame burned toward an unfinished heart is GREEN, not red** (`FireSprites.Flame` — three states now,
  `green_fire.png`, 8 frames in the healing sparkles' own palette). Green is ESCROW: spent as far as the heal
  is concerned, but nothing has been bought with it until the fourth one lands, so it can be neither carried
  nor empty. The row derives the band as `[Flames, Flames + FlamesBurned)` — flames leave from the RIGHT of
  the lit run, so the slot that just went out is the one nearest the empties — which means it needs no
  message to repaint. What DOES need a message is the settling: `FlamesSettled` carries which slots were
  green, published **before** `FlamesBurned` is zeroed, because one frame later that count is gone and
  nothing could know. A fulfilled heal answers it with rising green embers, one `ParticleBurst` per slot on
  the HUD target with a NEGATIVE `GravityScale`; an abandoned one is deliberately silent, since its flames
  are just as gone but nothing was bought and sparks would celebrate a loss.
- **`ParticleBurst` takes a render TARGET**, so a burst can belong to a widget instead of the world — same
  specks, same update, screen-space position. HUD specks get `VisibleComponent` + `CullingExemptComponent`
  from the system, because culling derives visibility from WORLD bounds and would strip them. Adding a field
  beat writing a second particle system, the same call the `Along` line mode made.
- **A refusal is a STATE, so its sound rides an EDGE** (`HealDenied`, answered by `heal-denied`). Hold H
  with two flames and "not enough" is true every frame for as long as you hold, so `FlameHealSystem`
  publishes only on the transition into the refusal — a listener driven by the state would beep sixty times
  a second. Two refinements that matter: only the not-enough-flames refusal sounds (full hearts already
  answers by shaking every heart, and beeping at "you are perfectly healthy" scolds the player for a key
  press that had nothing to do), and a refusal arriving while a won heart is still flashing is SWALLOWED —
  spend your last four flames, win the heart, keep holding, and the next frame is a legitimate "no flames
  left" that would stack an error tone on the success and punish you for not releasing sooner.
- **The heal has three sounds, and the LOOP is gated on `Consuming` alone.** `flame-collect` at contact,
  `flame-ignite` per flame actually spent (`FlameConsumed` — never for one mid-burn when the key came up),
  and `flame-burn` looping while flames are going in. That loop is **the only looping SFX in the game**, so
  it is the only one on an `AudioSourceComponent` rather than a fire-and-forget `PlaySoundRequest`: a
  one-shot has no handle to stop when the key comes up. It must stop on both refusals — a fire roaring
  through "you are already full" tells the player the heal is working.
- **Blinking something white needs a TEXTURE, not a tint** (`WhiteMask`). `SpriteInfoComponent.Color` is a
  multiply tint, so it can only darken — there is no colour that makes a blue flame white. The row swaps the
  icon's `SpriteSheet` to a runtime-derived white silhouette of the same strip and **leaves `AssetKey`
  pointing at the real key**, which works because `SpriteAnimationSystem` only reassigns a sheet when the
  KEY changes while always writing `Source`: the icon flashes white and goes on flickering through its own
  frames. The mask detects straight vs premultiplied alpha rather than assuming (the same art arrives both
  ways — the content pipeline premultiplies, the desktop `file:` loader does not), and getting that
  backwards paints an opaque white block over the icon's transparent margin.
- **The enemy counter WALKS, it never jumps** (`StatsHudSystem`). The displayed number is its own quantity
  chasing the live one, one step per frame at 60/s — so a countdown cull of 166 bodies takes 2.75s of visibly
  counting down rather than a cut, which is the only moment the sacrifice is legible as a sacrifice. Growth
  SNAPS (enemies only appear when a world is built). The count is read from an `EntitySet` with the SAME
  filter `WorldCycleSystem` culls from, so the readout cannot disagree with the system doing the killing. A
  single kill flashes the number red for 0.18s; a CULL deliberately does not, or 2.7s of red would drown the
  per-kill signal. The skull icon is 8 frames on a 32px cell whose ink is only 11x10 — lay out against
  `SkullIconSprites.Ink`, never the cell, or the icon reserves 96 screen px for 30 px of skull.
- **The countdown shows one decimal**, ceiling-rounded at tenth granularity so it can never read `0,0` while
  the cycle still has time. The separator is whatever the machine's culture produces — deliberately not forced,
  because the `x1,0` power readout beside it comes from the same formatting and the two must match.
- **The HUD is the coin number, the coin, the two life rows and the clock — nothing else.** The counter dropped the
  word COINS (the icon says it) and the player's power multiplier (it belongs on the inventory page, beside
  the items causing it); the coin sits to the right of the number, re-placed off the font's measured width
  whenever the digit count changes. Note the coin's ORIGIN is its cell centre, so the offset carries half
  the coin's 6px ink as well as the gap — without that the coin sits flush against the last digit.
- **The pause menu is a TABBED overlay** (`MenuOverlaySystem` owns the shell, `PauseGate` the state):
  **Map** (M/P/Esc), **Inventory** (I), **Controls** (K — it was H until H became hold-to-heal), and Esc always closes; once open, arrow keys step between tabs and a click selects one. **Tab is deliberately unbound** — it is a browser shortcut that moves focus out of the canvas, so on the web build it would eject the player from the game. Every page has its
  own key, so the menu is never somewhere you arrive and then navigate — one key opens, switches, or
  closes by context. The shell owns the dimmer, the panel, the tab strip and the keys; each PAGE is owned
  by whoever owns its data (`MapViewSystem`, `InventoryMenuSystem`) and draws only while its tab is
  active. All of it runs OUTSIDE the pause gate, because it IS the pause — a gated menu could never
  reopen the world it stopped. The Controls page **replaced the HUD's crammed one-liner** (a permanent
  strip of screen for something read once, too short to explain anything); `GameplayFactory` no longer
  builds it. Two things that bit: every menu depth must clear **0.96**, the top of the gameplay HUD, or
  the coin counter and countdown paint straight through the panel; and **Escape used to EXIT the game**
  in `GameRoot` — now removed, since Esc is a menu key (desktop quits by closing the window). That one
  hid from the scripted test, because `input_replay.json` drives action states and never touches
  `Keyboard.GetState()`, so the screenshots passed while the real key quit.
- **The map is derived from the TILE GRID, not from the generator** (`MapViewSystem`): one flat quad per
  run of terrain, plus a dot per enemy / chest / exit / player. Reading the grid means the map is right
  for a generated run AND a hand-authored scene with nothing to keep in sync, and **biome colour is free**
  — each cell draws in its `TilePaintValue.Color`, and every biome band already carries its own rock
  flavour. Two reductions make it drawable at all: cells are downsampled 2:1 **by majority vote** (not
  "any solid", which closes up the 4-cell corridors), then each row is **run-length merged** into one quad
  per run — 113k cells become ~3.4k quads / 13.4k vertices. That ceiling is real: past **65536 vertices**
  `Get16BitIndices` falls back to 32-bit indices, which the Reach profile the WEB build runs on rejects,
  so the mesh would silently stop drawing in a browser. Geometry is baked at absolute HUD pixels with no
  `TransformComponent` and no `VisibleComponent` — the **chrome rule** for overlay meshes (either one pulls
  the entity into `MeshPrepSystem` and double-transforms it). Built once on first open (~100ms in Release,
  while the world is already frozen) and reused until the grid instance changes; markers rebuild per
  opening, which is often enough because the world cannot move while the menu is up. Hiding drops the
  vertex array rather than recolouring thousands of vertices. Steady cost with the map open is under
  0.07ms — it leaves the profiler's table entirely.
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
- **A cast slash is a WORLD object: the effect and the hitbox are pinned to the same spot.** Both anchor at
  `PlayerStateComponent.SwingOrigin` the instant the damaging window opens, and neither moves for the rest of
  the swing. The effect used to be transform-PARENTED to the player, so it slid along while the hitbox (always
  a world-space snapshot) stayed behind — you could see the crescent lying over an enemy that could not be hit,
  and the damage landed on air you had already left. Only the swing's DIRECTION was locked, though the atlas
  tool's own docs claimed the position was too. The rule now: **whatever the player sees of an attack is
  exactly what can damage, in the same place, for the same duration** — that is what makes the swing
  predictable, and it is why the trail damages (it is drawn) and the windup does not (it is not).
- **All THREE swings are one timed pipeline now** (`PlayerStateComponent.SwingKind`): forward, up and down
  share windup -> damaging crescent -> non-damaging-nothing (the trail damages too) -> end, a world-space
  anchored hitbox, one hit per enemy per swing, and the effect as its own pinned entity. They differ only in
  geometry, which sheet the effect samples, and what connecting does: forward recoils her backward, up shoves
  her DOWN, down **POGOES** her (the traversal move, high enough to chain). The placeholder white quad and
  its instant-hit path are GONE — `SlashFlashComponent`, `CreateSlashFlash`, `SlashSize`/`SlashOffset`/
  `SlashFlashSeconds` — so there is no longer a second, invisible way to attack sitting beside the real one.
- **The VERTICAL attacks live on their own 48x96 sheets**, one pair each (pose + effect), because an up-slash
  reaches ~60px above her feet and a down-slash ~60px below while the atlas cell is 40 tall — sized for a
  body. Growing the atlas would re-cut all 32 existing cells and every source rect in `WitchSprites`. The two
  differ ONLY in where the feet sit in the cell (`UpFeetRow` 88, `DownFeetRow` 31): up needs the room above
  her, down below. Both share `VertLegsX = 23` — **not** the atlas's 16, which is the centre of a 32px source
  frame; the artist places her 7px further right in the wider cell, and reusing 16 slides her body sideways
  the instant the sheet swaps. That was measured by aligning her standing lower body against the idle frame
  (dx = -7 on all six frames), and `tools/build-witch-atlas.py` now PRINTS the value it measures the same
  way, so a new sheet cannot quietly disagree with the constant. Anything switching to a vertical clip must
  move the sprite's Size and Origin with it. Up and forward now share one pipeline —
  windup -> damaging crescent -> non-damaging trail, a world-space anchored hitbox, one hit per enemy per
  swing, effect as its own entity so a mid-swing turn cannot move the cast slash — and differ only in
  geometry and which sheet the effect samples (`PlayerStateComponent.SwingUp`). Connecting upward shoves her
  DOWN, the counterpart of the down-slash pogo. **DOWN is still the instant flash quad**: it has no art yet.
  The up pair lives on a **48x96** grid rather than in the atlas, because the slash reaches ~60px above her
  feet and the atlas cell is 40 tall — growing it would re-cut all 32 existing cells and every source rect
  in `WitchSprites` for one animation. That split has a cost to respect: anything switching to an up clip
  must move the sprite's **Size and Origin** with it (or her feet jump ~48px), and `WitchSprites.Strip` now
  names `AtlasKey` on every atlas frame — a null `AssetKey` means "keep the current texture", which was fine
  when one sheet held everything and silently samples 96x40 crops out of a 48x96 image once it does not.
  `tools/build-witch-atlas.py` bakes all four sheets, feet-anchored, with the effect aligned to the body pose
  it was drawn over, and asserts the taller cell never clips the slash.
- **Juice, and where each piece lives.** A connecting blow throws a short WHITE STREAK at the contact
  point (`AttackSystem.SparkAt`) — the contact point is the hitbox∩body intersection, not either centre, so
  clipping an enemy's edge sparks at the edge; the streak tilts down toward the enemy. It reuses
  `ParticleBurst` via a new `Along` vector (line mode) rather than a second particle system. Taking damage
  publishes `PlayerDamaged` (both damage sites) and `CameraShakeSystem` answers with a ~2px, 0.18s jolt,
  registered BETWEEN `CameraFollowSystem` and `CameraSyncSystem`: it offsets the camera ENTITY, since sync
  is the sole writer of the live adapter. The offset is ROUNDED — a fractional camera is the fake-pixel
  blur the zoom rule exists to prevent, and a shake would smear the whole screen. It also removes last
  frame's offset before applying the next, or a shake leaves the camera permanently displaced.
- **A collected coin FLIES to the counter, and the number moves when it lands** (`CoinFlightSystem`).
  Pickup converts the coin out of world space with the camera's OWN view matrix and re-targets it to the
  HUD (`DebrisSystem.LaunchFlight`), so it cannot drift while the camera keeps following; the flight then
  interpolates in HUD pixels along an arc. The wallet is credited on ARRIVAL, which means chest
  affordability now follows the coin landing rather than the pickup. The destination is re-read from
  `HudAnchors` every frame because the icon shifts when the number gains a digit.
- **Changing a component a PREDICATE set filters on needs `Set`, not a `ref` write.** `MasterRenderSystem`
  chooses its entities with `With((in DrawComponent e) => e.Target == source)`, and DefaultEcs only
  re-evaluates a predicate when the component is SET — mutating through `ref` changes the value and
  notifies nobody. Re-targeting a collected coin from Main to HUD in place therefore left it in the MAIN
  draw set while it claimed `Target = HUD`: the world pass drew it through the camera transform at HUD
  coordinates (far off screen) and the HUD pass never saw it. Every field was correct under inspection —
  position, `VisibleComponent`, target, colour, size all logged right — and it still rendered where nobody
  was looking. Anything that retargets or re-layers an existing entity must `entity.Set(component)` after
  editing it. (The sibling trap: `SpritePrepSystem` is `[With(VisibleComponent)]`, and a world sprite gets
  that tag from `CullingSystem` — move its transform into HUD space and culling reads those as world
  coordinates outside the view and STRIPS it, so such an entity must set `VisibleComponent` itself and take
  `CullingExemptComponent` to stop the culler arbitrating a sprite that has left the world.)
- **Sound effects are SYNTHESISED** by `tools/build-sfx.py` (sfxr-shaped envelopes over square/noise/sine,
  deterministic so re-runs are byte-identical). That is a licensing decision as much as an audio one: the
  brief was free sounds with a known origin, and generating them means the origin is that script, no
  attribution is owed, and no third-party terms can change later — plus any sound is retunable by editing a
  number. `GameSounds` is the one authoring surface (keys + volumes, mixed against how OFTEN each fires);
  `SoundEffectsSystem` is the only publisher, translating gameplay messages into `PlaySoundRequest`.
  **`AudioSystem` must be registered** or every request is published into a world nobody listens to and the
  game is silently mute — `PlaySoundRequest` is fire-and-forget, so nothing reports the omission. A
  countdown cull deliberately plays no death sounds (150 at once is a wall of noise).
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

## Staged scenes and 60fps capture

**These are dev tools that LIVE HERE now** (`Gameplay/Systems/SceneStagingSystem.cs`,
`docs/scene-staging.md`), because the same machinery was built from scratch and thrown away THREE separate
times to make promo material, costing hours of rediscovery each time.

`MONODREAMS_SCENE_STAGE=boss|chest|inventory|loaded` drops the running game into a filmable situation — her
beside a padded Necromancer with a spell build and hardened bodies gathered onto her floor, beside an
affordable diamond chest, holding the whole item table, or simply loaded into normal play. **With the
variable unset the system is not even constructed**, which is the only "off" that cannot be got wrong.

Everything is granted through REAL items and the pools are filled a frame LATER, because
`PlayerStatsSystem` reconciles hearts and flame slots from the loadout every frame: a poked `Max` is
overwritten before it is ever drawn, and filling on the GRANT frame fills the maxima that are about to
change (5 hearts of a pool becoming 9). The two things that make a take usable rather than a bug report are
the ones nobody guesses: arming `TutorialGate.Crossed` — or enemies are frozen and there is no clock —
while SUPPRESSING `CountdownSpellSystem`, whose answer to that same edge is to freeze the world and fly the
camera across the level to the boss; and probing the tile grid for a genuinely standable flat span instead
of aiming at a coordinate, since in a generated world "beside the boss" is wherever his floor happens to
keep going.

`MONODREAMS_SCREENSHOT=raw` adds the capture mode PNG cannot be — the backbuffer's `Color[]` reinterpreted
via `MemoryMarshal` and written synchronously, ~57fps sustained at 1280x720 against PNG's ~15-26, at
3.5MiB a frame (a 20s take is 4.2GB, hence `MONODREAMS_SCREENSHOT_MAX_FRAMES`). `tools/frames-to-gif.py`
assembles it under three rules that were each an artefact first: nearest-neighbour ONLY when the reduction
FACTOR is whole — tested on the factor, NOT on divisibility, or the tool's own 3x default (1280/3 = 426.67)
falls through to area-averaging and softens every pixel of the art it exists to preserve — ONE shared
palette with no dither so colours cannot crawl between frames, and time-based sampling so an uneven capture
holds a frame instead of juddering the whole clip.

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

**A clone with NO licensed music still builds and runs.** `Content/Music/*.ogg` is gitignored — the
Epidemic Sound licence covers shipping those tracks inside the game, not publishing them as source from a
public repo — and MGCB hard-fails on a missing input, so before this a fresh clone could not build AT ALL
(five `error : The source file … does not exist!`). `Content/MusicPlaceholders.targets`, imported by both
heads, copies `tools/placeholder-track.ogg` (2s of our own silence) over any absent track, taking the track
list from `Content.mgcb`'s own `#begin Music/` blocks and NEVER overwriting a real file. It warns
**GMTK0001** naming every silent track on EVERY build, because it hashes each track against the placeholder
rather than trusting a marker file — that is what makes the tenth build as loud as the first, where a stale
marker would mean a mute release nobody was warned about. `tools/publish-itch.sh` refuses to package a tree
containing one, checked before any build runs. And `MediaPlayerMusicPlayer` answers a `Song` that fails to
load with silence plus one Warning — it must `MediaPlayer.Stop()` in that catch, because MediaPlayer holds
ONE stream and a track swap only fades the outgoing one DOWN: doing nothing there ramps the OLD track back
up under a system that believes the new one is playing.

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
