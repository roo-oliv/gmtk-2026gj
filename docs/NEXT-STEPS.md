# Next steps

The project has the 12 installed modules (incl. the native `level-editor`), a working content
pipeline on **both** desktop and web, a `ScreenController` architecture, and a base
`PlaygroundScreen` that renders a sprite + bitmap-font text (verified running on desktop). This
file records what was done and what remains.

## Status: ROGUELIKE WORLD-RUN prototype (GMTK 2026 "COUNT DOWN") — current build

**The world is assembled from STOCKED LAYOUTS and its level design is machine-checked**
(2026-07-25, second pass). `Gameplay/Generation/` stitches an 880x320-cell (7040x2560px) multi-biome
world out of 8 hand-authored `RoomTemplate`s (ASCII at 4 cells/char; two of them span 2 slots) over a
spanning tree + loops, with Z-shaped vertical corridors that dogleg through the bedrock band between
two rooms. Two checks run every generate and are the reason the layouts hold up:

* `JumpReachability` — simulates the real controller arc and BFSes standable cells, so "reachable" means
  the player's jump can do it, not that a flood fill connected it.
* `LevelDesignRules` — named placement rules over cells (`squeeze` / `aisle` / `headroom` / `thin` /
  `perch`) with limits in player units. Reachability cannot see a pair of platforms with a 1-cell slit
  between them (a cell nobody can stand in is not a cell it wants); this can, and it also catches the
  thin-slab look as geometry rather than leaving it to the eye.

All 8 layouts report clean on both. Assembled worlds report 0-6 rule-breaking cells out of ~240k and
0-4 unreachable rooms out of 25-30 (~95% reachable, exit always reachable); every slab the generator
paints is rule-checked before it goes down, and a `Cleanup` pass tidies what corridor cuts leave.
Decoration is contextual (fringes under overhangs by rock flavor, floor props and wall torches by
biome, water/lava falls into the pool below them, pools as recessed basins in the floor row).
`MONODREAMS_WORLD_MAP=1` dumps a text map of a seed.

**Known gap:** the 1-4 rooms a seed still strands are corner rooms whose forced repair chimney does not
take. The generator relocates the exit into reachable space and logs the deficiency loudly, so a run is
always completable; the fix is to make `ForceConnect` verify its own passage rather than trusting the
cut. The scratchpad harness (`gencheck`, 4 source files + a Logger shim, ~1s to build) is how all of
this was measured — worth rebuilding if the generator is touched again. Scale is paid for by STREAMING — tile
sprites bake per 16-cell chunk around the camera, enemies sleep beyond
`PlayerTuning.EnemyActivationRadius`, and `MasterRenderSystem` no longer allocates to sort — so
per-frame cost tracks the view, not the world (289 enemies, solid 60fps desktop; runs in Chrome).
`MONODREAMS_SCENE=<id>` still boots and edits the authored `proto` arena. Two engine defects fell out
of it and are fixed: overlapping bodies now DEPENETRATE (a swept solve from inside a collider was
teleporting the player out of the world), and `file:` art keys fall back to the MGCB content key, which
is what makes art render in a browser at all.

**Then it was profiled** (`MONODREAMS_PROFILE=1`, per-system timing at the gate seam): the frame went
**5.0ms -> 2.4ms** on desktop by deleting work the ECS was doing for nothing. In order of cost: enemy
look-ahead probes scanned EVERY collider in the world (~70k rect tests/frame -> grid cell lookups,
1.52ms -> 0.21ms); `HierarchySystem` ran five passes/frame over every ChildOf entity and every baked
tile was one (1.42ms -> 0.23ms by baking tiles unparented, in world space); `CullingSystem`
bounds-tested thousands of streamed tiles the streamer already keeps inside the view
(`CullingExemptComponent`, 0.38ms -> 0.09ms); the ~300-enemy collider debug overlay cost ~0.4ms plus
~300 dynamic draw calls (now off by default). Web-specific: every log line went to `console.log`
TWICE and Debug level was on, so a world bake emitted hundreds of expensive console calls. **Next
lever** (unmeasured in-browser, ~1.4ms of the remaining 2.4ms desktop): terrain is still one sprite
ENTITY per cell — batching a chunk into one textured mesh would remove the per-tile spritePrep, sort
and SpriteBatch quad work. That needs the engine's mesh path to carry a texture
(`VertexPositionColorTexture`), which is CORE_TENETS §10's "native tile-layer batching primitive".

