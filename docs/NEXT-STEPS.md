# Next steps

The project has the 12 installed modules (incl. the native `level-editor`) and verified an empty
game boots on desktop and builds on web. This file records the LDtk decoupling that was done, and
what remains to add.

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

### Remaining: wire an actual editor screen (needs content)

The modules compile and instantiate; standing up a *usable* editor screen is game work:

1. Build a screen that registers the editor systems (`SelectionSystem`, `EditorModeToggleSystem`,
   `EditorCommandSystem`, `SceneReaderSystem`, `GizmoSystem`, `ToolbarSystem`) `RunNormally` +
   Edit-guarded, wraps game-logic/physics/camera-follow in `GatedSystem(child, EditTimeBehavior.Freeze)`,
   and creates one shared `EditorHistory` + one `GizmoStateComponent` entity. Enter/exit Edit by
   flipping `gameState.RunMode` (no screen swap). Reference: the engine's
   `MonoDreams.Examples.Core/Screens/LevelEditorScreen.cs`.
2. The **toolbar and gizmo need textures + a bitmap font** → that requires the content pipeline
   (§3 below). Until content is wired, the editor systems run but have no chrome to draw.

## 2. Dialogue (`dialogue`, YarnSpinner) — if you want branching dialogue

Its `YarnSpinner{Importer,Processor,Writer}` are MGCB content-pipeline classes needing the
build-time `MonoGame.Framework.Content.Pipeline` (desktop) and the KNI content-pipeline package
(web) — not injected by the module. Add those packages to `Gmtk2026.Core` (desktop-conditioned and
web-conditioned, mirroring the engine csproj), then `monodreams add dialogue`, then wire the MGCB
`/reference:` to the game DLL per the module's post-install notes. Also needs a content build (see
below).

## 3. Content pipeline (needed by fonts, audio assets, dialogue)

`GameRoot` currently loads no content, so no `.mgcb` is wired. The first real asset changes that:

- **Desktop:** the head already has `MonoGame.Content.Builder.Task`; add a
  `Content/Content.mgcb` with a `MonoGameContentReference` build action and your asset entries.
- **Web:** deliberately not wired by the scaffold — the KNI web content build is OS-dependent
  (native-lib shim on macOS/Linux, per-backend `/reference:` dlls). Copy the working targets from
  the engine's `MonoDreams.Examples.Web.csproj` and read `docs/engine/web-targeting.md` first.
- **Text needs a font:** `rendering-text` renders `BitmapFont` (MonoGame.Extended) — you must add
  a font asset + build it before any text draws.

## 4. Web audio gotcha

Browsers keep the AudioContext suspended until the first user gesture. A standalone web head must
resume it on first pointerdown/keydown (the engine's shared web host does this in `host.js`). See
`docs/engine/web-targeting.md` (Audio).
