using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Platform;
using MonoDreams.Renderer;
using MonoDreams.Screen;
using MonoDreams.State;
using MonoDreams.System.Debug;
using MonoDreams.System.Draw;

namespace Gmtk2026.Screens;

/// <summary>
/// The starter game screen — the template to grow prototypes from. It stands up the reference
/// render pipeline (prep → master-render per target → final composite) over a fresh ECS world and
/// draws two things: a world-space sprite on the <see cref="RenderTargetID.Main"/> target (through
/// the <see cref="Camera"/>) and a screen-space bitmap-font label on the HUD target. The label
/// proves the content pipeline end-to-end — the font is loaded from built content in <see cref="Load"/>.
///
/// <para>Deliberately minimal: no culling (a couple of entities), no Y-sort, no meshes. Copy this
/// and add gameplay systems / entities as prototypes take shape. The editor overlay is composed
/// over a screen like this in a later pass.</para>
/// </summary>
public sealed class PlaygroundScreen : IGameScreen
{
    /// <summary>Content key of the bundled bitmap font (see Content/Content.mgcb).</summary>
    public const string FontKey = "Fonts/UAV-OSD-Sans-Mono-72-White-fnt";

    private readonly GraphicsDevice _graphicsDevice;
    private readonly ViewportManager _viewportManager;
    private readonly Camera _camera;
    private readonly World _world;
    private readonly RenderTarget2D _mainTarget;
    private readonly RenderTarget2D _hudTarget;

    private Texture2D? _pixel;
    private bool _loggedFirstTick;

    public PlaygroundScreen(GraphicsDevice graphicsDevice, ViewportManager viewportManager,
        Camera camera, SpriteBatch spriteBatch)
    {
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _camera = camera;
        _world = new World();

        var vw = viewportManager.VirtualWidth;
        var vh = viewportManager.VirtualHeight;
        _mainTarget = new RenderTarget2D(graphicsDevice, vw, vh);
        _hudTarget = new RenderTarget2D(graphicsDevice, vw, vh);

        UpdateSystem = new ActionSystem<GameState>(Tick);

        // Optional frame capture: set MONODREAMS_SCREENSHOT=1 to dump PNGs of the composited backbuffer
        // to the debug dir (off by default). Handy for verifying visuals without eyeballing a window.
        var debugDir = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_DEBUG_DIR")
            ?? PlatformServices.Current.CombinePath(PlatformServices.Current.BaseDirectory, "debug");
        var wantsScreenshot = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_SCREENSHOT") == "1";
        var screenshotSystem = new ScreenshotCaptureSystem(graphicsDevice, captureIntervalSeconds: 0.5f, debugDir)
        {
            IsEnabled = wantsScreenshot
        };

        // The reference draw stack: prep the visible entities, render each target with its source
        // (Main is camera-transformed; HUD is screen-space), then composite the layers to the backbuffer.
        DrawSystem = new SequentialSystem<GameState>(
            new SpritePrepSystem(_world, graphicsDevice, pixelPerfectRendering: false),
            new TextPrepSystem(_world, pixelPerfectRendering: false),
            new MasterRenderSystem(spriteBatch, graphicsDevice, _world, RenderTargetID.Main, _mainTarget, _camera),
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
        var vw = _viewportManager.VirtualWidth;
        var vh = _viewportManager.VirtualHeight;

        // Center the camera on the world origin so the Main-target sprite (placed near 0,0) is framed.
        _camera.Position = Vector2.Zero;

        // A 1x1 white pixel, tinted per-entity — no texture asset needed for solid quads.
        _pixel = new Texture2D(_graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        // World-space sprite on the Main target (rendered through the camera).
        var quad = _world.CreateEntity();
        quad.Set(new EntityInfoComponent("PlaygroundQuad"));
        quad.Set(new TransformComponent(new Vector2(-100, -100)));
        quad.Set(new SpriteInfoComponent
        {
            SpriteSheet = _pixel,
            Source = new Rectangle(0, 0, 1, 1),
            Size = new Vector2(200, 200),
            Color = new Color(90, 140, 220),
            Target = RenderTargetID.Main,
            LayerDepth = 0.5f,
        });
        quad.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        quad.Set<VisibleComponent>();

        // Screen-space label on the HUD target — loaded from built content (the pipeline proof).
        var font = content.Load<BitmapFont>(FontKey);
        Logger.Info($"Playground: bitmap font '{FontKey}' loaded (lineHeight={font.LineHeight}). Content pipeline OK.");

        var label = _world.CreateEntity();
        label.Set(new EntityInfoComponent("PlaygroundLabel"));
        label.Set(new TransformComponent(new Vector2(40, 40)));
        label.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = 0.9f,
            TextContent = "Gmtk2026 — MonoDreams stack ready",
            Font = font,
            Color = Color.White,
            Scale = 0.5f,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        label.Set<VisibleComponent>();

        Logger.Info($"Playground loaded: 1 world sprite + 1 HUD label in a {vw}x{vh} virtual viewport.");
    }

    private void Tick(GameState state)
    {
        if (_loggedFirstTick) return;
        _loggedFirstTick = true;
        Logger.Info($"Playground: first update tick at t={state.TotalTime:0.000}s; render pipeline live.");
    }

    public void Dispose()
    {
        UpdateSystem.Dispose();
        DrawSystem.Dispose();
        _mainTarget.Dispose();
        _hudTarget.Dispose();
        _pixel?.Dispose();
        _world.Dispose();
        GC.SuppressFinalize(this);
    }
}
