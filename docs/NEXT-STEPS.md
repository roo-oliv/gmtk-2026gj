# Next steps

The project has the 12 installed modules (incl. the native `level-editor`), a working content
pipeline on **both** desktop and web, a `ScreenController` architecture, and a base
`PlaygroundScreen` that renders a sprite + bitmap-font text (verified running on desktop). This
file records what was done and what remains.

## THE next step: compose the editor overlay over a screen

The editor modules are installed, LDtk-free, and building; content (a bitmap font) now loads. What
remains is composing the `EditorOverlay` (or the editor systems directly) over a base screen like
`PlaygroundScreen` and providing its chrome assets. See §1 below for the recipe. Because the content
pipeline (§3) is now wired, the toolbar font + textures the chrome needs can be added to the `.mgcb`.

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

### Remaining: compose the editor over `PlaygroundScreen`

The modules compile and instantiate; standing up a *usable* editor is game work. The engine's
intended path is the `EditorOverlay` (`MonoDreams/level-editor/Composition/EditorOverlay.cs`), a
19-arg composition woven into a host screen's update/draw pipelines. The reference host screens are
`MonoDreams.Examples.Core/Screens/LevelSelectionScreen.cs` (~530 lines) and `Game1.cs`'s boot
(editor run flag, `EditorProjectContext`, `EditorSession`). Plan:

1. Extend `PlaygroundScreen` (or add an `EditorScreen`) to build the retained pipeline registries and
   construct `new EditorOverlay(world, camera, layers, content, toolbarFont, graphicsDevice,
   spriteBatch, viewportManager, input, debugDir, …, provideCursorPipeline: true, …)`, then weave its
   systems (`OverlayPrep`, etc.) into the draw pipeline in the documented order.
2. Wrap game-logic/physics/camera-follow in `GatedSystem(child, EditTimeBehavior.Freeze)`; keep
   render/input/cursor/`HierarchySystem` ungated. Enter/exit Edit by flipping `gameState.RunMode`.
3. **Chrome assets:** the toolbar/gizmo need a `BitmapFont` (we bundle `Fonts/UAV-OSD-Sans-Mono-72-White`)
   + cursor/UI textures — add any missing textures to `Content/Content.mgcb` (§3, now wired). The engine
   bundles reusable cursor/toolbar textures under the Examples content and `level-editor/Assets`.
4. `GameRoot` can gate the editor on `MONODREAMS_EDITOR=1` (mirror `EditorRunFlag`) so a normal run
   plays and an editor run boots into Edit.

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
