using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using DefaultEcs.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using Gmtk2026.Gameplay.Systems;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Extensions.Monogame;
using MonoDreams.Input;
using MonoDreams.LevelEditor.Composition;
using MonoDreams.LevelEditor.Serialization;
using MonoDreams.LevelEditor.System;
using MonoDreams.Message;
using MonoDreams.Platform;
using MonoDreams.Renderer;
using MonoDreams.Screen;
using MonoDreams.State;
using MonoDreams.System;
using MonoDreams.System.Camera;
using MonoDreams.System.Collision;
using MonoDreams.System.Debug;
using MonoDreams.System.Draw;
using MonoDreams.System.Input;
using MonoDreams.System.Physics;

namespace Gmtk2026.Screens;

/// <summary>
/// The roguelike world-run prototype: boots the native <c>proto.mdscene</c> world (terrain,
/// thorns, chest spots, enemy spawn points, the boss gate, spawn + exit — all component-serialized
/// scene entities), builds the code-side player + HUD over it, and runs the loop: kill for coins →
/// open chests → carry items (power up, speed down) → beat the clock to the exit; the boss at the
/// world's center gates the way. The inventory menu (Tab) freezes the whole gated block — the
/// strategic pause. Pipeline: input → menu → [paused-while-menu: movement → combat → AI → physics →
/// sensors → economy] → clock/flow → commit → camera → HUD.
/// </summary>
public sealed class GameplayScreen : IGameScreen
{
    /// <summary>The native scene this screen boots — the same id the editor screen binds, so the
    /// in-game editor authors the world the game plays.</summary>
    public const string SceneId = "proto";

    private readonly GraphicsDevice _graphicsDevice;
    private readonly ViewportManager _viewportManager;
    private readonly Camera _camera;
    private readonly World _world;
    private readonly RenderTarget2D _mainTarget;
    private readonly RenderTarget2D _hudTarget;
    private readonly GameInputs _inputs = new();
    private readonly PlayerTuning _tuning = new();
    private readonly PauseGate _pause = new();
    private readonly StatusLine _status = new();
    private readonly BitmapFont _font;
    private readonly Texture2D _pixel;

