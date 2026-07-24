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
        Logger.Initialize(debugDir);
        Logger.Info("Gmtk2026 starting.");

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

    protected override void Update(GameTime gameTime)
    {
        // First-frame HiDPI application (see ApplyEditorHiDpi): the OS window has its real size
        // only once the run loop starts, so Initialize is too early to measure it.
        if (!_hiDpiApplied)
        {
            _hiDpiApplied = true;
            ApplyEditorHiDpi();
        }

        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed ||
            (!_editor && Keyboard.GetState().IsKeyDown(Keys.Escape)))
            Exit();

        _screenController.Update(gameTime);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        _screenController.Draw(gameTime);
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