The design pivoted (2026-07-23) to a roguelike world run: RoR2-style progression, Dead Cells/HK
combat, one hand-built open world for now. `Screens/GameplayScreen.cs` runs the loop:

- **The clock IS the countdown**: 2:00 per world (`PlayerTuning.WorldSeconds`), big numeric timer
  top-right (red under 20s). Zero → run over. Reaching the world EXIT (right edge) banks the
  remaining time as a bonus on the next world's clock (`RunFlowSystem`). Flower/petal theme is gone.
- **Combat** (`AttackSystem`): HK-style short sword — J/C/X/click slashes facing/up, airborne
  down-slash POGOES on hit (PogoSpeed −580: the bounce round-trip must BEAT SwordCooldown or
  pogos can't chain); every connect RECOILS the player opposite the slash (side hits own vx
  briefly via `AttackRecoilTimer` — jumps stay free; up hits push down) and EXTRACTS LIFE FIRES
  (`LifeFireSystem`): every 2nd connecting hit prises ONE red fire (one point) out of the enemy —
  the meter's own 8x8 flame — drifting ~40px along the attacker→enemy vector, then floating (no
  gravity, gentle bob); touch to burn it back into the meter — at full life they're left floating,
  and they go out on reset. Damage = base × the loadout's power multiplier. Enemies knock back,
  stagger, and pay a bounty on death. **Touch damage** (`EnemyContactSystem`): life loss +
  knockback + invuln window; empty → run over. Thorns cost 1 whole life and rewind to the last
  safe ground.