    public GameplayScreen(Game game, GraphicsDevice graphicsDevice, ViewportManager viewportManager,
        Camera camera, SpriteBatch spriteBatch, IParallelRunner runner, ContentManager content)
    {
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _camera = camera;
        _world = new World();

        FinalDrawSystem.ClearColor = Palette.Background;

        var vw = viewportManager.VirtualWidth;
        var vh = viewportManager.VirtualHeight;
        _mainTarget = new RenderTarget2D(graphicsDevice, vw, vh);
        _hudTarget = new RenderTarget2D(graphicsDevice, vw, vh);

        _font = content.Load<BitmapFont>(PlaygroundScreen.FontKey);
        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        // Native scene reading: engine + game component serializers (a gmtk.* key in the file with
        // no serializer registered fails loud on load — the intended contract).
        var registry = new ComponentSerializerRegistry();
        registry.RegisterEngineComponents();
        registry.RegisterGameComponents();
        var sceneReader = new SceneReaderSystem(
            _world, new SceneSerializer(registry), content, ensureSingleCamera: true);

        // Detection must be constructed before the collider entities exist (its component-added
        // subscription auto-tags them) — Load() runs after this constructor, so we're safe.
        var detection = new TransformCollisionDetectionSystem<CollisionMessage>(
            _world,
            (colliderA, colliderB, bodyA, bodyB, point, normal, time, penetration, layer) =>
                new CollisionMessage(colliderA, colliderB, bodyA, bodyB, point, normal, time, penetration, layer));

        // Input replay (debug/input_replay.json in the debug dir): drives the action states instead
        // of keyboard+mouse and auto-exits on drain — the agent/CI way to verify gameplay.
        var debugDirForReplay = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_DEBUG_DIR")
            ?? PlatformServices.Current.CombinePath(PlatformServices.Current.BaseDirectory, "debug");
        var replay = InputReplaySystem.TryLoad(debugDirForReplay, new Dictionary<string, AInputState>
        {
            ["left"] = _inputs.Left,
            ["right"] = _inputs.Right,
            ["up"] = _inputs.Up,
            ["down"] = _inputs.Down,
            ["jump"] = _inputs.Jump,
            ["attack"] = _inputs.Attack,
            ["interact"] = _inputs.Interact,
            ["inventory"] = _inputs.Inventory,
            ["reset"] = _inputs.Reset,
            ["timer"] = _inputs.TimerToggle,
        }, game);
        var inputSystem = new GameInputSystem(_inputs) { SkipHardwareRead = replay != null };

        // The world block that the inventory menu freezes (time included).
        var gameplayBlock = new PausableSystem(new SequentialSystem<GameState>(
            new PlayerControlSystem(_world, _inputs, _tuning),
            new AttackSystem(_world, _inputs, _tuning, _pixel),
            new EnemyBehaviorSystem(_world, _tuning),
            new TransformVelocitySystem(_world, runner),
            detection,
            new SolidCollisionResolutionSystem(_world),
            new PlayerContactSystem(_world),
            new EnemyContactSystem(_world, _tuning),
            new HazardResponseSystem(_world, _tuning),
            new ChestSystem(_world, _inputs, _tuning, _status, _pause),
            new DroppedItemSystem(_world, _tuning, _status, _pause),
            new HealBlobSystem(_world, _tuning),
            new EnemySpawnSystem(_world, _pixel)), _pause);

        UpdateSystem = new SequentialSystem<GameState>(
            inputSystem,
            replay ?? (ISystem<GameState>)new ActionSystem<GameState>(_ => { }),
            sceneReader, // message-driven (LoadSceneRequest); per-frame Update is a no-op
            new InventoryMenuSystem(_world, _inputs, _pause, _tuning, _status, _font),
            gameplayBlock,
            new WorldClockSystem(_world, _inputs, _pause, _tuning, _font),
            new RunFlowSystem(_world, _inputs, _tuning, _pause, _status, _font),
            new TransformCommitSystem(_world, runner),
            new HierarchySystem(_world),
            new CameraFollowSystem(_world),
            new CameraSyncSystem(_world, camera),
            new StatsHudSystem(_world, _font));

        var debugDir = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_DEBUG_DIR")
            ?? PlatformServices.Current.CombinePath(PlatformServices.Current.BaseDirectory, "debug");
        var screenshotSystem = new ScreenshotCaptureSystem(graphicsDevice, captureIntervalSeconds: 0.5f, debugDir)
        {
            IsEnabled = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_SCREENSHOT") == "1"
        };

        DrawSystem = new SequentialSystem<GameState>(
            new CullingSystem(_world, camera),
            new SpritePrepSystem(_world, graphicsDevice, pixelPerfectRendering: false),
            new TextPrepSystem(_world, pixelPerfectRendering: false),
            new MasterRenderSystem(spriteBatch, graphicsDevice, _world, RenderTargetID.Main, _mainTarget, camera),
            new MasterRenderSystem(spriteBatch, graphicsDevice, _world, RenderTargetID.HUD, _hudTarget),
            new FinalDrawSystem(spriteBatch, graphicsDevice, viewportManager,
                new List<RenderLayer> { RenderLayer.Main(_mainTarget), RenderLayer.HUD(_hudTarget) }),
            screenshotSystem);
    }

    public ISystem<GameState> UpdateSystem { get; }
    public ISystem<GameState> DrawSystem { get; }
    public World World => _world;

