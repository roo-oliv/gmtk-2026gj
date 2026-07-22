# Gmtk2026

A game for the **GMTK 2026 game jam**, built on the [MonoDreams](https://github.com/roo-oliv/monodreams)
engine — a code-first, ECS-pure 2D engine on top of MonoGame (desktop) and KNI/BlazorGL (web).

> `Gmtk2026` is a placeholder name (it flows into the C# namespace and the three project
> names). Rename it once the game has a real title — see *Renaming* below.

Status: **fresh scaffold**. The game boots to an empty window (clears to cornflower blue) on
both desktop and web. Everything from here is your gameplay code.

## Prerequisites

- **.NET 8 SDK** (8.0.400+).
- For the web build only: the wasm workload — `dotnet workload install wasm-tools`.

## Build & run

```bash
# Desktop (fast iteration — start here)
dotnet run --project Gmtk2026.Desktop

# Whole solution, desktop backend (the web head is excluded from the default build)
dotnet build Gmtk2026.sln

# Web (KNI/BlazorGL, WASM). MonoDreamsPlatform MUST be a global -p: property
# so KNI packages resolve at restore time.
dotnet build Gmtk2026.Web -p:MonoDreamsPlatform=web
dotnet run   --project Gmtk2026.Web -p:MonoDreamsPlatform=web   # serves at http://localhost:5xxx
```

## Project layout

A game is a **shared Core library + one head per platform** — the backend is chosen by the head,
never baked into Core (via the `$(MonoDreamsPlatform)` MSBuild property).

```
Gmtk2026.sln
Gmtk2026.Core/            ← shared game library — YOUR game code + the vendored engine
  GameRoot.cs             ← the MonoGame Game; grow this (add screens/systems)
  MonoDreams/<module>/    ← engine source you OWN (10 modules), each with docs/premises.md
Gmtk2026.Desktop/         ← DesktopGL head (entry point only)
Gmtk2026.Web/             ← BlazorGL/KNI head (Blazor WASM host)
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
