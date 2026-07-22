# Next steps

The scaffold installed the 10 cleanly-installable modules and verified an empty game boots on
desktop and web. This file records what was left out, exactly why, and how to add it back.

## 1. Native level editor (`level-editor`) — your stated priority

**What you want:** the in-game MonoDreams editor (scene round-trip, selection, undo/redo, transform
gizmo, toolbar) — *not* the LDtk workflow.

**Why it's not installed yet:** `level-editor` depends on `level-loading`, and in this alpha the
`level-loading` source is coupled to LDtk *runtime types* — `EntitySpawnRequest.Layer` is a
`LDtk.LayerInstance` and `CurrentLevelComponent.LevelData` is an `LDtk.LDtkLevel`. Its
`module.json` declares only `foundation` as a dependency and injects no LDtk package, so it fails
to compile on its own. This is upstream debt (CORE_TENETS §6/§10: the LDtk parser is "import-only"
but the shared plumbing still names LDtk types).

**The fix (matches the engine's own build, works desktop + web):** reference the **vendored LDtk
runtime project** the engine ships — `MonoDreams/level-ldtk/vendor/LDtkMonogame/LDtk/LDtk.csproj`
— rather than the `LDtkMonogame` NuGet (which has no KNI/web build). Concretely:

1. Copy the vendored LDtk runtime into this repo (e.g. `Gmtk2026.Core/vendor/LDtkMonogame/`), or
   `monodreams add level-ldtk` and keep only the vendor tree.
2. Add a `ProjectReference` to `LDtk.csproj` from `Gmtk2026.Core` (no `AdditionalProperties` — it
   recompiles against the active `$(MonoDreamsPlatform)` backend; see the engine csproj comment).
3. `monodreams add level-loading level-editor --project . --registry <clone>`.
4. Build both backends; wire an editor screen per `level-editor`'s post-install notes
   (`GatedSystem` + `EditTimeBehavior.Freeze` on game logic/physics/camera; editor systems
   `RunNormally`). Reference: the engine's `MonoDreams.Examples.Core/Screens/LevelEditorScreen.cs`.

The editor reads/writes native `.mdscene` (not LDtk) at runtime — the LDtk dependency is purely a
compile-time artifact of the shared plumbing, so this satisfies "native editor, no LDtk workflow".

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
