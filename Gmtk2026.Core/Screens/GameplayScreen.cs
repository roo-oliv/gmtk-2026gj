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
using MonoDreams.Draw;
using MonoDreams.Extensions.Monogame;
using MonoDreams.Input;
using MonoDreams.LevelEditor.Assets;
using MonoDreams.LevelEditor.Component;
using MonoDreams.LevelEditor.Composition;
using MonoDreams.LevelEditor.Serialization;
using MonoDreams.LevelEditor.System;
using MonoDreams.Message;
using MonoDreams.Platform;
using MonoDreams.Renderer;
using MonoDreams.Screen;
using MonoDreams.State;
using MonoDreams.System;
using MonoDreams.System.Audio;
using MonoDreams.System.Camera;
using MonoDreams.System.Collision;
using MonoDreams.System.Cursor;
using MonoDreams.System.Debug;
using MonoDreams.System.Draw;
using MonoDreams.System.Input;
using MonoDreams.System.Level;
using MonoDreams.System.Physics;

namespace Gmtk2026.Screens;

/// <summary>
/// The roguelike CYCLE ARENA: boots the native <c>proto.mdscene</c> world (terrain, hazards, chest
/// spots, enemy spawn points, the player spawn — all component-serialized scene entities), builds
/// the code-side player + HUD over it, and runs the loop: a bounded arena full of tier-0 enemies
/// and a 100-second countdown; every time it hits zero half the enemies die and the survivors get
/// 2.2x deadlier and tougher (<c>WorldCycleSystem</c>), until one hardened enemy is left and the
/// clock rests at zero. Kill for coins → open chests → carry items (power up, speed down); every
/// kill is one fewer body for the next doubling. The inventory menu (Tab) freezes the whole gated
/// block — the strategic pause.
///
/// <para><b>The editor runs over THIS screen</b> (CORE_TENETS §9 — the editor is the running game
/// under a run configuration, not a separate screen): under <c>MONODREAMS_EDITOR=1</c> the
/// constructor composes the full <see cref="EditorOverlay"/> over this world and wraps the gameplay
/// blocks in <c>Freeze</c> gates — Paused (<c>RunMode.Edit</c>) freezes the game for editing, the
/// transport's ▶ Play runs the REAL game (player included) inside the inset viewport, and Restart
/// rebuilds code content + reloads the scene. Both pipelines are ALWAYS built through the
/// <see cref="EditorPipelineRegistrar"/> so the flagged and unflagged compositions cannot drift —
/// with the flag off every gate passes through and the screen behaves exactly as before.</para>
/// </summary>
public sealed class GameplayScreen : IGameScreen
{
    /// <summary>The native scene this screen boots — and the id the editor overlay binds, so the
    /// in-game editor authors the world the game plays.</summary>
    public const string SceneId = "proto";

    private readonly Game _game;
    private readonly GraphicsDevice _graphicsDevice;
    private readonly ViewportManager _viewportManager;
    private readonly Camera _camera;
    private readonly ContentManager _content;
    private readonly World _world;
    private readonly RenderTarget2D _mainTarget;
    private readonly RenderTarget2D _hudTarget;
    private readonly GameInputs _inputs = new();
    private readonly PlayerTuning _tuning = new();
    private readonly Gameplay.Generation.WorldSpec _worldSpec = new();
    private WorldGenSystem _worldGen = null!;
    private readonly PauseGate _pause = new();
    /// <summary>The coarse block reduction of the world, shared by the menu's map page and the minimap so
    /// the expensive part is done once and the two can never disagree.</summary>
    private readonly WorldMapData _mapData = new();
    /// <summary>Where HUD widgets are, for the things that aim at them (a collected coin flies to the
    /// counter's icon, which moves as the number gains digits).</summary>
    private readonly HudAnchors _hudAnchors = new();

    /// <summary>Whether the player is still in the tutorial — read by the clock, the enemies and the HUD.</summary>
    private readonly TutorialGate _tutorialGate = new();

    /// <summary>Which world the run is in, and what that costs — the ladder the Necromancer gates.</summary>
    private readonly WorldProgress _progress = new();

    /// <summary>Where the Necromancer is and whether the fight is on: one answer for the lifebar, the
    /// battle music and the camera, so the three can never disagree about it.</summary>
    private readonly BossState _bossState = new();
    private readonly StatusLine _status = new();
    private readonly BitmapFont _font;
    private readonly BitmapFont _boldFont;   // emphasis at the SAME pixel size — see GameplayLayers.FontKey
    private readonly Texture2D _pixel;
    private readonly Texture2D _witchAtlas;   // resolved once via the shared file: resolver
    private readonly Texture2D _slashFxSheet;   // the detached forward slash effect (crescent + trail)
    private readonly Texture2D _upAttackSheet;  // the upward swing's body poses (its own 48x96 grid)
    private readonly Texture2D _upSlashFxSheet; // and its effect, on the same grid
    private readonly Texture2D _downAttackSheet;
    private readonly Texture2D _downSlashFxSheet;
    private readonly Texture2D _adveSheet;    // terrain tileset + the decoration props
    // The hand-drawn bestiary and the coins it drops (EnemySprites / CoinSprites), all 1:1 art.
    private readonly Texture2D _skeleton;
    private readonly Texture2D _skull;
    private readonly Texture2D _skeletonDead;
    private readonly Texture2D _skullDead;
    private readonly Texture2D _coinFalling;
    private readonly Texture2D _coinIdle;
    private readonly Texture2D? _skullIcon;
    private readonly Texture2D? _necroIdle;
    private readonly Texture2D? _necroCast;
    private readonly Texture2D? _purpleFire;
    private readonly Texture2D? _whiteFlame;
    private readonly Texture2D _blueFire;     // the flame row AND the fires enemies shed on death
    private readonly Texture2D _healFxSheet;  // green sparkles at her feet while she heals
    private readonly Texture2D _redFire;      // a SPENT flame slot (no longer a dimmed blue ghost)
    private readonly Texture2D _greenFire;    // a flame burned toward a heart that is not finished yet
    private readonly Texture2D _heart;        // the HP row
    /// <summary>The shared `file:`/content key resolver. Held as a field because systems built in the
    /// pipeline methods (ChestSystem skins a chest per dealt tier) need it after the ctor has returned.</summary>
    private readonly Func<string, Texture2D> _resolveTexture;
    private ColliderDebugSystem _colliderDebug; // debug_colliders overlay; damage sites flash it