- **Life is FIRES, on a 10-point pool** (`LifeHudSystem` + `FireSprites`, art in
  `Content/Art/HUD/`): 1 point = one red fire, 2 = one blue fire, and the player starts on FIVE
  BLUE FIRES lined up top-left (no numbers — a slot down to its last point turns red, a spent slot
  stays a dim ash ghost so the row's width still reads as the whole pool). Every player-facing
  number is therefore a small whole count of fires: weakest touch 1 (walker/flyer/hopper), dripper
  and thorns 2, lunger 3; the cycle step ROUNDS (1 → 2 → 4 → 9) so the meter never has to draw a
  fraction. Enemy pools are on the same scale against `SwordDamage 1.2` — walker 3, flyer 2,
  lunger 4.5, hopper 2.5, dripper 1.5 points, i.e. 2-4 hits each. The HUD row Freezes in Edit
  (HUD-target sprites; `HudPreviewSystem` only re-projects screen-space TEXT).
- **Enemies** (`EnemyBehaviorSystem` + `EnemySpawnSystem`, spawn points scene-authored via
  `gmtk.EnemySpawn`): WALKER (patrols, flips at walls/ledges — probes must only hit PASSIVE
  colliders or a walker sees itself as a wall and freezes), FLYER (hover + chase in range),
  LUNGER (telegraphed windup → dash), and the WORLD BOSS (heavy leashed lunger at the world's
  center; slower charge, longer 0.85s windup with an ACCELERATING color flash — 3→14 Hz — as the
  telegraph) whose death opens the **boss gate** (`gmtk.Gate` wall — collider toggles).
- **Economy**: kills pay coins; **chests** (`ChestSystem`) — 18 scene-authored candidate spots
  (`gmtk.ChestSpawn`), each run deals 3 high (A/S items, 25c) / 5 medium (B/C, 12c) / 10 low
  (D/E, 5c) across them semi-randomly (seed via `MONODREAMS_SEED` for deterministic replays).
  E opens within reach; the chest-open branch is replay-verified (seed 42: 3 walker kills →
  Spot06 Medium for 12c → "Warden's Chain [B]"). **Items** (`Items.cs`): power up, speed down
  inversely (`SpeedFactor = 1/(1+0.35·Σpower)`, floor 0.45) — item-free is Meat-Boy fast (360),
  heavy is HK slow. **Inventory menu** (Tab, `InventoryMenuSystem`): freezes the WHOLE world
  (clock included — `PausableSystem` gate around the gameplay block); ANY item gain (chest or
  ground pickup) AUTO-OPENS it; 1-9 drops an item on the ground (`DroppedItemSystem`: walk-over
  re-pickup after 1.5s — which also auto-opens; drops evaporate on reset).
- **World** (`tools/gen_proto_level.py` → `proto.mdscene`, 72 entities): ~6400px open side-scroller,
  spawn left edge / exit right edge / boss arena center, thorn pits, platform chains, follow camera
  (`CameraFollowSystem` + bounds from the collider AABB). Collision layers: Solid(0) player-terrain,
  Hazard(1), Goal(2), Enemy(3) touch sensor, EnemySolid(4) enemy-terrain — resolution honors 0+4.
- Deferred deliberately: multiple worlds/biomes, the map screen, dynamic world generation.

## Status: previous iteration (superseded) — platforming prototype

`Screens/GameplayScreen.cs` is the default non-editor screen: it boots the native
`Content/Levels/proto.mdscene` level (solids, thorns, grapple handles/checkpoints, spawn, goal —
all component-serialized scene entities; game components registered via
`Gameplay/GameComponentSerializers.cs`) and composes the full base gameplay:

- **Movement — Hollow Knight / Silksong feel** (`Gameplay/Systems/PlayerControlSystem.cs`):
  constant brisk walk (near-instant accel, air control ≈ ground), floaty controlled jump —
  velocity held while the button is down (variable height), cut on release, half-gravity apex —
  with coyote time + generous jump buffer; wall slide (hold toward wall) + wall jump with input
  lock. All feel constants live in `Gameplay/PlayerTuning.cs`.
- **Grappling hook — 8-directional, Hornet-style** (`Gameplay/Systems/GrappleSystem.cs`) —
  thrown AT WILL (X/J or left click; no target indicator): the throw travels along the held-keys
  aim (facing default), a miss just flashes the rope. It anchors on PLAIN handles only (permissive
  snap radius 68), is blocked by solids and thorns, and **consumes every unused flower bud it
  passes** (tighter 34px corridor so the tricky bud's thorn shield still gates the lazy shot).
  Buds are pickups, not anchors — also collected by player touch (`BudPickupSystem`), and they
  VANISH when consumed (restored on run reset). Hold to pull; **momentum is deliberately small**
  (`GrappleMomentumKeep` 0.35, arrive-keep 0.25 + a small hop) — a reposition tool, not a
  slingshot. Mandatory path anchors must be PLAIN handles. Door sills use ONE seamless walk
  collider under several flush visuals — flush-adjacent colliders seam-catch the swept test.
- **Fixed room camera** (`Gameplay/Systems/FixedRoomCameraSystem.cs`) — Celeste-style: the level
  is a grid of camera-sized rooms (`PlayerTuning.RoomWidth/Height` = 1280x720, grid anchored at
  the origin); the camera sits at the center of the player's room, easing quickly across room
  transitions and snapping on teleport-scale moves. Replaces `CameraFollowSystem`; the player
  carries no follow-target component.
- **Countdown lives** (`PetalCountdownSystem` + `FlowerHudSystem`): **3 flowers** of 5 petals,
  **one petal per second** (15s base), consumed left to right. The HUD keeps ALL max-flower slots
  in fixed bottom-center positions — a consumed flower leaves a **gray ghost slot** (fallen petals
  gray out inside the current flower too). Exactly **3 flower buds** in the level (+1 flower each,
  one use, no checkpoint/save mechanic): one easy, one tricky (thorn-shielded, needs the 45° shot
  from a specific perch — Celeste-strawberry energy), one a small detour. Thorns cost the whole
  current flower and **rewind to the last stable ground stood on** (Hollow-Knight-style hazard
  recovery); last petal → run reset. `T` pauses the countdown (debug aid), `R` manual reset. Thorn
  pits sit on thin solid slabs so an invulnerable fall lands instead of leaving the world.
- **Run loop** (`RunFlowSystem`): goal touch → short celebration (countdown frozen) → full reset;
  everything resets each run (petals, checkpoints re-armed, camera snapped).
- Camera: scene camera entity + `CameraFollowSystem`/`CameraSyncSystem`, follow bounds computed from
  the level's collider AABB at load.

Layers: `CollisionLayers` (Solid 0 / Hazard 1 / Goal 2); resolution is filtered to Solid only
(`SolidCollisionResolutionSystem`) so hazard/goal contacts are pure sensors. The player is code-built
(never serialized); the level is scene data. The editor (`MONODREAMS_EDITOR=1`) binds the SAME
`proto` scene — edit + Save, then rebuild/run the game to play it.

**Gotchas found:** `SpriteInfoComponent.Color` serializes as a base64 STRING (`byte[]` under
System.Text.Json), not the `[r,g,b,a]` array the scene-format doc shows; the `debug` module was in
`monodreams.json` but missing from the repo — the unanchored `debug/` line in `.gitignore` had
swallowed `Gmtk2026.Core/MonoDreams/debug/` (now re-vendored from the engine repo and the ignore
anchored to `/debug/`). `tools/gen_proto_level.py` is the level's one-shot bootstrap/design record —
re-running it OVERWRITES `proto.mdscene`, so once the editor owns the file, don't.

### Prototype next steps

- Playtest & tune `PlayerTuning` (run speed, jump, grapple pull, petal seconds).
- Gameplay under the editor: register the gameplay systems in `EditorScreen` wrapped in
  `GatedSystem(child, EditTimeBehavior.Freeze)` so the transport's Play button playtests in-editor.
- Then (from the design): buffs, modifiers, currency (time + skipped checkpoints), biomes +
  gate levels, dynamic level generation.

## Status: editor composed and running

The full `EditorOverlay` is composed over `Screens/EditorScreen.cs` and verified running on desktop
(`MONODREAMS_EDITOR=1`): toolbar, transform gizmo, selection, undo/redo, inspector, systems panel,
context menu, viewport tabs, status bar, and native `.mdscene` load — all 35 systems woven through
the two `EditorPipelineRegistrar`s, over a demo scene of three selectable/movable sprites. Both heads
build. What remains is polish (below) and building the actual game.

## 1. Native level editor (`level-editor`) — DONE (installed + LDtk-decoupled)

The `level-loading` + `level-editor` modules are installed and build on desktop **and** web with
**no LDtk dependency at all** (no vendored LDtk project, no `LDtkMonogame` NuGet).

`level-loading` had shipped coupled to LDtk *runtime types* even though the boot path is native-only
(`.mdscene` via `SceneReaderSystem`); `level-editor` itself had none (only doc-comment mentions).
Since we own the source, the coupling was removed rather than satisfied. Exact changes:

- **`Message/EntitySpawnRequest.cs`** — dropped `using LDtk;` and the `LayerInstance Layer` member
  (zero readers; the full constructor that took it was never called — only the lightweight
  `("prefab:<id>", pos)` form is used by `PrefabFactory`).
- **`Component/Level/CurrentLevelComponent.cs`** — was `readonly struct CurrentLevelComponent(LDtkLevel)`;
  now holds a plain `string LevelIdentifier`. Nothing read `.LevelData`; the type is kept because
  `EditorTransport` does `Remove<CurrentLevelComponent>()` on Restart.
- **`System/Level/LevelLoadRequestSystem.cs`** — removed the LDtk world load and the entire legacy
  `enableLegacyLdtkFallback` path. Constructor is now `(World world, Func<string,bool>? tryLoadNativeScene)`
  (the `ContentManager content` and `enableLegacyLdtkFallback` params are gone). Native scene hit →
  loads via the reader; miss → fails loud.

**If you ever `monodreams add level-loading` again from upstream, re-apply these three edits.**

### Done: how it's wired (for reference)

`EditorScreen` mirrors the reference (`MonoDreams.Examples.Core/Screens/LevelSelectionScreen.cs`):
two `EditorPipelineRegistrar`s, a `DrawLayerMap`, Main/UI/HUD render targets, its own cursor pipeline,
and `new EditorOverlay(world, camera, layers, content, chromeFont, gd, spriteBatch, viewport,
new EditorInputBindings(), debugDir, requestExit, setOsCursorVisible, sceneId, projectContext: null,
session: new EditorSession())`. `GameRoot` gates it on `MONODREAMS_EDITOR=1` and boots `RunMode.Edit`.
Simplifications for our standalone: no menu UI, and no game-side `InputMappingSystem` (there are no
gameplay keys to suppress) — the overlay's raw-keyboard shortcuts drive it directly.

### Editor host wiring — DONE (mirrors the Demos head)

`GameRoot` now carries the full editor host wiring from `MonoDreams.Demos/Game1.cs`: first-update +
on-resize `EditorHiDpi` (crisp chrome at device resolution on Retina, `ViewportManager.DevicePixelRatio`),
`Window.AllowUserResizing` under the flag, `EditorRunFlag` (`--editor` or `MONODREAMS_EDITOR=1`),
GraphicsDevice states, a resolved `EditorProjectContext` (via `Gmtk2026.Core/Content/game.mdproj` —
**Save is enabled**, writing `Content/Levels/<id>.mdscene` into the source tree), and a seeded
`EditorSession` (the boot tab is named `playground`). `EditorScreen` mirrors `DemoEditor`: PPMondwest
chrome font, the engine's `DefaultEditorKeys` woven as `editor.keys` (with modal suppression), and the
Load-time `BindScene` wiring (optional bound-scene load + Scenes catalog). Code-built demo content is
deliberately NOT `SceneObjectComponent`-tagged (the Demos pattern) — Save captures only editor-authored
entities, so the boot-time scene load never doubles the code-built props.

### Pixel-art authoring wave — DONE (palette, layers, animations, prefab fixes)

The editor is now a real level-design surface for pixel art (`Gameplay/GameplayLayers.cs` is the
single game-side authoring surface both screens share):

- **Asset palette over `Content/Art/`** (committed drop folder, `Content/Art/MANIFEST.md` documents
  the conventions): the editor scans + loads the SOURCE tree when the project resolves — drop a PNG,
  press the toolbar Refresh, place it, **no rebuild**. `file:` keys resolve source-first in dev game
  runs too and fall back to the output copy (`Content/Art/**` is csproj-copied); web/ship still
  wants the MGCB graduation (Save warns; `SceneLint` lists the keys).
- **Tilesets**: a `(32x32)`-style filename auto-slices into per-cell palette cards (PNG IHDR
  dimensions only — the scan never decodes); `slices.json` sidecars override. Card labels show the
  distinguishing tail (`r00c01`), not a truncated folder path.
- **Animations (new engine primitive)**: a `Name.anim/` folder of numbered PNGs becomes ONE
  animated palette card; placing it adds `core.SpriteAnimation` (frames as `file:` keys, 0.12s
  default, looping) driven by the new `SpriteAnimationSystem` (rendering module — mutates
  `SpriteInfoComponent` SOURCE fields; serializer `core.SpriteAnimation` registered engine-side).
  It runs inside the gameplay pausable block in `GameplayScreen` and is **Freeze-gated in the
  editor** (authored sprites hold frame 0 in Edit — press ▶ Play to preview; keeps saves + prefab
  diffs byte-stable).
- **LDtk/Tiled-style layers**: `GameplayLayers.GameLayer` (Background/BackDecor/Terrain/Decor/
  Markers/Characters/Effects/Foreground/Cursor) is the ONE `DrawLayerMap` both screens build; the
  palette's band selector exposes the five ART bands. Colliders are separate from art: the palette's
  **Triggers section** places the gameplay markers one-click — Solid Box (layers [0,4] passive),
  Thorns (+`gmtk.Hazard`), Boss Gate (+`gmtk.Gate`), Exit (+`gmtk.Goal`), Player Spawn / Chest Spot /
  Walker / Flyer / Lunger / Boss (collision-less markers + their `gmtk.*` component via the new
  `TriggerType.Configure` hook; `TriggerType.ActiveLayers` scopes the box). Same `EntityInfo.Type`
  strings as `tools/gen_proto_level.py`, so authored and generated markers are indistinguishable.
- **Pixel-art defaults**: snap ON, 32px grid (= the snap step = the displayed grid; overlay ON),
  hold-drag paints one tile per grid cell (stroke spacing = grid step when snap is on, per-stroke
  visited-cell dedup, and a cross-stroke guard: re-clicking a filled cell is a logged no-op).
- **Prefab bugs fixed**: (1) `GameplayScreen`'s reader now wires the `PrefabExpander` + `file:`
  texture loader — an editor-authored scene with prefab instances / palette art **boots in the
  game** (it used to fail loud at load); (2) the shelf's layout cache now keys on the active bottom
  tab, so the Prefabs tab always lays out its cards (the "prefab shelf shows nothing" symptom);
  (3) prefab card thumbnails/ghosts resolve content-key sprites through the loader's new content
  fallback (no more magenta `Textures/pixel` cards).
- Engine premises updated in place (`level-editor/docs/premises.md`, `rendering/docs/premises.md`,
  `scene-format.md`) — the vendored fork is the source of truth; upstream these when convenient.

### Paint wave — DONE (IntGrid painting, autotiling, auto-colliders, live previews)

The LDtk-style workflow on top of the palette wave:

- **Paint tab + brush.** The shelf's third tab lists the grid's paint values (Wall, Spikes) as
  color-swatch cards + an Eraser; click arms the brush, hold-drag paints cells (fast drags
  interpolate — no holes), one undo step per stroke. First paint auto-creates the scene's
  `PaintGrid` entity from `GameplayLayers.CreateTileGrid()`.
- **Paint VIEW.** While the Paint tab is active the viewport overlays every painted cell as a
  translucent colored block + a brush preview on the cursor cell; switch to Assets and you see
  exactly what the player sees. Ops: `panel:tab paint`, `paint:Wall|Spikes|erase|none`.
- **Autotiling.** A paint value carries a tileset + a 16-case exposure rule DSL
  (`GameplayLayers.TerrainAutotileRules` maps the Treasure Hunters Terrain sheet: 3×3 island,
  column, row caps, isolated block, top/interior random alternates). "If the tile above is not
  wall → ground top" is exactly the U-bit of the mask. Rules/values are Inspector-editable per
  scene (they live on the grid component).
- **Auto-colliders.** The bake greedy-merges painted cells into the FEWEST rectangles per value —
  Wall bakes passive [Solid, EnemySolid] boxes, Spikes bakes [Hazard] boxes + `gmtk.Hazard` via
  the `ConfigureTileCollider` hook. Verified in-game: the player stands on painted terrain and
  painted spikes hurt ("Thorns! -15 HP"). Bake products NEVER serialize — the scene stores cells +
  values only; every load re-derives, so updating a tileset PNG or a rule re-skins the world
  (Blender-material iteration). `TileGridBakeSystem` runs in BOTH screens.
- **Live previews.** Animated asset cards, prefab cards (animated dominant sprite), and the
  placement ghost all cycle frames in the shelf; toolbar Refresh re-skins placed `file:` sprites +
  re-bakes grids in one action.
- **Headless-channel fix.** `CursorPositionSystem.SkipDerivation` (paired with
  `CursorInputSystem.SkipHardwareRead`) keeps injected op-cursor state authoritative — required
  for scripted paint/placement runs now that the palette is woven after `cursorPosition`.

Follow-ups (named, not blocking): an in-editor rule EDITOR beyond the Inspector's DSL string; a
prefab-stamp render mode per paint value (v1 renders tiles/colliders only); marching-squares-style
8-bit masks for inside corners (the sheet has the pieces); per-value brush sizes.

### Layers wave — DONE (editor-over-gameplay, scene layers, dual rules editor, restart undo)

- **The editor runs over the REAL game now** (CORE_TENETS §9 finally realized): `EditorScreen` is
  deleted; `GameplayScreen` composes the `EditorOverlay` under the flag (gameplay blocks
  Freeze-gated, overlay-provided cursor, `RebuildCodeContent` respawns player/HUD). ▶ Play in the
  editor plays the actual game with the player; Restart reloads scene + code content — and is
  **one-level undoable** (a pre-restart world snapshot rides a `RestartUndoCommand`; Ctrl+Z brings
  discarded edits back).
- **Scene layers** (`core.SceneLayer` entities — name/order/visible/locked): the Entities panel is
  the layers panel (layers on top, eye/lock click zones, `>` marks the ACTIVE layer, `(paint)`
  kind suffix); context menus create (New Layer / New Paint Layer), rename (name modal), reorder
  (Move Up/Down); members parent to their layer (`ChildOf`), and their serialized `layerDepth`
  becomes a WITHIN-layer key — the draw remap (`SceneLayerSystem`, both screens) derives final
  depths from layer order, so reordering never rewrites member data and legacy layer-less content
  is untouched. Hidden layers ship hidden.
- **The shelf follows the active layer** (bands/chips/Paint tab retired): active Sprites layer →
  asset/prefab cards place onto it (locked layer refuses); active Paint layer → its value cards +
  the colored paint view. A legacy `PaintGrid` upgrades to a Paint layer on first paint.
- **Dual autotile rules editor** (layer menu ▸ Edit Autotile Rules…, ops `rules:*`): 16 exposure
  cases as 3×3 glyphs + real-art tile thumbnails, click-case-then-click-sheet to assign
  (multi = random alternates), a live-synced DSL view, Save → immediate re-bake. Raw string still
  editable in the Inspector.
- **Grid**: quieter base, minors fade in density steps on zoom-out, majors persist.
- Follow-ups (named): drag-to-reorder layers + drag entities between layers in the tree; undoable
  visibility/lock toggles; glyph icons (eye/padlock meshes) for the text toggles; diagonal (8-bit)
  masks for inside corners; per-case DSL text editing inside the modal.

### Workspaces wave — DONE (top-bar workspace tabs, rules workspace, hierarchy glyphs, HUD layer)

- **Workspace tabs** at the window top bar's left (`[Level Editor | Autotile Rules]`,
  `WorkspaceTabStripSystem` + `EditorShellStateComponent.ActiveWorkspace`); Undo/Redo/Refresh
  right-anchor in the same bar; the `+Box/+Poly/-Col/+Vtx` text buttons moved into the entity
  menu's **Collider ▸** submenu (Add Box / Add Polygon / Add Vertex / Remove Collider).
- **The Autotile Rules workspace** replaced the floating modal (`AutotileRuleEditorSystem`
  reworked): left = rule-set list (every grid layer's values + `+ New Rule Set…` → the name
  dialog), center = the 16 cases + Visual/DSL toggle, right = tileset binding (`Change Tileset…`
  → filterable sheet picker) over the sheet grid. **Edits are live + undoable**
  (`PaintValueEditCommand` / `AddPaintValueCommand`, keyed by stable value id) — no Save/Cancel,
  the world re-skins as you click; the arrow value-switcher + its hint text are gone. Ops:
  `workspace:*`, `rules:new/tileset` (plus the existing `rules:*`).
- **Hierarchy polish**: layer rows lead with MESH glyphs — the ACTIVE radio (sets the placement/
  brush target; the row body only selects), the eye, the padlock (`EditorIcons` Eye/Lock/Radio
  set); the Entities tab gained a panel toolbar with **+ Add** (dropdown: Empty Entity / Entity
  Layer / Indexed Layer) and **focus** (centre the view on the selection —
  `CameraNavSystem.FrameSelected`, op `view:selected`). "Paint" is now "Indexed" in every label.
- **The palette is editable in place**: the shelf's paint cards end with a **"+ New"** card (same
  create flow as the workspace); `ArmPaintByName` prefers the ACTIVE layer's palette.