    public void Load(ScreenController screenController, ContentManager content)
    {
        // Boot the native world (bundled Content/Levels/proto.mdscene via TitleContainer; the
        // synchronous message chain loads it before this call returns). Fail loud on a miss.
        if (!NativeLevelLoader.TryPublishSceneLoad(_world, content.RootDirectory, SceneId, projectContext: null))
            Logger.Error($"Gameplay: native scene '{SceneId}' not found in content — the world did not load. " +
                         "Check the MGCB /copy: entry for Content/Levels/" + SceneId + ".mdscene.");

        var spawn = FindSpawnPoint();
        GameplayFactory.CreatePlayer(_world, spawn, _pixel, _tuning);
        GameplayFactory.CreateSlashFlash(_world, _pixel);
        GameplayFactory.CreateControlsHint(_world, _font);

        SnapCameraToSpawn(spawn);
        ApplyCameraBounds();

        Logger.Info($"Gameplay loaded: world '{SceneId}', player spawned at {spawn}.");
    }

    private Vector2 FindSpawnPoint()
    {
        using var spawns = _world.GetEntities().With<PlayerSpawnComponent>().With<TransformComponent>().AsSet();
        foreach (var spawn in spawns.GetEntities())
            return spawn.Get<TransformComponent>().Position;
        Logger.Warning($"Gameplay: scene '{SceneId}' has no PlayerSpawn entity; spawning at a fallback point.");
        return new Vector2(120, -100);
    }

    /// <summary>Start the scene camera entity on the spawn so the first frame frames the player.</summary>
    private void SnapCameraToSpawn(Vector2 spawn)
    {
        using var cameras = _world.GetEntities().With<CameraComponent>().With<TransformComponent>().AsSet();
        foreach (var cam in cameras.GetEntities())
        {
            var transform = cam.Get<TransformComponent>();
            transform.Position = spawn;
            transform.CommitPosition();
            return;
        }
    }

    /// <summary>Clamp the camera follow inside the world: bounds = the AABB of every level collider,
    /// shrunk by half the view (at the scene camera's authored zoom).</summary>
    private void ApplyCameraBounds()
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        var any = false;

        using var colliders = _world.GetEntities().With<BoxColliderComponent>().With<TransformComponent>().AsSet();
        foreach (var entity in colliders.GetEntities())
        {
            if (entity.Has<PlayerStateComponent>()) continue;
            var rect = SATCollision.BoxWorldRect(entity.Get<BoxColliderComponent>(), entity.Get<TransformComponent>());
            min = Vector2.Min(min, rect.Position);
            max = Vector2.Max(max, rect.Position + rect.Size);
            any = true;
        }
        if (!any) return;

        var zoom = 1f;
        using (var cameras = _world.GetEntities().With<CameraComponent>().AsSet())
        {
            foreach (var cam in cameras.GetEntities())
            {
                zoom = Math.Max(0.1f, cam.Get<CameraComponent>().Zoom);
                break;
            }
        }

        // Headroom above the tallest structure so jumps don't press against the letterbox.
        min.Y -= 240;

        var halfView = new Vector2(_viewportManager.VirtualWidth / zoom, _viewportManager.VirtualHeight / zoom) / 2f;
        var lo = min + halfView;
        var hi = max - halfView;
        if (hi.X < lo.X) lo.X = hi.X = (min.X + max.X) / 2f;
        if (hi.Y < lo.Y) lo.Y = hi.Y = (min.Y + max.Y) / 2f;

        using var players = _world.GetEntities().With<CameraFollowTargetComponent>().AsSet();
        foreach (var player in players.GetEntities())
        {
            player.Get<CameraFollowTargetComponent>().Bounds = new Rectangle(
                (int)lo.X, (int)lo.Y, (int)(hi.X - lo.X), (int)(hi.Y - lo.Y));
            return;
        }
    }

    public void Dispose()
    {
        UpdateSystem.Dispose();
        DrawSystem.Dispose();
        _mainTarget.Dispose();
        _hudTarget.Dispose();
        _pixel.Dispose();
        _world.Dispose();
        GC.SuppressFinalize(this);
    }
}