    /// <summary>debug_colliders: blink a collider white when an ATTACK lands on it. Late-bound —
    /// the update pipeline (which owns the damage systems) is built before the draw pipeline that
    /// creates the overlay, so this resolves the system at call time, not at wiring time.</summary>
    private void FlashCollider(Entity collider) => _colliderDebug?.Flash(collider);

    private readonly bool _editorEnabled;
    private readonly EditorSession? _session;
    private readonly EditorProjectContext? _projectContext;
    private readonly EditorPipelineRegistrar _updatePipeline = new();
    private readonly EditorPipelineRegistrar _drawPipeline = new();
    private EditorOverlay? _editor;
    private readonly DrawLayerMap _layers;

    public GameplayScreen(Game game, GraphicsDevice graphicsDevice, ViewportManager viewportManager,
        Camera camera, SpriteBatch spriteBatch, IParallelRunner runner, ContentManager content,
        bool editorEnabled = false, EditorSession? session = null, EditorProjectContext? projectContext = null)
    {
        _game = game;
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _camera = camera;
        _content = content;
        _editorEnabled = editorEnabled;
        _session = session;
        _projectContext = projectContext;
        _world = new World();
        _layers = GameplayLayers.CreateMap();

        FinalDrawSystem.ClearColor = Palette.Background;

        var vw = viewportManager.VirtualWidth;
        var vh = viewportManager.VirtualHeight;
        _mainTarget = new RenderTarget2D(graphicsDevice, vw, vh);
        _hudTarget = new RenderTarget2D(graphicsDevice, vw, vh);

        _font = content.Load<BitmapFont>(GameplayLayers.FontKey);
        _boldFont = content.Load<BitmapFont>(GameplayLayers.BoldFontKey);
        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        // Editor-authored content the GAME must understand: `file:` asset keys (drop-folder art —
        // source-tree first in a dev run, bundled fallback) and linked prefab instances. The one
        // texture loader/resolver serves the scene reader, the tile bake, and sprite animation.
        var fileTextures = GameplayLayers.CreateFileTextureLoader(graphicsDevice, content);
        var resolveTexture = GameplayLayers.CreateTextureResolver(content, fileTextures);
        _resolveTexture = resolveTexture;
        _witchAtlas = resolveTexture(WitchSprites.AtlasKey);
        _slashFxSheet = resolveTexture(WitchSprites.FxKey);
        _upAttackSheet = resolveTexture(WitchSprites.UpAttackKey);
        _upSlashFxSheet = resolveTexture(WitchSprites.UpAttackFxKey);
        _downAttackSheet = resolveTexture(WitchSprites.DownAttackKey);
        _downSlashFxSheet = resolveTexture(WitchSprites.DownAttackFxKey);
        _healFxSheet = resolveTexture(WitchSprites.HealFxKey);
        _adveSheet = resolveTexture(AdveSprites.SheetKey);
        _blueFire = resolveTexture(FireSprites.BlueKey);
        _redFire = resolveTexture(FireSprites.RedKey);
        _greenFire = resolveTexture(FireSprites.GreenKey);
        _heart = resolveTexture(HeartSprites.Key);
        _skeleton = resolveTexture(EnemySprites.SkeletonKey);
        _skull = resolveTexture(EnemySprites.SkullKey);
        _skeletonDead = resolveTexture(EnemySprites.SkeletonDeadKey);
        _skullDead = resolveTexture(EnemySprites.SkullDeadKey);
        _coinFalling = resolveTexture(CoinSprites.FallingKey);
        _coinIdle = resolveTexture(CoinSprites.IdleKey);
        _skullIcon = resolveTexture(SkullIconSprites.Key);
        _necroIdle = resolveTexture(NecromancerSprites.IdleKey);
        _necroCast = resolveTexture(NecromancerSprites.CastKey);
        _purpleFire = resolveTexture(BossFireSprites.PurpleKey);
        _whiteFlame = resolveTexture(BossFireSprites.WhiteKey);

        // Detection must be constructed before the collider entities exist (its component-added
        // subscription auto-tags them) — Load() runs after this constructor, so we're safe.
        var detection = new TransformCollisionDetectionSystem<CollisionMessage>(
            _world,
            (colliderA, colliderB, bodyA, bodyB, point, normal, time, penetration, layer) =>
                new CollisionMessage(colliderA, colliderB, bodyA, bodyB, point, normal, time, penetration, layer));

        // Input replay (debug/input_replay.json in the debug dir): drives the action states instead
        // of keyboard+mouse and auto-exits on drain — the agent/CI way to verify gameplay.
        var debugDir = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_DEBUG_DIR")
            ?? PlatformServices.Current.CombinePath(PlatformServices.Current.BaseDirectory, "debug");
        var replay = InputReplaySystem.TryLoad(debugDir, new Dictionary<string, AInputState>
        {
            ["left"] = _inputs.Left,
            ["right"] = _inputs.Right,
            ["up"] = _inputs.Up,
            ["down"] = _inputs.Down,
            ["jump"] = _inputs.Jump,
            ["attack"] = _inputs.Attack,
            ["interact"] = _inputs.Interact,
            ["reset"] = _inputs.Reset,
            ["timer"] = _inputs.TimerToggle,
            // The menu pages, so a replay can open the map and the inventory — a map is a rendering
            // feature, and a rendering feature that cannot be driven from a script cannot be checked
            // by a screenshot.
            ["map"] = _inputs.MenuMap,
            ["inventory"] = _inputs.Inventory,
            ["controls"] = _inputs.MenuControls,
            ["close"] = _inputs.MenuClose,
            // HEAL and CONFIRM, for the same reason: holding H is now a whole mechanic (flames burn, hearts
            // come back, the tutorial's gate opens) and answering a dialog is now how a run is restarted.
            // An action missing from this map is an action no screenshot can ever check.
            ["heal"] = _inputs.Heal,
            ["confirm"] = _inputs.Confirm,
        }, game);
        var inputSystem = new GameInputSystem(_inputs) { SkipHardwareRead = replay != null };

        // The editor overlay over THIS world (editor runs only): the palette scans the SOURCE
        // Content/Art tree when the project resolves, the overlay supplies the cursor pipeline this
        // screen doesn't have, and the tile bake / scene reader are the overlay's own instances.
        ISystem<GameState> sceneReader;
        TileGridBakeSystem tileBake;
        if (editorEnabled)
        {
            var chromeFont = content.Load<BitmapFont>("Fonts/PPMondwest-Regular-fnt");
            var keys = new DefaultEditorKeys();
            var sourceRoot = projectContext is { Resolved: true } ? projectContext.ProjectRoot : null;
            var artRoot = sourceRoot != null
                ? global::System.IO.Path.Combine(sourceRoot, GameplayLayers.ArtFolderName)
                : global::System.IO.Path.Combine(PlatformServices.Current.BaseDirectory, content.RootDirectory,
                    GameplayLayers.ArtFolderName);
            var assetCatalog = AssetCatalog.Scan(artRoot, GameplayLayers.ArtFolderName);
            var assetTextures = new FileAssetTextureLoader(graphicsDevice, sourceRoot ?? content.RootDirectory,
                resolveContentKey: GameplayLayers.ContentKeyResolver(content));

            _editor = new EditorOverlay(
                _world, camera, _layers, content, chromeFont, graphicsDevice, spriteBatch, viewportManager,
                keys.Bindings,
                debugDir,
                requestExit: game.Exit,
                setOsCursorVisible: visible => game.IsMouseVisible = visible,
                provideCursorPipeline: true, // gameplay has no cursor pipeline of its own
                sceneId: SceneId,
                assetCatalog: assetCatalog,
                triggerTypes: GameplayLayers.TriggerTypes(),
                projectContext: projectContext,
                session: session,
                assetTextures: assetTextures,
                createTileGrid: GameplayLayers.CreateTileGrid,
                configureTileCollider: GameplayLayers.ConfigureTileCollider);
            keys.ShouldSuppressInput = () =>
                _editor.Dialog.IsOpen || _editor.Menu.IsOpen || _editor.Modal.IsActive
                || _editor.RulesEditor.IsOpen || _editor.InspectorOwnsKeyboard;
            _editor.Registry.RegisterGameComponents();
            ApplyPixelArtDefaults();
            _updatePipeline.Add("editor.keys", keys, EditTimeBehavior.RunNormally);

            sceneReader = _editor.SceneReader;
            tileBake = _editor.TileBake;

            if (_editor.HasEditorOpPlan)
            {
                // The headless op channel injects the FULL cursor state at the end of each frame —
                // both the hardware read AND the screen→world derivation must stand down.
                if (_editor.CursorInput != null) _editor.CursorInput.SkipHardwareRead = true;
                if (_editor.CursorPosition is CursorPositionSystem cursorPosition)
                    cursorPosition.SkipDerivation = true;
            }
        }
        else
        {
            // Native scene reading without the editor: engine + game component serializers (a
            // gmtk.* key with no registered serializer fails loud on load — the intended contract),
            // the prefab expander, and the file: texture loader.
            var registry = new ComponentSerializerRegistry();
            registry.RegisterEngineComponents();
            registry.RegisterGameComponents();
            var serializer = new SceneSerializer(registry);
            var prefabSource = new PrefabFileSource(
                content.RootDirectory, GameplayLayers.TryResolveProjectContext()).Resolve;
            var prefabExpander = new PrefabExpander(serializer, prefabSource,
                loadTexture: key => content.Load<Texture2D>(key),
                fileTextureLoader: fileTextures.Load);
            sceneReader = new SceneReaderSystem(
                _world, serializer, content,
                fileTextureLoader: fileTextures.Load,
                prefabExpander: prefabExpander,
                ensureSingleCamera: true);
            tileBake = new TileGridBakeSystem(_world, resolveTexture, GameplayLayers.ConfigureTileCollider);
        }

        // Terrain STREAMS around the camera (TileGridBakeSystem's chunked sprite bake): the world is
        // far too big to hold one entity per painted cell, so only chunks overlapping the view (+ a
        // margin) are baked. Wired identically in both compositions — the editor's free view streams
        // exactly like the game's follow camera.
        tileBake.FocusBounds = () => camera.VirtualScreenBounds;
        // One mesh per chunk instead of one sprite entity per cell (see BatchChunks): the generated
        // world is ~4k visible cells, and paying culling + sprite prep + a sort entry + a SpriteBatch
        // quad for each of them was the bulk of the frame. Terrain does not Y-sort or get reordered
        // per layer here, which is what makes the trade safe.
        tileBake.BatchChunks = true;

        // The world itself is GENERATED, not loaded (a roguelike gets a new layout per run) — the
        // generator stands exactly where the scene reader would, and re-bakes the grid it hands over.
        _worldGen = new WorldGenSystem(_world, _worldSpec, _pixel, tileBake.Bake, debugDir,
            decorSheet: _adveSheet, gate: _tutorialGate);

        UpdateSystem = BuildUpdatePipeline(inputSystem, replay, sceneReader, tileBake, detection, runner, resolveTexture);
        DrawSystem = BuildDrawPipeline(spriteBatch, graphicsDevice, camera, debugDir);

        if (_editor != null)
        {
            _editor.BindPipelines(_updatePipeline, _drawPipeline);
            EditorOverlay.LogComposition(nameof(GameplayScreen), _updatePipeline, _drawPipeline);
        }
    }