- **HUD layer** (`SceneLayerComponent.ScreenSpace`): the game screen groups its code-built HUD
  texts under a locked, never-serialized "HUD" layer (Blender-collections reading in the tree);
  `HudPreviewSystem` projects them INTO the camera entity's frame while Paused ("fixed over the
  camera, not the editor viewer") and restores the real HUD pass on Play; `SceneLayerSystem`
  excludes screen-space layers from band slicing. Plain game byte-identical.
- Follow-ups (named): register serializer stubs for `SceneObjectComponent`/`VisibleComponent`/
  `DrawComponent` so world snapshots (Play, create-command captures) stop warning per entity;
  HUD-preview support for SPRITE members (text-only today); a real two-option dialog for the
  layer-kind question if the dropdown ever feels too thin; drag-to-reorder rule sets; the dirty
  dot is latch-based (an undo back to the save point still reads dirty).

### Editor follow-up

- **Gameplay under the editor.** When you add gameplay systems, wrap game-logic/physics/camera-follow
  in `GatedSystem(child, EditTimeBehavior.Freeze)` so they freeze in Edit; keep render/input/cursor/
  `HierarchySystem` ungated. The transport's Play button flips `RunMode` to run them in-editor.
  (`logic.spriteAnim` in `EditorScreen` is the first Freeze-gated example.)
