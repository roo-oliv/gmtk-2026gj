# Next steps

The project has the 12 installed modules (incl. the native `level-editor`), a working content
pipeline on **both** desktop and web, a `ScreenController` architecture, and a base
`PlaygroundScreen` that renders a sprite + bitmap-font text (verified running on desktop). This
file records what was done and what remains.

## Status: ROGUELIKE WORLD-RUN prototype (GMTK 2026 "COUNT DOWN") — current build

The design pivoted (2026-07-23) to a roguelike world run: RoR2-style progression, Dead Cells/HK
combat, one hand-built open world for now. `Screens/GameplayScreen.cs` runs the loop:

- **The clock IS the countdown**: 2:00 per world (`PlayerTuning.WorldSeconds`), big numeric timer
  top-right (red under 20s). Zero → run over. Reaching the world EXIT (right edge) banks the
  remaining time as a bonus on the next world's clock (`RunFlowSystem`). Flower/petal theme is gone.
- **Combat** (`AttackSystem`): HK-style short sword — J/C/X/click slashes facing/up, airborne
  down-slash POGOES on hit (PogoSpeed −580: the bounce round-trip must BEAT SwordCooldown or
  pogos can't chain); every connect RECOILS the player opposite the slash (side hits own vx
  briefly via `AttackRecoilTimer` — jumps stay free; up hits push down) and sheds LIFE BLOBS
  (`HealBlobSystem`): 2 per hit, drifting ~40px along the attacker→enemy vector, then floating
  (no gravity, gentle bob); touch to heal +2 each — at full HP they're left floating, and they
  evaporate on reset. Damage = base × the loadout's power multiplier. Enemies knock back,
  stagger, and pay a bounty on death. **Touch damage** (`EnemyContactSystem`): HP loss + knockback
  + invuln window; HP 0 → run over. Thorns cost HP and rewind to the last safe ground.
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

### Editor follow-up

- **Gameplay under the editor.** When you add gameplay systems, wrap game-logic/physics/camera-follow
  in `GatedSystem(child, EditTimeBehavior.Freeze)` so they freeze in Edit; keep render/input/cursor/
  `HierarchySystem` ungated. The transport's Play button flips `RunMode` to run them in-editor.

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
