using DefaultEcs.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoDreams.Component;
using MonoDreams.LevelEditor.Composition;
using MonoDreams.Platform;
using MonoDreams.Renderer;
using MonoDreams.Screen;
using MonoDreams.State;
using Gmtk2026.Screens;

namespace Gmtk2026;

/// <summary>
/// The MonoGame <see cref="Game"/> for Gmtk2026. The per-platform heads
/// (Gmtk2026.Desktop / Gmtk2026.Web) construct and run this; all shared game logic
/// lives here in the Core library so both backends share one code path.
///
/// <para>Host wiring mirrors the engine's Demos head (<c>MonoDreams.Demos/Game1.cs</c>): a
/// <see cref="ViewportManager"/> + <see cref="Camera"/> at a virtual resolution, a
/// <see cref="ScreenController"/> driving the active <see cref="IGameScreen"/>, and — under the
/// editor run flag (<c>--editor</c> / <c>MONODREAMS_EDITOR=1</c>) — the editor host services:
/// a resolved <see cref="EditorProjectContext"/> (Save/Scenes/palette root), a host-scoped
/// <see cref="EditorSession"/>, first-update + on-resize <see cref="EditorHiDpi"/> (crisp chrome at
/// device resolution on Retina), and a user-resizable window.</para>
/// </summary>
public class GameRoot : Game
{
    public const int VirtualWidth = 1280;
    public const int VirtualHeight = 720;

    /// <summary>Screen ids registered with the <see cref="ScreenController"/>.</summary>
    public static class Screen
    {
        public const string Gameplay = "Gameplay";
        public const string Playground = "Playground";
    }

    private readonly GraphicsDeviceManager _graphics;
    private readonly ViewportManager _viewportManager;
    private readonly Camera _camera;
    private readonly bool _editor;

    private SpriteBatch _spriteBatch = null!;
    private DefaultParallelRunner _runner = null!;
    private ScreenController _screenController = null!;
    private bool _hiDpiApplied;