    private ISystem<GameState> BuildUpdatePipeline(GameInputSystem inputSystem, ISystem<GameState>? replay,
        ISystem<GameState> sceneReader, TileGridBakeSystem tileBake,
        TransformCollisionDetectionSystem<CollisionMessage> detection, IParallelRunner runner,
        Func<string, Texture2D?> resolveTexture)
    {
        var p = _updatePipeline;

        p.Add("input", inputSystem, EditTimeBehavior.RunNormally);
        if (replay != null) p.Add("input.replay", replay, EditTimeBehavior.RunNormally);
        if (_editor?.CursorInput != null)
            p.Add("cursorInput", _editor.CursorInput, EditTimeBehavior.RunNormally);

        p.Add("sceneReader", sceneReader, EditTimeBehavior.RunNormally);
        // The level source. Ahead of the tile bake (it hands the bake a grid) and of everything that
        // reads markers (spawns, chests, run flow), so a rebuilt world is never half-applied.
        p.Add("worldGen", _worldGen, EditTimeBehavior.RunNormally);
        p.Add("logic.tileBake", tileBake, EditTimeBehavior.RunNormally);

        if (_editor != null)
        {
            p.Add("editor.dialog", _editor.Dialog, EditTimeBehavior.RunNormally);
            // The rules WORKSPACE weaves AFTER the context menu: while its tileset picker (a popup
            // menu) is open, the menu consumes the click first — the workspace only swallows what
            // reaches it (its own pane clicks + everything beneath).
            p.Add("editor.contextMenu", _editor.Menu, EditTimeBehavior.RunNormally);
            p.Add("editor.rules", _editor.RulesEditor, EditTimeBehavior.RunNormally);
            p.Add("editor.shortcuts", _editor.Shortcuts, EditTimeBehavior.RunNormally);
            p.Add("editor.modal", _editor.Modal, EditTimeBehavior.RunNormally);
            p.Add("editor.commands", _editor.EditorCommands, EditTimeBehavior.RunNormally);
            p.Add("editor.gizmo", _editor.Gizmo, EditTimeBehavior.RunNormally);
            p.Add("editor.proxySync", _editor.ProxySync, EditTimeBehavior.RunNormally);
        }

        // The whole game simulation FREEZES in Edit (the CORE_TENETS interaction matrix): the menu,
        // the pausable combat/physics block, the clock, and the run flow. In Play (the transport's
        // ▶, or a plain run) they run exactly as before.
        // The menu SHELL owns the pause it drives, so it cannot sit inside the gate — a gated menu
        // could never reopen the world it stopped. Its pages follow it and draw only when their own tab
        // is active; each is registered separately so the systems panel and the profiler see them.
        p.Add("logic.menu", new MenuOverlaySystem(_world, _inputs, _pause, _font, _viewportManager), EditTimeBehavior.Freeze);
        // Audio reacts to messages only, and every publisher is gated already, so a frozen world is
        // silent without this system needing to know the freeze exists.
        // Audio BACKEND. Without this registered, every PlaySoundRequest is published into a world nobody
        // is listening to and the game is silently mute — the message is fire-and-forget, so nothing
        // anywhere reports the omission. ContentAudioPlayer degrades to a no-op on a machine with no audio
        // hardware (headless CI), so registering it is safe everywhere.
        // WARMED at load time: a SoundEffect decodes to PCM on first request, and Play runs mid-frame, so
        // an unwarmed game hitches once on the first coin, once on the first swing, once on the first
        // chest. Music is NOT warmed — those are streamed Songs, and residency is the thing they exist to
        // avoid (see GameSounds.SoundEffectKeys).
        var audioPlayer = new ContentAudioPlayer(_content);
        audioPlayer.Preload(GameSounds.SoundEffectKeys);
        p.Add("audio", new AudioSystem(_world, audioPlayer), EditTimeBehavior.RunNormally);
        p.Add("logic.sfx", new SoundEffectsSystem(_world), EditTimeBehavior.Freeze);
        // Music is a SEPARATE backend from the SFX mixer above: the ambient tracks are streamed Songs
        // through MediaPlayer, not SoundEffects, because as PCM the four of them would be 82.6 MB of
        // content. Frozen at edit time so the editor is quiet.
        p.Add("logic.music", new AmbientMusicSystem(_world, new MediaPlayerMusicPlayer(_content), _bossState),
            EditTimeBehavior.Freeze);
        // Asks before throwing a run away. Outside every gate: it is the thing doing the freezing, and R
        // has to work whether or not the world is running.
        p.Add("logic.confirm",
            new ConfirmDialogSystem(_world, _inputs, _pause, _font, _viewportManager),
            EditTimeBehavior.Freeze);
        // The COUNTDOWN SPELL ceremony. OUTSIDE the gate for the same reason the menu is: it freezes the
        // world itself, and a gated freezer could never lift the freeze it applied.
        // Held in a local because the scene-staging harness (below, dev only) has to be able to switch it
        // off: arming a run is an edge this system answers by flying the camera across the world.
        var spell = new CountdownSpellSystem(_world, _inputs, _pause, _font, _pixel,
            _viewportManager, _tutorialGate, _bossState, _progress);
        p.Add("logic.spell", spell, EditTimeBehavior.Freeze);
        p.Add("logic.menu.map", new MapViewSystem(_world, _pause, _mapData), EditTimeBehavior.Freeze);
        p.Add("logic.menu.inventory", new InventoryMenuSystem(_world, _pause, _tuning, _status, _font, _viewportManager),
            EditTimeBehavior.Freeze);
        // The gameplay block as a NAMED GROUP, not one opaque composite (CORE_TENETS §9: "a screen
        // must never pre-build an opaque composite for anything it wants inspectable"). Each child
        // carries its own pause wrapper — identical behaviour to one wrapper around the block, since
        // they all skip together — and in exchange every system is individually visible in the
        // editor's systems panel, individually toggleable, and individually TIMED under
        // MONODREAMS_PROFILE=1. That is how the frame budget stopped being a mystery.
        p.AddGroup("logic.game", EditTimeBehavior.Freeze, g =>
        {
            void Pausable(string name, ISystem<GameState> system) =>
                g.Add(name, new PausableSystem(system, _pause));

            // FIRST: it pushes the loadout's integer stats (max hearts, flame capacity) onto the components
            // that own them, and everything below reads those.
            Pausable("stats", new PlayerStatsSystem(_world, _tuning));
            // BEFORE control on purpose: control's movement lock reads the HealFeedback this writes, and a
            // frame-late read leaks one frame of running into the start of every heal.
            Pausable("heal", new FlameHealSystem(_world, _inputs, _tuning));
            Pausable("control", new PlayerControlSystem(_world, _inputs, _tuning));
            Pausable("attack", new AttackSystem(_world, _inputs, _tuning, _pixel, FlashCollider, _slashFxSheet, _upSlashFxSheet, _downSlashFxSheet));
            Pausable("enemies", new EnemyBehaviorSystem(_world, _tuning, gate: _tutorialGate));
            // The Necromancer: health, regeneration, the lifebar, and the in-range flag the music reads.
            // AFTER the bestiary so his lifebar is placed against this frame's positions.
            Pausable("boss", new NecromancerSystem(_world, _tuning, _pixel, _necroIdle, _necroCast,
                _bossState, _progress));
            // His flame patterns. After him, so a pattern is aimed with this frame's in-range answer.
            Pausable("bossAttacks", new NecromancerAttackSystem(_world, _tuning, _pixel,
                _purpleFire, _whiteFlame, _bossState, _progress));
            // Beating him is what ends a world. Pausable: regenerating is a change to the world.
            Pausable("worldAdvance", new WorldAdvanceSystem(_world, _tuning, _status, _bossState, _progress));
            // Attack spells the items grant — orbiting fires and seekers. After the boss so a seeker aims
            // at this frame's positions, and Pausable because they are gameplay, not presentation.
            Pausable("spells", new SpellSystem(_world, _tuning, _pixel, _redFire, _progress));
            Pausable("velocity", new TransformVelocitySystem(_world, runner));
            Pausable("detection", detection);
            Pausable("resolution", new SolidCollisionResolutionSystem(_world));
            Pausable("playerContact", new PlayerContactSystem(_world));
            Pausable("enemyContact", new EnemyContactSystem(_world, _tuning, FlashCollider, _tutorialGate));
            Pausable("hazards", new HazardResponseSystem(_world, _tuning, FlashCollider, WorldBounds));
            Pausable("chests", new ChestSystem(_world, _inputs, _tuning, _status, _pause, _resolveTexture, _progress));
            // The balloon is NOT pausable: it is a readout, and it should stay on screen (and correct)
            // while the inventory the chest just filled is open over it.
            g.Add("chestBalloon", new ChestBalloonSystem(_world, _tuning, _font, _pixel, _coinFalling));
            // The tutorial wall's key signs. Registered rather than gated: a frozen world still has walls,
            // and the only thing it ticks is the judder of a sign being demanded.
            g.Add("tutorialSigns", new TutorialSignSystem(_world, _pixel, _font));
            // The heal gate. Pausable, because restocking the flames is a change to the world.
            Pausable("healGate", new HealGateSystem(_world, _tuning, _pixel, _progress));
            Pausable("items", new DroppedItemSystem(_world, _tuning, _status, _pause));
            Pausable("lifeFires", new LifeFireSystem(_world, _tuning));
            // Blue specks flying a collected fire into the HUD, crediting the stock on arrival. Gated with
            // gameplay so a frozen world does not bank flames behind the menu.
            Pausable("flameFlight",
                new FlameFlightSystem(_world, _tuning, _camera, _hudAnchors, _pixel));
            // Everything a hit knocks loose — coins, bodies, the shed life fire. It listens for
            // AttackSystem's and WorldCycleSystem's messages, so it only has to run after them.
            // Impact specks (smashed bodies today). Sprites over the shared white pixel, so a burst
            // batches into draws that were happening anyway.
            Pausable("particles", new ParticleBurstSystem(_world, _pixel));
            // The flight is gated with gameplay: a coin should hang in the air while the world is frozen,
            // like everything else, rather than quietly banking itself behind an open menu.
            Pausable("coinFlight", new CoinFlightSystem(_world, _hudAnchors));
            Pausable("debris", new DebrisSystem(_world, _tuning, _pixel, _camera, _hudAnchors,
                coinFalling: _coinFalling, coinIdle: _coinIdle,
                skeletonDead: _skeletonDead, skullDead: _skullDead, lifeFire: _blueFire));
            Pausable("enemySpawn", new EnemySpawnSystem(_world, _pixel, _skeleton, _skull, _progress));
            Pausable("playerAnim", new PlayerAnimationSystem(_world, _tuning));
            // PRESENTATION, not gameplay: it keeps running through a chest's unlock ceremony (the world is
            // frozen but the lid still has to swing) and stops once the panel is actually up. Gated like
            // everything else, this would have frozen the animation the ceremony waits on — a deadlock.
            g.Add("spriteAnim", new PausableSystem(
                new SpriteAnimationSystem(_world, resolveTexture), _pause, runDuringCeremony: true));
        });
        p.Add("logic.clock", new WorldClockSystem(_world, _inputs, _pause, _tuning, _boldFont, _tutorialGate),
            EditTimeBehavior.Freeze);
        p.Add("logic.cycle", new WorldCycleSystem(_world, _tuning, _status, _font),
            EditTimeBehavior.Freeze);
        p.Add("logic.flow", new RunFlowSystem(_world, _inputs, _tuning, _pause, _status, _font, _progress),
            EditTimeBehavior.Freeze);

        // The SCENE-STAGING HARNESS (dev only, MONODREAMS_SCENE_STAGE=<name>): drops the running game
        // into a named situation — beside the boss with a spell build, beside a diamond chest, a full
        // inventory — so a promo capture or a feel test does not begin with twenty minutes of play. See
        // docs/scene-staging.md.
        //
        // NOT BUILT WHEN THE VARIABLE IS UNSET, exactly like the screenshot system below and for the same
        // reason: absent from the pipeline is the only "off" that cannot be got wrong, and a shipped run
        // must be incapable of staging anything. It sits HERE, after the whole gameplay block, because it
        // needs what that block creates on its first update (enemies, dealt chest tiers) and what worldGen
        // publishes a frame later (the Necromancer) — and BEFORE commit/camera, so the frame it teleports
        // her in is also the frame the camera frames her.
        var stagedScene = SceneStage.Requested();
        if (stagedScene != StageScene.None)
            p.Add("logic.stage",
                new SceneStagingSystem(_world, _tuning, _tutorialGate, _bossState, _pause, _status,
                    stagedScene, suppressWhileStaged: [spell]),
                EditTimeBehavior.Freeze);

        // Commit runs in BOTH modes: an Edit-mode gizmo drag must land in LastPosition, or the
        // first Play frame sees a giant Delta and the swept collision tunnels.
        p.Add("commit", new TransformCommitSystem(_world, runner), EditTimeBehavior.RunNormally);
        p.Add("hierarchy", new HierarchySystem(_world), EditTimeBehavior.RunNormally);

        p.AddGroup("camera", EditTimeBehavior.Freeze, g =>
        {
            g.Add("follow", new CameraFollowSystem(_world));
            // BETWEEN follow and sync, deliberately: the shake rides on top of the follow's decision, and
            // sync is the only writer of the live camera adapter (a shake there would break that invariant).
            g.Add("shake", new CameraShakeSystem(_world));
            g.Add("sync", new CameraSyncSystem(_world, _camera, pixelSnap: true));
        });

        // The life meter (the row of fires) is HUD-target SPRITES, and the Edit-mode HUD preview only
        // re-projects screen-space TEXT into the camera frame — so it Freezes rather than sitting
        // glued to the editor window's corner; ▶ Play shows it where the player sees it.
        p.Add("hud.life",
            new LifeHudSystem(_world, _tuning, _blueFire, _redFire, _greenFire, _heart, _graphicsDevice,
                _hudAnchors),
            EditTimeBehavior.Freeze);
        p.Add("hud.stats", new StatsHudSystem(_world, _font, _coinFalling, _hudAnchors, _skullIcon), EditTimeBehavior.RunNormally);
        // The minimap reads the SAME reduced world the menu's map page draws (WorldMapData), so the
        // expensive reduction happens once per run for both.
        p.Add("hud.minimap", new MiniMapSystem(_world, _pause, _mapData), EditTimeBehavior.RunNormally);

        if (_editor != null)
        {
            // The HUD preview (editor only): projects the HUD layer's members into the camera
            // entity's frame while Paused (after the HUD-content writers, before draw prep) —
            // restores the real HUD pass the moment Play starts.
            p.Add("editor.hudPreview", new HudPreviewSystem(_world, _viewportManager),
                EditTimeBehavior.RunNormally);
            p.AddGroup("editor.toolbar", EditTimeBehavior.RunNormally, g =>
            {
                g.Add("meshPrep", _editor.ToolbarMeshPrep);
                g.Add("clicks", _editor.ToolbarClicks);
                g.Add("tooltip", _editor.Tooltip);
                g.Add("viewportTabs", _editor.ViewportTabs);
                g.Add("workspaceTabs", _editor.WorkspaceTabs);
            });
            p.Add("editor.systemsPanel", _editor.SystemsPanel, EditTimeBehavior.RunNormally);
            p.Add("editor.inspector", _editor.Inspector, EditTimeBehavior.RunNormally);
            p.Add("editor.cameraNav", _editor.CameraNav, EditTimeBehavior.RunNormally);
            if (_editor.CursorPosition != null)
                p.Add("cursorPosition", _editor.CursorPosition, EditTimeBehavior.RunNormally);
            if (_editor.Palette != null)
                p.Add("editor.palette", _editor.Palette, EditTimeBehavior.RunNormally);
            p.Add("editor.tilePaint", _editor.TilePaint, EditTimeBehavior.RunNormally);
            p.Add("editor.shell", _editor.Shell, EditTimeBehavior.RunNormally);
            p.Add("editor.statusBar", _editor.StatusBar, EditTimeBehavior.RunNormally);
            if (_editor.EditorOpDriver != null)
                p.Add("editor.opDriver", _editor.EditorOpDriver, EditTimeBehavior.RunNormally);
        }

        return p.Build();
    }

