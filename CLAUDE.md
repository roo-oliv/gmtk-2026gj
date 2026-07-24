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
  `Content/Art/` first — drop a PNG, toolbar Refresh, place; no rebuild — output copy as fallback).
  `Content/Art/MANIFEST.md` documents the artist conventions: `(32x32)` filenames auto-slice into
  tile cards, `Name.anim/` folders become ONE animated card (`core.SpriteAnimation` +
  `SpriteAnimationSystem` — Freeze-gated in Edit so sprites hold frame 0; ▶ Play previews). Editor
  defaults: snap ON, 32px grid shown, drag paints tile-per-cell. `GameplayScreen`'s scene reader wires
  the `PrefabExpander` + `file:` loader, so editor-authored scenes (prefab instances included) boot in
  the game — keep those seams if you touch the reader.
- **Terrain painting (LDtk IntGrid-style).** An ACTIVE Indexed layer's value cards paint logical
  cells (Wall / Spikes / Eraser / your own) with a colored paint-view overlay; `core.TileGrid`
  serializes cells + values ONLY —
  `TileGridBakeSystem` (registered in BOTH screens) derives autotiled tile sprites (16-case exposure
  rule DSL — `GameplayLayers.TerrainAutotileRules`) and GREEDY-MERGED colliders (never per-cell:
  flush-adjacent colliders seam-catch swept AABBs) as `BakedProductComponent` children that never
  serialize and re-derive on every load (asset/rule edits re-skin the world). Game components attach
  per value via `GameplayLayers.ConfigureTileCollider`. Toolbar Refresh = rescan art + re-skin placed
  `file:` sprites + re-bake grids.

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
frames to the debug dir. Build desktop once before web (the web content build borrows `dotnet-mgcb`
native libs from the cache). Details: `docs/engine/web-targeting.md` and the two head csprojs.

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
