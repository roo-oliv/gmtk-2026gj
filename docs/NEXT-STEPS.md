# Next steps

The project has the 12 installed modules (incl. the native `level-editor`), a working content
pipeline on **both** desktop and web, a `ScreenController` architecture, and a base
`PlaygroundScreen` that renders a sprite + bitmap-font text (verified running on desktop). This
file records what was done and what remains.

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
