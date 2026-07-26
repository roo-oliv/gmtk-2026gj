using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using Gmtk2026.Gameplay.Generation;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Level;
using MonoDreams.LevelEditor.Component;
using MonoDreams.Platform;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Turns a <see cref="WorldGenerator"/> layout into the world the game plays: ONE terrain layer
/// carrying the whole painted <c>core.TileGrid</c>, plus the marker entities the run systems read
/// (player spawn, exit, chest candidates, enemy spawn points) and a scene camera if the world has
/// none.
///
/// <para><b>It is the level source, so it stands exactly where a scene load would</b> — the
/// <see cref="WorldGenerate"/> message is handled SYNCHRONOUSLY inside the publish (the scene
/// reader's contract), so <c>GameplayScreen</c> can place the player on the fresh spawn the moment
/// it returns. Terrain is one grid entity, never per-room ones: autotiling and the collider merge
/// both read the whole cell map, and <c>TileGridBakeSystem</c> streams the sprites per chunk around
/// the camera — which is what lets the world be 6400x2400px in the first place.</para>
///
/// <para><b>A new layout per run.</b> A <c>RunReset</c> advances the seed and queues a rebuild for
/// the next frame (never mid-frame: disposing entities under the systems iterating them is how you
/// get a crash three frames later). The rebuild REUSES the grid entity — swapping its cells and
/// re-baking — because the bake owns the lifecycle of its derived children; only markers are
/// disposed and re-created. It then republishes the reset so the run systems (spawns, chests, flow)
/// re-derive against the new markers. Pin <c>MONODREAMS_SEED</c> and the sequence is reproducible.</para>
/// </summary>
public sealed class WorldGenSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly WorldSpec _spec;

    /// <summary>Told where the tutorial's exit plate is, so the run can arm when she crosses it.</summary>
    private readonly TutorialGate _gate;
    private readonly WorldGenerator _generator;
    private readonly Texture2D _pixel;
    private readonly Texture2D? _decorSheet;
    private readonly Action<Entity>? _bakeNow;
    private readonly string? _debugDir;
    private readonly IDisposable _generateSubscription;
    private readonly IDisposable _resetSubscription;
    private readonly List<Entity> _markers = [];
    private readonly List<Entity> _decor = [];

    /// <summary>Tutorial apparatus, held back until AFTER the rebuild's <c>RunReset</c> has gone out. See
    /// <see cref="PublishTutorialProps"/> — the ordering is the whole point of the list existing.</summary>
    private readonly List<Action> _tutorialProps = [];

    private Entity _terrain;
    private int _seed;
    private int? _pendingSeed;
    private readonly bool _regenerateOnReset;
    private bool _rebuilding;

    public bool IsEnabled { get; set; } = true;

    /// <summary>The layout currently in the world (null before the first generate) — the screen reads
    /// it for camera bounds and the debug map.</summary>
    public GeneratedWorld? Current { get; private set; }

    /// <summary>World position of cell (0,0): the grid is generated in non-negative cell space and
    /// anchored so its FLOOR sits at world y = 0, matching the hand-painted arena's convention.</summary>
    public Vector2 GridOrigin { get; }

    public WorldGenSystem(World world, WorldSpec spec, Texture2D pixel,
        Action<Entity>? bakeNow = null, string? debugDir = null, bool regenerateOnReset = true,
        Texture2D? decorSheet = null, TutorialGate? gate = null)
    {
        _gate = gate ?? new TutorialGate();
        _world = world;
        _spec = spec;
        _generator = new WorldGenerator(spec);
        _pixel = pixel;
        _decorSheet = decorSheet;
        _bakeNow = bakeNow;
        _debugDir = debugDir;
        _regenerateOnReset = regenerateOnReset;
        GridOrigin = new Vector2(0, -spec.HeightCells * spec.CellSize);
        _generateSubscription = world.Subscribe<WorldGenerate>(OnGenerate);
        _resetSubscription = world.Subscribe<RunReset>(OnRunReset);
    }

    /// <summary>The seed for a fresh run: <c>MONODREAMS_SEED</c> when set (deterministic replays),
    /// else time-derived.</summary>
    public static int InitialSeed()
    {
        var env = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_SEED");
        return int.TryParse(env, out var seed) ? seed : Environment.TickCount;
    }

    private void OnGenerate(in WorldGenerate message) => Build(message.Seed, republishReset: false);

    private void OnRunReset(in RunReset message)
    {
        // _rebuilding guards the reset this system publishes ITSELF after a rebuild — without it the
        // world would regenerate every frame, forever.
        if (_rebuilding || !_regenerateOnReset || Current == null) return;
        // Never rebuild inside the reset: the systems that publish it are mid-iteration.
        _pendingSeed = _seed + 1;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        if (_pendingSeed is { } seed)
        {
            _pendingSeed = null;
            Build(seed, republishReset: true);
            return;   // the props go out NEXT frame — see PublishTutorialProps for why
        }

        PublishTutorialProps();
    }

    private void Build(int seed, bool republishReset)
    {
        _seed = seed;
        var world = _generator.Generate(seed);
        Current = world;

        BuildTerrain(world);
        BuildMarkers(world);
        BuildDecor(world);
        EnsureCamera(world);
        DumpMap(world);

        if (!world.FullyConnected)
            Logger.Error($"[world] Seed {seed} generated an unreachable world ({world.ConnectivityReport}) — " +
                         "the layout is still playable but something is walled off; treat as a generator bug.");

        if (republishReset)
        {
            // The world under the run changed: spawns, chests and the flow all re-derive from the new
            // markers (RunFlowSystem teleports the player to the fresh spawn).
            Logger.Info($"[world] Rebuilt for a new run (seed {seed}).");
            _rebuilding = true;
            _world.Publish(new RunReset(RunResetReason.Manual));
            _rebuilding = false;
        }
    }

    /// <summary>
    /// Hands out the tutorial's flames, bodies, signs and heal gate — a WHOLE FRAME after the rebuild that
    /// asked for them.
    ///
    /// <para><b>Publishing them later in the same frame is not late enough, and the difference is the
    /// difference between a tutorial and an empty room.</b> <c>DebrisSystem</c> and <c>LifeFireSystem</c>
    /// sweep everything they own on a <c>RunReset</c>, but they do it in their own <c>Update</c>, not inside
    /// the publish — and this system is registered at "worldGen", AHEAD of the whole "logic.game" group they
    /// live in. So a rebuild published the reset, spawned the props immediately after, and then those two
    /// systems ran later in that very frame, saw their pending flag, and swept the props away. Every death,
    /// not intermittently: the player came back to a tutorial with no flames and no heal gate. It only ever
    /// worked on the FIRST build, which publishes no reset at all.</para>
    ///
    /// <para>Deferring by a frame is what makes the ordering irrelevant: by the next update every sweeper has
    /// consumed its flag, so nothing is left holding a grudge against entities that did not exist yet.</para>
    /// </summary>
    private void PublishTutorialProps()
    {
        foreach (var place in _tutorialProps) place();
        if (_tutorialProps.Count > 0)
            Logger.Debug($"[tutorial] {_tutorialProps.Count} prop(s) placed after the reset.");
        _tutorialProps.Clear();
    }

    /// <summary>One grid entity holds the whole painted world. Reused across rebuilds — the bake
    /// system owns its derived children, so handing it new cells is the whole update.</summary>
    private void BuildTerrain(GeneratedWorld world)
    {
        var grid = GameplayLayers.CreateTileGrid();
        for (var x = 0; x < world.WidthCells; x++)
        for (var y = 0; y < world.HeightCells; y++)
        {
            var value = world.Cells[x, y];
            if (value != 0) grid.Cells[TileGridComponent.Pack(x, y)] = value;
        }

        if (_terrain.IsAlive)
        {
            _terrain.Set(grid);                     // replaces the component (the bake's CHANGED hook)
            _bakeNow?.Invoke(_terrain);             // …but re-bake NOW: the player is about to stand here
            return;
        }

        _terrain = _world.CreateEntity();
        _terrain.Set(new SceneObjectComponent()); // so the editor's Save can freeze this layout
        _terrain.Set(new EntityInfoComponent("Layer", "Terrain"));
        _terrain.Set(new TransformComponent(GridOrigin));
        _terrain.Set(new SceneLayerComponent { Order = 1, Visible = true, Locked = false, ScreenSpace = false });
        _terrain.Set(grid);                         // ADDED → the bake system bakes on the spot
    }

    private void BuildMarkers(GeneratedWorld world)
    {
        foreach (var marker in _markers)
            if (marker.IsAlive) marker.Dispose();
        _markers.Clear();

        _tutorialProps.Clear();

        var cell = _spec.CellSize;
        var chests = 0;
        var enemies = 0;
        var ledges = 0;

        foreach (var marker in world.Markers)
        {
            // A grounded marker names the OPEN cell above the footing, so the surface line is the top
            // of the cell below it.
            var surfaceY = GridOrigin.Y + (marker.CellY + 1) * cell;
            var centreX = GridOrigin.X + marker.CellX * cell + cell / 2f;

            switch (marker.Type)
            {
                case WorldMarkerKind.PlayerSpawn:
                    Add("PlayerSpawn", "Spawn", new Vector2(centreX, surfaceY - 12),
                        new Vector2(26, 36), Palette.SpawnMarker, 0.3f,
                        e => e.Set(new PlayerSpawnComponent()));
                    break;

                case WorldMarkerKind.Exit:
                    // NOTHING IS BUILT. The exit used to be a green slab you touched to bank the clock and
                    // start the next world; that mechanic is gone — beating the Necromancer is the only way
                    // out — and he now STANDS on this exact cell, so building a second objective here would
                    // put a finish line inside the boss. The marker survives because the generator's repair
                    // machinery works to keep it reachable, which is precisely the guarantee he inherits.
                    break;

                case WorldMarkerKind.ChestSpot:
                    Add("ChestSpot", $"Spot{++chests:00}", new Vector2(centreX, surfaceY - 11),
                        new Vector2(26, 22), Palette.ChestLow, 0.55f,
                        e => e.Set(new ChestSpawnComponent()));
                    break;

                case WorldMarkerKind.OneWayPlatform:
                    // The tutorial's exit. This one ARMS THE RUN: getting above it is the starting gun.
                    AddOneWay(marker, "TutorialExit", TutorialRoom.OpeningCells, arms: true);
                    break;

                case WorldMarkerKind.OneWayLedge:
                    // The lid over the attack-down pit — the same collider, and deliberately NOT the gate.
                    AddOneWay(marker, $"Ledge{++ledges:00}", 4, arms: false);
                    break;

                case WorldMarkerKind.TutorialFlame:
                {
                    // A real life fire, the same entity a dying enemy sheds — so what she learns to collect
                    // here is exactly what she will collect for the rest of the run.
                    var position = new Vector2(centreX, surfaceY - cell);
                    _tutorialProps.Add(() => _world.Publish(new Message.TutorialFlameRequest(position)));
                    break;
                }

                case WorldMarkerKind.TutorialCorpse:
                {
                    // Bodies rest ON the surface, which is where a landed one ends up (DebrisSystem.Land
                    // parks the transform at surfaceY), so a placed body sits identically to a killed one.
                    // The facing alternates off the cell's parity: six bodies all lying the same way read as
                    // a queue, and there is no RNG in this generator to draw on.
                    var position = new Vector2(centreX, surfaceY);
                    var kind = marker.Kind == "skull" ? EnemyKind.Skull : EnemyKind.Skeleton;
                    var facing = new Vector2(marker.CellX % 2 == 0 ? -1f : 1f, 0f);
                    _tutorialProps.Add(() =>
                        _world.Publish(new Message.TutorialCorpseRequest(position, kind, facing)));
                    break;
                }

                case WorldMarkerKind.HealGate:
                {
                    // The marker's cell is the line's TOP, so this one measures DOWN from the cell rather
                    // than up from a surface like the grounded markers do.
                    var rows = int.TryParse(marker.Kind, out var cells) ? cells : 20;
                    var topY = GridOrigin.Y + marker.CellY * cell;
                    var position = new Vector2(centreX, topY);
                    _tutorialProps.Add(() => _world.Publish(new HealGateRequest(position, rows * cell)));
                    break;
                }

                case WorldMarkerKind.Necromancer:
                {
                    // Deferred with the tutorial props and for the same reason: he is spawned by a system
                    // that sweeps its own entities on a run reset, and the rebuild republishes one.
                    var position = new Vector2(centreX, surfaceY - NecromancerSprites.Collider.Y / 2f);
                    _tutorialProps.Add(() => _world.Publish(new NecromancerRequest(position)));
                    break;
                }

                case WorldMarkerKind.TutorialKey:
                {
                    if (!int.TryParse(marker.Kind, out var index)) break;
                    var position = new Vector2(centreX, surfaceY - cell);
                    _tutorialProps.Add(() =>
                        _world.Publish(new Message.TutorialSignRequest(position, index)));
                    break;
                }

                case WorldMarkerKind.Enemy:
                {
                    // Enemy spawn points carry no visuals: with ~300 of them the sprites would be
                    // pure culling weight, and EnemySpawnSystem only reads the transform + kind.
                    // A marker's position is where the enemy's COLLIDER CENTRE goes: a flier hangs in
                    // the air cell the generator chose, a walker stands with its box bottomed on the
                    // surface. (EnemySprites.Collider is the body box for every kind.)
                    var position = marker.Kind == "skull"
                        ? new Vector2(centreX, GridOrigin.Y + marker.CellY * cell + cell / 2f)
                        : new Vector2(centreX, surfaceY - EnemySprites.Collider.Y / 2f);
                    var entity = _world.CreateEntity();
                    entity.Set(new SceneObjectComponent());
                    entity.Set(new EntityInfoComponent("EnemySpawn", $"{marker.Kind}{++enemies:000}"));
                    entity.Set(new TransformComponent(position));
                    entity.Set(new EnemySpawnComponent { Kind = marker.Kind });
                    _markers.Add(entity);
                    break;
                }
            }
        }

        Logger.Info($"[world] Markers built: {enemies} enemy spawns, {chests} chest spots, " +
                    "1 player spawn, 1 exit.");

        /// <summary>A passive collider on the ONE-WAY layer, so SolidCollisionResolutionSystem resolves it
        /// only for a body falling onto it. Enemies are not active on that layer, which is what keeps them
        /// out of the tutorial — and, for the pit lid, what keeps the sealed skeleton in.</summary>
        void AddOneWay(WorldMarker marker, string name, int defaultCells, bool arms)
        {
            var width = (int.TryParse(marker.Kind, out var cells) ? cells : defaultCells) * cell;
            // Deliberately THIN (a third of a cell): a thick plate would let her clip into its side on the
            // way up and be pushed back down by the very platform she is passing through.
            var thickness = MathF.Max(2f, cell / 3f);
            var plateX = GridOrigin.X + marker.CellX * cell + width / 2f;
            var plateY = GridOrigin.Y + (marker.CellY + 1) * cell;
            if (arms) _gate.ExitY = plateY;   // the gate arms the run when she gets above this line
            // The collider's origin is its CENTRE, so it is dropped by half its thickness to put its TOP
            // FACE exactly on the surface line. Centring it on the line instead left the top sticking up
            // 1.3px above the floor either side of it, and walking into that reads as a wall: she was
            // stopped dead at the left lip of the attack-down pit and could not reach the rest of the
            // course without jumping. A platform flush with the floor it interrupts is the whole illusion.
            Add("OneWay", name, new Vector2(plateX, plateY + thickness / 2f),
                new Vector2(width, thickness), Palette.OneWayPlate, 0.46f,
                e => e.Set(new BoxColliderComponent(new Vector2(width, thickness),
                    activeLayers: new HashSet<int> { CollisionLayers.OneWay }, passive: true)));
        }

        void Add(string type, string name, Vector2 position, Vector2 size, Color color, float depth,
            Action<Entity> configure)
        {
            var entity = _world.CreateEntity();
            entity.Set(new SceneObjectComponent());
            entity.Set(new EntityInfoComponent(type, name));
            entity.Set(new TransformComponent(position));
            entity.Set(new SpriteInfoComponent
            {
                SpriteSheet = _pixel,
                Source = new Rectangle(0, 0, 1, 1),
                Size = size,
                Origin = new Vector2(0.5f, 0.5f),
                Color = color,
                Target = RenderTargetID.Main,
                LayerDepth = depth,
            });
            entity.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
            configure(entity);
            _markers.Add(entity);
        }
    }

    /// <summary>
    /// Turns the generator's contextual decoration into plain sprites on the DECOR band: fringes under
    /// the overhangs, tufts and pots on the floor, torches on the wall faces, and a fall of water or
    /// lava pouring into the pool below it.
    ///
    /// <para>No collider, no gameplay component, no Y-sort — decoration cannot change what the
    /// reachability check promised. It is culled like any other sprite, and the whole set is rebuilt with
    /// the world, so a new layout brings its own dressing.</para>
    /// </summary>
    private void BuildDecor(GeneratedWorld world)
    {
        foreach (var decor in _decor)
            if (decor.IsAlive) decor.Dispose();
        _decor.Clear();
        if (_decorSheet == null || world.Decor.Count == 0) return;

        var depth = GameplayLayers.CreateMap().GetDepth(GameplayLayers.GameLayer.Decor);
        var cell = _spec.CellSize;

        foreach (var piece in world.Decor)
        {
            var source = new Rectangle(piece.SheetCol * AdveSprites.Tile, piece.SheetRow * AdveSprites.Tile,
                piece.Cols * AdveSprites.Tile, piece.Rows * AdveSprites.Tile);
            var entity = _world.CreateEntity();
            entity.Set(new SceneObjectComponent());
            entity.Set(new EntityInfoComponent("Decor"));
            entity.Set(new TransformComponent(new Vector2(
                GridOrigin.X + piece.CellX * cell,
                GridOrigin.Y + piece.CellY * cell)));
            entity.Set(new SpriteInfoComponent
            {
                SpriteSheet = _decorSheet,
                AssetKey = AdveSprites.SheetKey,
                Source = source,
                Size = new Vector2(source.Width, source.Height),
                Color = Color.White,
                Target = RenderTargetID.Main,
                LayerDepth = depth,
            });
            entity.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
            _decor.Add(entity);
        }
        Logger.Info($"[world] Decoration built: {_decor.Count} pieces.");
    }

    /// <summary>A generated world has no authored camera entity, so make one on the spawn (the same
    /// <c>core.Camera</c> the scene format would carry — one data model, zoom included).</summary>
    private void EnsureCamera(GeneratedWorld world)
    {
        using var cameras = _world.GetEntities().With<CameraComponent>().AsSet();
        foreach (var _ in cameras.GetEntities()) return;

        var spawn = world.Markers.Find(m => m.Type == WorldMarkerKind.PlayerSpawn);
        var position = new Vector2(
            GridOrigin.X + spawn.CellX * _spec.CellSize,
            GridOrigin.Y + spawn.CellY * _spec.CellSize);

        var camera = _world.CreateEntity();
        camera.Set(new EntityInfoComponent("Camera"));
        camera.Set(new TransformComponent(position));
        camera.Set(new CameraComponent { Zoom = GameplayLayers.CameraZoom });
    }

    /// <summary>Writes the layout as a text map next to the logs when <c>MONODREAMS_WORLD_MAP=1</c> —
    /// the way to read a seed's level design (rooms, corridors, biome seams, marker spread) without
    /// walking it.</summary>
    private void DumpMap(GeneratedWorld world)
    {
        if (_debugDir == null) return;
        if (PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_WORLD_MAP") != "1") return;
        try
        {
            var path = global::System.IO.Path.Combine(_debugDir, $"worldmap_{world.Seed}.txt");
            global::System.IO.Directory.CreateDirectory(_debugDir);
            global::System.IO.File.WriteAllText(path, WorldGenerator.AsciiMap(world));
            Logger.Info($"[world] Map written: {path}");
        }
        catch (Exception ex)
        {
            Logger.Debug($"[world] Could not write the world map: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _generateSubscription.Dispose();
        _resetSubscription.Dispose();
    }
}