    private ISystem<GameState> BuildDrawPipeline(SpriteBatch spriteBatch, GraphicsDevice graphicsDevice,
        Camera camera, string debugDir)
    {
        var p = _drawPipeline;

        p.AddGroup("drawPrep", EditTimeBehavior.RunNormally, g =>
        {
            g.Add("culling", new CullingSystem(_world, camera));
            // PIXEL ART: sprite positions AND the camera snap to whole world pixels, so every art pixel
            // covers exactly GameplayLayers.CameraZoom screen pixels. Without both halves a fractional
            // camera or a sprite mid-arc renders the same art pixel 1px wide here and 3px there — which
            // is the "fake pixels" look, and it is the same complaint as a mismatched HUD scale.
            g.Add("spritePrep", new SpritePrepSystem(_world, graphicsDevice, pixelPerfectRendering: true));
            // Scene layers (designer-created): remap members' just-prepped draw depths from
            // (layer order, within-layer key); hidden layers draw transparent. Layer-less
            // entities pass through untouched.
            g.Add("sceneLayers", new SceneLayerSystem(_world));
            g.Add("ySort", new YSortSystem(_world, camera, _layers));
            // PIXEL ART, text half: the font is an 8px face drawn at WHOLE scales, so a fractional
            // POSITION would smear it exactly as a fractional scale would — and centred text
            // (the status line) lands on half pixels constantly. Both halves or neither.
            g.Add("textPrep", new TextPrepSystem(_world, pixelPerfectRendering: true));
        });

        // debug_colliders (PlayerTuning.DebugColliders): the player / enemy / hazard collider
        // outlines, always on and blinking WHITE on every registered contact. Filtered to those
        // three — the terrain bakes ~90 merged colliders that would otherwise bury the overlay.
        // Runs after the draw prep so its transient meshes survive to the render this frame.
        //
        // NOT BUILT WHEN THE FLAG IS OFF, and that is about its CONSTRUCTOR, not its Update: the
        // system opens a live `ColliderTagComponent` EntitySet, which DefaultEcs then maintains on
        // every collider entity the world creates or disposes — every baked terrain rect, every
        // enemy, for the whole run — to feed an overlay nobody is looking at. `FlashCollider` is
        // already null-conditional, so the damage sites need no change.
        ColliderDebugSystem.Enabled = _tuning.DebugColliders;
        if (_tuning.DebugColliders)
        {
            _colliderDebug = new ColliderDebugSystem(_world)
            {
                Filter = e => e.Has<PlayerStateComponent>() || e.Has<EnemyComponent>() || e.Has<HazardComponent>(),
            };
            p.Add("debug.colliders", _colliderDebug, EditTimeBehavior.RunNormally);
        }

        if (_editor != null)
        {
            p.Add("editor.selection", _editor.Selection, EditTimeBehavior.RunNormally);
            p.Add("editor.overlayPrep", _editor.OverlayPrep, EditTimeBehavior.RunNormally);
        }

        // TEXT SAMPLES NEAREST HERE, against the engine default of LinearClamp. That default is right
        // for the font it was written for — a 72px face drawn at 0.24, where linear filtering hides the
        // downsample — and wrong for this game's: PixelOperator8 is an 8px face drawn at WHOLE multiples
        // (GameplayLayers.FontKey), so linear filtering does nothing but smear hard pixel edges into
        // 2-3 grey steps. Measured before the change: a stem that should have been a solid 3px block
        // read as `.:-=+++++++=-:.` across it.
        p.Add("renderMain", new MasterRenderSystem(spriteBatch, graphicsDevice, _world,
            RenderTargetID.Main, _mainTarget, camera, textSampler: SamplerState.PointClamp),
            EditTimeBehavior.RunNormally);
        p.Add("renderHUD", new MasterRenderSystem(spriteBatch, graphicsDevice, _world,
            RenderTargetID.HUD, _hudTarget, textSampler: SamplerState.PointClamp),
            EditTimeBehavior.RunNormally);
        if (_editor != null)
            p.Add("editor.renderChrome", _editor.ChromeRender, EditTimeBehavior.RunNormally);

        var renderLayers = new List<RenderLayer>
        {
            RenderLayer.Main(_mainTarget),
            RenderLayer.HUD(_hudTarget),
        };
        if (_editor != null) renderLayers.Add(_editor.ChromeLayer);
        p.Add("finalDraw", new FinalDrawSystem(spriteBatch, graphicsDevice, _viewportManager, renderLayers),
            EditTimeBehavior.RunNormally);

        // Frame capture, MONODREAMS_SCREENSHOT only — and absent from the pipeline entirely without
        // it, rather than registered-and-inert. Constructing it is not free of side effects: it mkdirs
        // the debug directory and logs, so a shipped run that never captures anything was still
        // creating a debug/ folder beside the executable on every boot.
        //
        // The whole environment contract (=1/png for verification shots, =raw for a 60 fps take, plus the
        // interval and frame-cap overrides) lives in FromEnvironment, so there is one reader of it.
        var capture = ScreenshotCaptureSystem.FromEnvironment(graphicsDevice, debugDir);
        if (capture != null)
        {
            // Camera AND player pose in the filename: agents map screenshot pixels to world
            // coordinates, and can tell "the player left the view" from "the camera drifted".
            // (PNG mode only — raw frame names carry geometry and a timestamp instead.)
            capture.AnnotateFilename = () => FormattableString.Invariant(
                $"cam{camera.Position.X:F0}x{camera.Position.Y:F0}z{camera.Zoom:F2}_ply{PlayerPose()}");
            p.Add("screenshots", capture, EditTimeBehavior.RunNormally);
        }

        return p.Build();
    }

