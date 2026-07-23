using DefaultEcs.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoDreams.Component;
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
/// <para>It wires the MonoDreams runtime — a <see cref="ViewportManager"/> + <see cref="Camera"/>
/// (virtual resolution), a parallel runner, a <see cref="SpriteBatch"/>, and a
/// <see cref="ScreenController"/> that drives the active <see cref="IGameScreen"/>. Screens register
/// here; add more as prototypes grow.</para>
/// </summary>
public class GameRoot : Game
{
    public const int VirtualWidth = 1280;
    public const int VirtualHeight = 720;

    /// <summary>Screen ids registered with the <see cref="ScreenController"/>.</summary>
    public static class Screen
    {
        public const string Playground = "Playground";
        public const string Editor = "Editor";
    }

    private readonly GraphicsDeviceManager _graphics;
    private readonly ViewportManager _viewportManager;
    private readonly Camera _camera;

    private SpriteBatch _spriteBatch = null!;
    private DefaultParallelRunner _runner = null!;
    private ScreenController _screenController = null!;

    public GameRoot()
    {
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
    }

    protected override void Initialize()
    {
        var debugDir = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_DEBUG_DIR")
            ?? PlatformServices.Current.CombinePath(PlatformServices.Current.BaseDirectory, "debug");
        Logger.Initialize(debugDir);
        Logger.Info("Gmtk2026 starting.");

        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _runner = new DefaultParallelRunner(1);
        _screenController = new ScreenController(this, _runner, _viewportManager, _camera, _spriteBatch, Content);

        // MONODREAMS_EDITOR=1 boots the in-game level editor (Edit mode); otherwise the base game screen.
        var editorEnabled = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_EDITOR") == "1";
        if (editorEnabled)
        {
            _screenController.RegisterScreen(Screen.Editor,
                () => new EditorScreen(this, GraphicsDevice, Content, _camera, _viewportManager, _spriteBatch));
            _screenController.State.RunMode = RunMode.Edit;
            Logger.Info("Editor run flag active (MONODREAMS_EDITOR=1): booting the editor overlay in Edit mode.");
            _screenController.LoadScreen(Screen.Editor);
        }
        else
        {
            _screenController.RegisterScreen(Screen.Playground,
                () => new PlaygroundScreen(GraphicsDevice, _viewportManager, _camera, _spriteBatch));
            _screenController.LoadScreen(Screen.Playground);
        }

        base.Initialize();
    }

    protected override void Update(GameTime gameTime)
    {
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed ||
            Keyboard.GetState().IsKeyDown(Keys.Escape))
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