    public GameRoot(string[]? args = null)
    {
        // The editor run configuration: `--editor` launch arg or MONODREAMS_EDITOR=1 env var —
        // the ONLY way into the editor (the transport model).
        _editor = EditorRunFlag.IsEnabled(args, global::System.Environment.GetEnvironmentVariable);

        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
#if MONODREAMS_WEB
        // BlazorGL / WebGL is Reach-profile only.
        _graphics.GraphicsProfile = GraphicsProfile.Reach;
#else
        _graphics.GraphicsProfile = GraphicsProfile.HiDef;
        _graphics.PreferredBackBufferWidth = VirtualWidth;
        _graphics.PreferredBackBufferHeight = VirtualHeight;
        _graphics.SynchronizeWithVerticalRetrace = true;
        _graphics.ApplyChanges();
#endif

        // The virtual resolution the world is authored against; the ViewportManager scales it to
        // the real backbuffer (a web head sizes the canvas from the host page).
        _viewportManager = new ViewportManager(this, VirtualWidth, VirtualHeight);
        _camera = new Camera(VirtualWidth, VirtualHeight);

        // OS-window resize is a desktop concern; a web head sizes from the host page.
#if !MONODREAMS_WEB
        Window.ClientSizeChanged += (_, _) =>
        {
            if (!ApplyEditorHiDpi())
                InitializeRenderer(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        };
        // The editor is a desktop authoring tool — let the designer resize the window like any IDE.
        if (_editor) Window.AllowUserResizing = true;
#endif
    }

    private void InitializeRenderer(int realScreenWidth, int realScreenHeight)
    {
        _viewportManager.ScreenWidth = realScreenWidth;
        _viewportManager.ScreenHeight = realScreenHeight;
        _camera.RecalculateTransformationMatrices();
    }

    /// <summary>
    /// Editor runs render at DEVICE resolution (macOS Retina: the stock DesktopGL backbuffer is
    /// logical-size and OS-upscaled ~2x — blurry chrome/overlays). Applied on the first Update —
    /// not in Initialize, where the OS window still has its pre-resize default size — and
    /// re-applied on every resize; returns whether the device-resolution path took over.
    /// </summary>
    private bool ApplyEditorHiDpi()
    {
        if (!_editor) return false;
        var result = EditorHiDpi.TryEnable(this);
        if (!result.Applied) return false;
        _viewportManager.DevicePixelRatio = result.Scale;
        InitializeRenderer(result.Width, result.Height);
        return true;
    }

    protected override void Initialize()
    {
        var debugDir = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_DEBUG_DIR")
            ?? PlatformServices.Current.CombinePath(PlatformServices.Current.BaseDirectory, "debug");
        // Log level. In a DEBUG build: DEBUG on desktop (a file sink is cheap, and the replay harness
        // greps Debug lines), INFO in a browser (every line becomes a console.log, expensive enough
        // that a world bake's few hundred Debug lines are a visible hitch). In a RELEASE build —
        // the configuration that ships to itch — WARNING on both heads: a player has no use for the
        // running commentary, and at Warning the interpolated-message handlers in Logger discard a
        // routine line without formatting it at all, so the ~390 call sites cost a compare each.
        // Warnings and errors still go through, because a broken install reports itself that way.
        // MONODREAMS_LOG_LEVEL overrides in BOTH configurations — a shipped build is still
        // debuggable by env var, which is how a player-reported bug gets a log.
        var levelName = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_LOG_LEVEL");

        // MONODREAMS_PROFILE=1 turns on per-system frame timing (SystemProfiler) — the way to find
        // out which system is eating the frame, identically on desktop and in the browser (where the
        // log reaches the dev console). Read BEFORE the level is settled because the profiler's whole
        // output is Info lines: a Release build defaulting to Warning would run the instrumentation
        // and swallow the table, and the configuration you most want to profile is the one that ships.
        MonoDreams.Debug.SystemProfiler.Enabled =
            PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_PROFILE") == "1";

#if !DEBUG
        var defaultLevel = MonoDreams.Debug.SystemProfiler.Enabled ? LogLevel.Info : LogLevel.Warning;
#elif MONODREAMS_WEB
        var defaultLevel = LogLevel.Info;
#else
        var defaultLevel = LogLevel.Debug;
#endif
        var level = levelName?.ToLowerInvariant() switch
        {
            "debug" => LogLevel.Debug,
            "info" => LogLevel.Info,
            "warning" or "warn" => LogLevel.Warning,
            "error" => LogLevel.Error,
            _ => defaultLevel,
        };
        Logger.Initialize(debugDir, level);
        Logger.Info($"Gmtk2026 starting (log level {level}).");

        if (MonoDreams.Debug.SystemProfiler.Enabled)
            Logger.Info("[perf] per-system profiling ON (MONODREAMS_PROFILE=1).");

        InitializeRenderer(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);

        GraphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        GraphicsDevice.BlendState = BlendState.AlphaBlend;

        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _runner = new DefaultParallelRunner(1);
        _screenController = new ScreenController(this, _runner, _viewportManager, _camera, _spriteBatch, Content);

        // The editor is the running GAME under a run configuration (CORE_TENETS §9) — one screen
        // serves both modes. Under the flag it composes the EditorOverlay over the gameplay world
        // (gameplay Freeze-gated, transport boots Paused); without it, the plain game.
        EditorSession? session = null;
        EditorProjectContext? projectContext = null;
        if (_editor)
        {
            // Resolve the versioned project (desktop-only): MONODREAMS_PROJECT_ROOT or a walk-up /
            // repo search for the source game.mdproj (the hint disambiguates ours). Save, the Scenes
            // panel, and the asset palette all key off this; unresolved disables Save loudly.
            projectContext = EditorProjectContext.Resolve("Gmtk2026.Core");
            // The host-scoped editor session, seeded with the boot scene id so the boot tab is named.
            session = new EditorSession(GameplayScreen.SceneId);
        }

        _screenController.RegisterScreen(Screen.Gameplay,
            () => new GameplayScreen(this, GraphicsDevice, _viewportManager, _camera, _spriteBatch, _runner,
                Content, editorEnabled: _editor, session: session, projectContext: projectContext),
            new ScreenInfo("Gameplay", GameplayScreen.SceneId));
        _screenController.RegisterScreen(Screen.Playground,
            () => new PlaygroundScreen(GraphicsDevice, _viewportManager, _camera, _spriteBatch));

        if (_editor)
        {
            _screenController.State.RunMode = EditorRunFlag.InitialRunMode(true);
            Logger.Info("Editor run flag active (--editor / MONODREAMS_EDITOR=1): booting the gameplay screen under the editor overlay, Paused.");
        }
        _screenController.LoadScreen(Screen.Gameplay);

        base.Initialize();
    }

    private float _perfTimer;
    private readonly global::System.Diagnostics.Stopwatch _frameClock = new();
    private double _updateMs, _drawMs;
    private int _timedFrames;

    protected override void Update(GameTime gameTime)
    {
        // First-frame HiDPI application (see ApplyEditorHiDpi): the OS window has its real size
        // only once the run loop starts, so Initialize is too early to measure it.
        if (!_hiDpiApplied)
        {
            _hiDpiApplied = true;
            ApplyEditorHiDpi();
        }

        // ESCAPE NO LONGER EXITS. It is a menu key now (it opens the map page and closes the menu — see
        // MenuOverlaySystem), and this handler ran before any of that: pressing Esc for the map killed
        // the run instead. Worth knowing how it hid — the scripted input replay drives ACTION states
        // directly and never touches Keyboard.GetState(), so a screenshot test of the menu passed
        // perfectly while the real key quit the game. Desktop players close the window to quit; the
        // gamepad Back button still exits.
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed)
            Exit();

        if (!MonoDreams.Debug.SystemProfiler.Enabled)
        {
            _screenController.Update(gameTime);
            base.Update(gameTime);
            return;
        }

        // MONODREAMS_PROFILE=1: the whole-frame envelope (update + draw wall time) alongside the
        // per-system table, so "which system" and "is it even the systems" are answered together.
        _frameClock.Restart();
        _screenController.Update(gameTime);
        _updateMs += _frameClock.Elapsed.TotalMilliseconds;
        _timedFrames++;
        MonoDreams.Debug.SystemProfiler.CountFrame();

        var state = _screenController.State;
        if (state != null)
        {
            _perfTimer += state.Time;
            if (_perfTimer >= MonoDreams.Debug.SystemProfiler.ReportInterval)
            {
                _perfTimer = 0f;
                var frames = Math.Max(1, _timedFrames);
                Logger.Info($"[perf] frame envelope: update {_updateMs / frames:0.00}ms + draw " +
                            $"{_drawMs / frames:0.00}ms = {(_updateMs + _drawMs) / frames:0.00}ms " +
                            $"({frames} frames; 16.67ms is the 60fps budget)");
                var report = MonoDreams.Debug.SystemProfiler.Report();
                if (report != null) Logger.Info(report);
                _updateMs = _drawMs = 0;
                _timedFrames = 0;
            }
        }

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        if (!MonoDreams.Debug.SystemProfiler.Enabled)
        {
            _screenController.Draw(gameTime);
            base.Draw(gameTime);
            return;
        }

        _frameClock.Restart();
        _screenController.Draw(gameTime);
        _drawMs += _frameClock.Elapsed.TotalMilliseconds;
        base.Draw(gameTime);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _screenController?.Dispose();
            _runner?.Dispose();
            _spriteBatch?.Dispose();
            _graphics?.Dispose();
            Logger.Shutdown();
        }
        base.Dispose(disposing);
    }
}
