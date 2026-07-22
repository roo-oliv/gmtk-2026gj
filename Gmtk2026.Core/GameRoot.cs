using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoDreams.Platform;
using MonoDreams.State;

namespace Gmtk2026;

/// <summary>
/// The MonoGame <see cref="Game"/> for Gmtk2026. The per-platform heads
/// (Gmtk2026.Desktop / Gmtk2026.Web) construct and run this; all shared game logic
/// lives here in the Core library so both backends share one code path.
/// </summary>
public class GameRoot : Game
{
    private readonly GraphicsDeviceManager _graphics;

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
#endif
    }

    protected override void Initialize()
    {
        var debugDir = PlatformServices.Current.CombinePath(PlatformServices.Current.BaseDirectory, "debug");
        Logger.Initialize(debugDir);
        Logger.Info("Gmtk2026 starting.");
        base.Initialize();
    }

    protected override void Update(GameTime gameTime)
    {
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(Color.CornflowerBlue);
        base.Draw(gameTime);
    }
}