    public ISystem<GameState> UpdateSystem { get; }
    public ISystem<GameState> DrawSystem { get; }
    public World World => _world;

    public void Load(ScreenController screenController, ContentManager content)
    {
        if (_editor != null)
        {
            // The transport wiring (mirrors the reference editor screens): the reload = rebuild the
            // code-built content (player/slash/hint), then reload the scene FROM DISK and reposition
            // the player on the fresh spawn. The four ctor-created HUD labels survive the Restart
            // sweep (their owner systems hold them by reference).
            _editor.SetSceneId(SceneId);
            _editor.Transport.RebuildCodeContent = CreateCodeContent;
            _editor.Transport.ReloadSceneContent = () =>
            {
                LoadWorldAndPlacePlayer(content);
            };
            _editor.Transport.KeepAlive = entity =>
                (entity.Has<EntityInfoComponent>() && entity.Get<EntityInfoComponent>().Type
                    is "StatsHud" or "WorldClockHud" or "InventoryMenu" or "StatusText")
                // The HUD grouping layer (screen-space) survives too — its member texts do, and a
                // swept layer would orphan their ChildOf. Matched on the flag, robust to a rename.
                || (entity.Has<MonoDreams.Component.Level.SceneLayerComponent>()
                    && entity.Get<MonoDreams.Component.Level.SceneLayerComponent>().ScreenSpace);

            CreateCodeContent();
            if (!_editor.RestorePendingActivation(screenController.State))
                LoadWorldAndPlacePlayer(content);
            _editor.BindSceneCatalog(GameRoot.Screen.Gameplay,
                () => screenController.RegisteredScreens,
                entry => screenController.LoadScreen(entry.ScreenName));

            Logger.Info($"Gameplay loaded under the EDITOR: world '{SceneId}', transport Paused. " +
                        $"Project root: {(_projectContext is { Resolved: true } ? _projectContext.ProjectRoot : "(unresolved — Save disabled)")}.");
            return;
        }

        CreateCodeContent();
        LoadWorldAndPlacePlayer(content);
        Logger.Info($"Gameplay loaded: {DescribeWorld()}.");
    }