- **Per-frame durations / events on animations.** `core.SpriteAnimation` is data-complete for
  per-frame `duration`s (the Inspector can edit them); an `anim.json` sidecar for authoring
  durations per folder, and animation EVENTS (footsteps, hit frames), are the obvious next steps.
- **Web `file:` keys.** The web head has no source tree and no `Content/Art` copy — `file:` art is
  magenta there until keys graduate to MGCB content. Fine for the jam's desktop loop; graduate
  before a web build you care about.

## 2. Dialogue (`dialogue`, YarnSpinner) — if you want branching dialogue

Its `YarnSpinner{Importer,Processor,Writer}` are MGCB content-pipeline classes needing the
build-time `MonoGame.Framework.Content.Pipeline` (desktop) and the KNI content-pipeline package
(web) — not injected by the module. Add those packages to `Gmtk2026.Core` (desktop-conditioned and
web-conditioned, mirroring the engine csproj), then `monodreams add dialogue`, then wire the MGCB
`/reference:` to the game DLL per the module's post-install notes. Also needs a content build (see
below).

## 3. Content pipeline — DONE (desktop + web)

`Gmtk2026.Core/Content/Content.mgcb` is built by both heads and a bitmap font loads at runtime
(verified). To add assets, drop the file under `Gmtk2026.Core/Content/` and add a `#begin … /build:`
block to the `.mgcb`:

- **Desktop:** `MonoGame.Content.Builder.Task` + a `MonoGameContentReference` to the `.mgcb`, with
  `/reference:` to `MonoGame.Extended.Content.Pipeline.dll` for the `BitmapFontImporter`
  (in `Gmtk2026.Desktop.csproj`).
- **Web:** the KNI builder (`/platform:BlazorGL`) via `KniContentReference`, with a macOS/Linux
  FreeImage/freetype shim borrowed from `dotnet-mgcb` and `/reference:` to
  `KNI.Extended.Content.Pipeline.dll` (in `Gmtk2026.Web.csproj`; build desktop once first so
  `dotnet-mgcb` is cached). See `docs/engine/web-targeting.md`.
- **Audio assets** (`.wav`/`.ogg`) use the built-in `SoundEffectProcessor` (no extra `/reference:`).
- **Dialogue/Yarn** would additionally need the content-pipeline packages from §2.

## 4. Web audio gotcha

Browsers keep the AudioContext suspended until the first user gesture. A standalone web head must
resume it on first pointerdown/keydown (the engine's shared web host does this in `host.js`). See
`docs/engine/web-targeting.md` (Audio).
