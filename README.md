# Gmtk2026

A game for the **GMTK 2026 game jam**, built on the [MonoDreams](https://github.com/roo-oliv/monodreams)
engine — a code-first, ECS-pure 2D engine on top of MonoGame (desktop) and KNI/BlazorGL (web).

> `Gmtk2026` is a placeholder name (it flows into the C# namespace and the three project
> names). Rename it once the game has a real title — see *Renaming* below.

Status: **ready to prototype.** The content pipeline is wired for **both** desktop and web, a
`ScreenController` architecture is in place, a base `PlaygroundScreen` renders a world-space sprite
+ a bitmap-font HUD label, and the **full in-game level editor** (toolbar, transform gizmo,
selection, undo/redo, inspector, systems panel, native `.mdscene` save/load) is composed and runs.
Rendering, camera, text, the content pipeline, and the editor are all verified end-to-end on desktop
(the heads also build for web).

## Prerequisites

- **.NET 8 SDK** (8.0.400+).
- For the web build only: the wasm workload — `dotnet workload install wasm-tools`.
- Build the desktop head at least once before the web head — the web content build borrows the
  MonoGame MGCB native libs (`dotnet-mgcb`) that the desktop build pulls into the NuGet cache.

## Build & run

```bash
# Desktop (fast iteration — start here)
dotnet run --project Gmtk2026.Desktop

# Launch the in-game level editor instead of the game (Edit mode)
MONODREAMS_EDITOR=1 dotnet run --project Gmtk2026.Desktop

# Whole solution, desktop backend (the web head is excluded from the default build)
dotnet build Gmtk2026.sln

# Web (KNI/BlazorGL, WASM). MonoDreamsPlatform MUST be a global -p: property
# so KNI packages resolve at restore time.
dotnet build Gmtk2026.Web -p:MonoDreamsPlatform=web
dotnet run   --project Gmtk2026.Web -p:MonoDreamsPlatform=web   # serves at http://localhost:5xxx
```

Set `MONODREAMS_SCREENSHOT=1` to dump PNG frames of the base screen to the debug dir (a quick way
to verify visuals headlessly).

## Audio: the music is licensed, so it is not in this repo

The five music tracks are **licensed Epidemic Sound masters** (Jon Björk). The licence covers shipping
them inside the game; it does not cover republishing the audio itself, and this repo is public — so
`.gitignore` excludes `Gmtk2026.Core/Content/Music/*.ogg`. Everything else you hear is in the repo: the
sound effects are either synthesised by `tools/build-sfx.py` or short licensed clips, and
[`Gmtk2026.Core/Content/ATTRIBUTION.md`](Gmtk2026.Core/Content/ATTRIBUTION.md) records the provenance of
every one.

**So a clone has no music, and that is fine — nothing extra to do.** The content build stands
`tools/placeholder-track.ogg` (two seconds of silence, ours) in for any track it cannot find, because
MGCB hard-fails on a missing input and would otherwise take the whole build down with it. You get:

```
warning GMTK0001: SILENT PLACEHOLDER music: ambient-calm, ambient-storm, … DO NOT SHIP THIS BUILD
```

and a game that builds, runs and plays normally, with silence where those tracks would be. The warning
repeats on **every** build, not just the one that wrote the placeholders, so a mute build cannot go quiet
on you; `tools/publish-itch.sh` refuses to package at all while any track is a placeholder. Nothing is
ever overwritten: a real `.ogg` on disk is used exactly as-is, and the built output is byte-identical to
the owner's. See `Gmtk2026.Core/Content/MusicPlaceholders.targets` for the mechanism.

**Restoring the real tracks** (the owner, on a new machine): the masters are not in the repo either —
they live in local storage. Re-download each from the Epidemic Sound link in `ATTRIBUTION.md` and re-cut
it with the exact arguments recorded there, e.g.

```bash
python3 tools/clip-music.py "~/Downloads/ES_Storm Rising - Jon Bjork - Adapted ….wav" \
  --out ambient-storm --end 116.4 --fade-out 0.5
```

`clip-music.py` is deterministic, so the result is byte-identical to what shipped. Then rebuild; the real
tracks replace the placeholders and the warning goes away.

## Content pipeline

The shared **`Gmtk2026.Core/Content/Content.mgcb`** is built by **both** heads: the desktop head via
`MonoGame.Content.Builder.Task` (`/platform:DesktopGL`), the web head via the KNI builder
(`/platform:BlazorGL`) with a macOS/Linux FreeImage/freetype shim (see `Gmtk2026.Web.csproj` and
`docs/engine/web-targeting.md`). Add an asset by dropping it under `Gmtk2026.Core/Content/` and adding
a `#begin … /build:` block to the `.mgcb` (bitmap fonts need `MonoGame.Extended`'s
`BitmapFontImporter`, already wired). Currently bundled: one bitmap font
(`Fonts/UAV-OSD-Sans-Mono-72-White`) + three cursor textures (`Mouse sprites/…`, used by the editor).

## Project layout

A game is a **shared Core library + one head per platform** — the backend is chosen by the head,
never baked into Core (via the `$(MonoDreamsPlatform)` MSBuild property).

```
Gmtk2026.sln
Gmtk2026.Core/            ← shared game library — YOUR game code + the vendored engine
  GameRoot.cs             ← the MonoGame Game: ViewportManager + Camera + ScreenController
                             (MONODREAMS_EDITOR=1 → EditorScreen in Edit mode, else PlaygroundScreen)
  Screens/PlaygroundScreen.cs  ← base game screen (render pipeline + sprite + text); copy to make more
  Screens/EditorScreen.cs      ← full editor overlay composed over a demo scene
  Content/               ← Content.mgcb + assets (font, cursor textures) built by both heads
  MonoDreams/<module>/    ← engine source you OWN (12 modules), each with docs/premises.md
Gmtk2026.Desktop/         ← DesktopGL head (entry point + desktop content build)
Gmtk2026.Web/             ← BlazorGL/KNI head (WASM host + KNI content build)
monodreams.json           ← records which engine modules are installed
docs/engine/              ← copied engine docs (CORE_TENETS, web-targeting, index)
```

You own every line under `Gmtk2026.Core/MonoDreams/` — the engine is vendored shadcn-style, not a
binary NuGet. Read and edit it freely.

## Installed modules

`foundation`, `rendering`, `rendering-text`, `camera`, `cursor`, `ui`, `physics`, `collision`,
`debug`, `audio`, `level-loading`, `level-editor` — everything needed for a platformer with an
in-game level editor: the draw stack, camera-follow, velocity + gravity, AABB/SAT collision,
bitmap-font text, flexbox UI, a textured cursor, debug overlays, audio, native `.mdscene`
level loading, and the native MonoDreams editor (scene round-trip, selection, undo/redo, transform
gizmo, toolbar).

### LDtk removed

`level-loading` shipped coupled to LDtk *runtime types* (`LDtkLevel`, `LayerInstance`), even though
the boot path is native-only (`.mdscene`). Since we own the source, that coupling was **removed**
outright (no vendored LDtk, no LDtk NuGet) rather than dragged in to satisfy the compiler — the
editor reads/writes native `.mdscene`, so nothing of value was lost. See
[`docs/NEXT-STEPS.md`](docs/NEXT-STEPS.md) for the exact changes. `level-ldtk` is not installed by
design.

### Deliberately not installed (yet)

- **`dialogue`** (YarnSpinner) — ships MGCB content-pipeline classes that need the
  `MonoGame.Framework.Content.Pipeline` build-time package the module doesn't inject. Add only if
  you want branching dialogue; see [`docs/NEXT-STEPS.md`](docs/NEXT-STEPS.md) §2.

### Adding more modules later

The `monodreams` CLI isn't published to NuGet yet, so clone the engine and point the CLI at it:

```bash
git clone https://github.com/roo-oliv/monodreams.git /path/to/monodreams
dotnet run --project /path/to/monodreams/MonoDreams.Cli -- \
  add <module> --project . --registry /path/to/monodreams
```

## Renaming the project

`Gmtk2026` appears in: the three directory names, the three `.csproj` names, `Gmtk2026.sln`, and the
`namespace Gmtk2026` / `RootNamespace` in the generated files (`GameRoot.cs`, each head's
`Program.cs`, `WebGame.cs`, `WebPlatformServices.cs`, the web `_Imports.razor`). Rename the folders +
files and do a project-wide `Gmtk2026` → `YourName` replace, then `dotnet build`.

## For AI agents

Read [`CLAUDE.md`](CLAUDE.md) and [`docs/engine/CORE_TENETS.md`](docs/engine/CORE_TENETS.md) before
non-trivial work.