    /// <summary>The code-built (never serialized) content: the player, the slash flash, and the
    /// controls hint. Restart sweeps and re-creates these through the transport's
    /// <c>RebuildCodeContent</c>; the scene load that follows repositions the player.</summary>
    private void CreateCodeContent()
    {
        var player = GameplayFactory.CreatePlayer(_world, new Vector2(120, -100), _pixel, _tuning, _witchAtlas);
        if (_slashFxSheet != null) GameplayFactory.CreateSlashFx(_world, _slashFxSheet, player);
        if (_healFxSheet != null) GameplayFactory.CreateHealFx(_world, _healFxSheet);
        else Logger.Warning($"Heal FX art missing ({WitchSprites.HealFxKey}) — healing shows no effect.");
        if (_editorEnabled) AttachHudLayer();
    }

    /// <summary>
    /// The editor's <b>HUD layer</b> (Blender-collections grouping): a code-created SCREEN-SPACE
    /// scene layer named "HUD" (never serialized — no <c>SceneObjectComponent</c>) that groups the
    /// game's screen-fixed text (stats, clock, inventory, status, hint) in the Entities hierarchy.
    /// <c>HudPreviewSystem</c> projects the members into the camera entity's frame while Paused —
    /// "fixed over the CAMERA, not the editor viewer" — and the eye toggle hides them while
    /// designing. Idempotent: re-run after every code-content rebuild (Restart), re-parenting any
    /// member the sweep re-created. Locked so placements never target it.
    /// </summary>
    private void AttachHudLayer()
    {
        var hud = default(Entity);
        using (var layers = _world.GetEntities().With<MonoDreams.Component.Level.SceneLayerComponent>().AsSet())
        {
            foreach (var layer in layers.GetEntities())
                if (layer.Get<MonoDreams.Component.Level.SceneLayerComponent>().ScreenSpace)
                {
                    hud = layer;
                    break;
                }
        }
        if (!hud.IsAlive)
        {
            hud = _world.CreateEntity();
            hud.Set(new EntityInfoComponent("Layer", "HUD"));
            hud.Set(new TransformComponent(Vector2.Zero));
            hud.Set(new MonoDreams.Component.Level.SceneLayerComponent
            {
                Order = 1000, // listed above every world layer (front-most)
                ScreenSpace = true,
                Locked = true, // never a placement target
            });
        }

        using var texts = _world.GetEntities()
            .With<MonoDreams.Component.Draw.DynamicTextComponent>().With<EntityInfoComponent>().AsSet();
        foreach (var text in texts.GetEntities())
        {
            if (text.Get<EntityInfoComponent>().Type
                is not ("StatsHud" or "WorldClockHud" or "InventoryMenu" or "StatusText" or "ControlsHint"))
                continue;
            // Re-parent when unparented OR the old parent died (a renamed/rebuilt layer).
            if (text.Has<ChildOfComponent>() && text.Get<ChildOfComponent>().Parent.IsAlive) continue;
            MonoDreams.Extension.EntityHierarchyExtensions.SetParent(text, hud);
        }
    }

    /// <summary>
    /// Brings a world into being and puts the player in it. Two sources, one seam:
    /// <list type="bullet">
    ///   <item><b>Generated</b> (the default — a roguelike gets a new layout per run):
    ///   <see cref="WorldGenSystem"/> carves a 6400x2400px multi-biome world from a seed
    ///   (<c>MONODREAMS_SEED</c> pins it) and publishes it synchronously.</item>
    ///   <item><b>Authored</b> (<c>MONODREAMS_SCENE=&lt;id&gt;</c>): loads that native
    ///   <c>.mdscene</c> instead — how a hand-built level (the original <c>proto</c> arena) is
    ///   played and edited, and the path the editor's scene catalog uses.</item>
    /// </list>
    /// Both end the same way: place the player and camera on the spawn marker, then clamp the camera
    /// to the world's extent.
    /// </summary>
    private void LoadWorldAndPlacePlayer(ContentManager content)
    {
        var authoredScene = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_SCENE");
        if (!string.IsNullOrWhiteSpace(authoredScene))
        {
            if (!NativeLevelLoader.TryPublishSceneLoad(_world, content.RootDirectory, authoredScene, _projectContext))
                Logger.Error($"Gameplay: native scene '{authoredScene}' not found in content — the world did " +
                             "not load. Check the MGCB /copy: entry for Content/Levels/" + authoredScene + ".mdscene.");
        }
        else
        {
            _world.Publish(new Gameplay.Message.WorldGenerate(WorldGenSystem.InitialSeed()));
        }

        var spawn = FindSpawnPoint();
        PlacePlayerAt(spawn);
        SnapCameraToSpawn(spawn);
        ApplyCameraBounds();
        Logger.Info($"Gameplay: player placed at spawn {spawn}.");
    }

    /// <summary>The generated world's extent in world units, generously margined — the last-resort
    /// fence <c>HazardResponseSystem</c> rewinds a player back over. Null for an authored scene (its
    /// bounds are whatever the author drew; the arena is closed).</summary>
    private Rectangle? WorldBounds()
    {
        if (_worldGen.Current is not { } world) return null;
        var origin = _worldGen.GridOrigin;
        var cell = _worldSpec.CellSize;
        // A margin of one room's height: inside it the player is merely somewhere odd, outside it they
        // are gone. Being lenient matters — a legitimate jump above the ceiling must not trip this.
        const int margin = 512;
        return new Rectangle(
            (int)origin.X - margin, (int)origin.Y - margin,
            world.WidthCells * cell + margin * 2, world.HeightCells * cell + margin * 2);
    }

    /// <summary>The player's pose for the screenshot filename: world position, grounded flag, and the
    /// live enemy count — enough to read a run's state off a frame without opening the log.</summary>
    private string PlayerPose()
    {
        using var players = _world.GetEntities().With<PlayerStateComponent>().With<TransformComponent>().AsSet();
        foreach (var player in players.GetEntities())
        {
            var position = player.Get<TransformComponent>().Position;
            var grounded = player.Get<PlayerStateComponent>().Grounded ? "g" : "a";
            return FormattableString.Invariant($"{position.X:F0}x{position.Y:F0}{grounded}");
        }
        return "none";
    }

    /// <summary>Which world is live, for the log: the generated seed or the authored scene id.</summary>
    private string DescribeWorld() => _worldGen.Current is { } world
        ? $"generated world seed {world.Seed} ({world.Rooms.Count} rooms, " +
          $"{world.WidthCells * _worldSpec.CellSize}x{world.HeightCells * _worldSpec.CellSize}px)"
        : $"authored scene '{PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_SCENE") ?? SceneId}'";

    private Vector2 FindSpawnPoint()
    {
        using var spawns = _world.GetEntities().With<PlayerSpawnComponent>().With<TransformComponent>().AsSet();
        foreach (var spawn in spawns.GetEntities())
            return spawn.Get<TransformComponent>().Position;
        Logger.Warning("Gameplay: the world has no PlayerSpawn entity; spawning at a fallback point.");
        return new Vector2(120, -100);
    }

    private void PlacePlayerAt(Vector2 spawn)
    {
        using var players = _world.GetEntities().With<PlayerStateComponent>().With<TransformComponent>().AsSet();
        foreach (var player in players.GetEntities())
        {
            var transform = player.Get<TransformComponent>();
            transform.Position = spawn;
            transform.CommitPosition();
            return;
        }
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

    /// <summary>Pixel-art session defaults for the editor: snap ON at a 32px grid (the tile size)
    /// and the grid overlay VISIBLE (see EditorScreen's original rationale).</summary>
    private void ApplyPixelArtDefaults()
    {
        using var gizmoStates = _world.GetEntities().With<GizmoStateComponent>().AsSet();
        foreach (var entity in gizmoStates.GetEntities())
        {
            ref var gizmo = ref entity.Get<GizmoStateComponent>();
            gizmo.SnapEnabled = true;
            gizmo.GridStep = 8f; // the adve terrain's tile size
            gizmo.StampSpacing = 8f;
        }
        using var overlaySettings = _world.GetEntities().With<ViewportOverlaySettingsComponent>().AsSet();
        foreach (var entity in overlaySettings.GetEntities())
        {
            ref var settings = ref entity.Get<ViewportOverlaySettingsComponent>();
            settings.ShowGrid = true;
        }
    }

    /// <summary>Clamp the camera follow inside the world: bounds = the AABB of every level collider
    /// AND every painted tile cell, shrunk by half the view (at the scene camera's authored zoom).
    /// The cells matter: at load time the terrain's colliders don't exist yet (the tile bake runs
    /// on the first frame), so a painted world clamped by colliders alone would pin the camera to
    /// the marker AABB (the gate + exit).</summary>
    private void ApplyCameraBounds()
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        var any = false;

        using (var colliders = _world.GetEntities().With<BoxColliderComponent>().With<TransformComponent>().AsSet())
        {
            foreach (var entity in colliders.GetEntities())
            {
                if (entity.Has<PlayerStateComponent>()) continue;
                var rect = SATCollision.BoxWorldRect(entity.Get<BoxColliderComponent>(), entity.Get<TransformComponent>());
                min = Vector2.Min(min, rect.Position);
                max = Vector2.Max(max, rect.Position + rect.Size);
                any = true;
            }
        }

        using (var grids = _world.GetEntities()
                   .With<MonoDreams.Component.Level.TileGridComponent>().With<TransformComponent>().AsSet())
        {
            foreach (var entity in grids.GetEntities())
            {
                var grid = entity.Get<MonoDreams.Component.Level.TileGridComponent>();
                var anchor = entity.Get<TransformComponent>().WorldPosition;
                foreach (var key in grid.Cells.Keys)
                {
                    var (cx, cy) = MonoDreams.Component.Level.TileGridComponent.Unpack(key);
                    var topLeft = anchor + new Vector2(cx * grid.CellSize, cy * grid.CellSize);
                    min = Vector2.Min(min, topLeft);
                    max = Vector2.Max(max, topLeft + new Vector2(grid.CellSize));
                    any = true;
                }
            }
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
