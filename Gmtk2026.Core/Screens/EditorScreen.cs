using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;
using MonoDreams.Component;
using MonoDreams.Component.Cursor;
using MonoDreams.Component.Draw;
using MonoDreams.Draw;
using MonoDreams.LevelEditor.Composition;
using MonoDreams.Platform;
using MonoDreams.Renderer;
using MonoDreams.Screen;
using MonoDreams.State;
using MonoDreams.System;
using MonoDreams.System.Cursor;
using MonoDreams.System.Debug;
using MonoDreams.System.Draw;
using Gmtk2026.Gameplay;

namespace Gmtk2026.Screens;

/// <summary>
/// The in-game level editor screen: the full MonoDreams <see cref="EditorOverlay"/> (toolbar, transform
/// gizmo, selection, undo/redo, inspector, systems panel, context menu, viewport tabs, status bar,
/// native <c>.mdscene</c> save/load) composed over a small demo scene. Reached only under the editor
/// run flag (<c>MONODREAMS_EDITOR=1</c>), which <see cref="GameRoot"/> boots into <see cref="RunMode.Edit"/>.
///
/// <para>The overlay is woven through two retained <see cref="EditorPipelineRegistrar"/>s (update + draw)
/// in the reference order (see <c>MonoDreams.Examples.Core/Screens/LevelSelectionScreen.cs</c>). This
/// screen has no game-logic systems, so nothing needs <c>GatedSystem(Freeze)</c> yet — add gameplay
/// systems wrapped in <c>GatedSystem(child, EditTimeBehavior.Freeze)</c> as prototypes grow.</para>
/// </summary>
public sealed class EditorScreen : IGameScreen
{
    /// <summary>The scene id this screen edits/saves (Save targets &lt;levelsDir&gt;/proto.mdscene
    /// when a project root is resolved) — the SAME scene <see cref="GameplayScreen"/> boots, so the
    /// editor authors the level the game plays.</summary>
    public const string SceneId = GameplayScreen.SceneId;

    private readonly Game _game;
    private readonly GraphicsDevice _graphicsDevice;
    private readonly ContentManager _content;
    private readonly Camera _camera;
    private readonly ViewportManager _viewportManager;
    private readonly SpriteBatch _spriteBatch;
    private readonly EditorSession _session;
    private readonly EditorProjectContext? _projectContext;
    private readonly World _world;
    private readonly Dictionary<RenderTargetID, RenderTarget2D> _renderTargets;
    private readonly DrawLayerMap _layers;

    private readonly EditorPipelineRegistrar _updatePipeline = new();
    private readonly EditorPipelineRegistrar _drawPipeline = new();
    private EditorOverlay _editor = null!;

    /// <summary>Depth bands for this screen (first = front). Used by the Y-sort + selection picking.</summary>
    public enum DrawLayer
    {
        Cursor,
        Sprites,
        Background,
    }

    public EditorScreen(Game game, GraphicsDevice graphicsDevice, ContentManager content, Camera camera,
        ViewportManager viewportManager, SpriteBatch spriteBatch,
        EditorSession session, EditorProjectContext? projectContext)
    {
        _game = game;
        _graphicsDevice = graphicsDevice;
        _content = content;
        _camera = camera;
        _viewportManager = viewportManager;
        _spriteBatch = spriteBatch;
        _session = session;
        _projectContext = projectContext;

        _renderTargets = new Dictionary<RenderTargetID, RenderTarget2D>
        {
            { RenderTargetID.Main, new RenderTarget2D(graphicsDevice, viewportManager.VirtualWidth, viewportManager.VirtualHeight) },
            { RenderTargetID.UI, new RenderTarget2D(graphicsDevice, viewportManager.VirtualWidth, viewportManager.VirtualHeight) },
            { RenderTargetID.HUD, new RenderTarget2D(graphicsDevice, viewportManager.VirtualWidth, viewportManager.VirtualHeight) },
        };

        camera.Position = Vector2.Zero;
        _layers = DrawLayerMap.FromEnum<DrawLayer>();
        _world = new World();

        UpdateSystem = CreateUpdateSystem();
        DrawSystem = CreateDrawSystem();

        // Bind the retained pipelines onto the overlay — the seam the systems panel enumerates/toggles.
        _editor.BindPipelines(_updatePipeline, _drawPipeline);
        EditorOverlay.LogComposition(nameof(EditorScreen), _updatePipeline, _drawPipeline);
    }

    public ISystem<GameState> UpdateSystem { get; }
    public ISystem<GameState> DrawSystem { get; }
    public World World => _world;

    private static string DebugDir() =>
        PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_DEBUG_DIR")
        ?? PlatformServices.Current.CombinePath(PlatformServices.Current.BaseDirectory, "debug");

    private SequentialSystem<GameState> CreateUpdateSystem()
    {
        var cursorInputSystem = new CursorInputSystem(_world, _viewportManager);

        // The universal editor overlay, built over THIS screen's world/camera/layers — the Demos-host
        // recipe (MonoDreams.Demos/DemoEditor.cs): PPMondwest chrome font (the font the chrome metrics
        // are designed around), the engine's DefaultEditorKeys as the key surface, and the resolved
        // project context so Save / the Scenes panel / the palette have a root.
        var chromeFont = _content.Load<BitmapFont>("Fonts/PPMondwest-Regular-fnt");
        var keys = new DefaultEditorKeys();
        _editor = new EditorOverlay(
            _world, _camera, _layers, _content, chromeFont, _graphicsDevice, _spriteBatch, _viewportManager,
            keys.Bindings,
            DebugDir(),
            requestExit: _game.Exit,
            setOsCursorVisible: visible => _game.IsMouseVisible = visible,
            provideCursorPipeline: false, // this screen wires its own cursor pipeline below
            sceneId: SceneId,
            projectContext: _projectContext,
            session: _session);
        // Modal capture (keyboard half): while a Save/Load dialog, context menu, G/S/R modal, or the
        // Inspector owns the keys, the editor keyboard stands down.
        keys.ShouldSuppressInput = () =>
            _editor.Dialog.IsOpen || _editor.Menu.IsOpen || _editor.Modal.IsActive || _editor.InspectorOwnsKeyboard;
        // The game's scene-authored components (handles, thorns, spawn, goal) must round-trip through
        // the editor's serializer — registration before the first scene load, which happens in Load().
        _editor.Registry.RegisterGameComponents();
        if (_editor.HasEditorOpPlan) cursorInputSystem.SkipHardwareRead = true;

        var hierarchySystem = new HierarchySystem(_world);
        var cursorLateUpdateSystem = new CursorPositionSystem(_world, _camera, _viewportManager);

        var p = _updatePipeline;
        p.Add("input", cursorInputSystem, EditTimeBehavior.RunNormally);

        // The default editor keyboard surface (tool-contextual keys), then the editor input owners
        // (modal keyboard/mouse), in the reference order.
        p.Add("editor.keys", keys, EditTimeBehavior.RunNormally);
        p.Add("editor.sceneReader", _editor.SceneReader, EditTimeBehavior.RunNormally);
        p.Add("editor.dialog", _editor.Dialog, EditTimeBehavior.RunNormally);
        p.Add("editor.contextMenu", _editor.Menu, EditTimeBehavior.RunNormally);
        p.Add("editor.shortcuts", _editor.Shortcuts, EditTimeBehavior.RunNormally);
        p.Add("editor.modal", _editor.Modal, EditTimeBehavior.RunNormally);

        // Delete/undo/redo, then the gizmo — BEFORE HierarchySystem so a transform edit propagates to
        // world space the same frame; the proxy sync follows so proxies re-derive from this frame's write.
        p.Add("editor.commands", _editor.EditorCommands, EditTimeBehavior.RunNormally);
        p.Add("editor.gizmo", _editor.Gizmo, EditTimeBehavior.RunNormally);
        p.Add("editor.proxySync", _editor.ProxySync, EditTimeBehavior.RunNormally);

        p.Add("hierarchy", hierarchySystem, EditTimeBehavior.RunNormally);

        p.AddGroup("editor.toolbar", EditTimeBehavior.RunNormally, g =>
        {
            g.Add("meshPrep", _editor.ToolbarMeshPrep);
            g.Add("clicks", _editor.ToolbarClicks);
            g.Add("tooltip", _editor.Tooltip);
            g.Add("viewportTabs", _editor.ViewportTabs);
        });
        p.Add("editor.systemsPanel", _editor.SystemsPanel, EditTimeBehavior.RunNormally);
        p.Add("editor.inspector", _editor.Inspector, EditTimeBehavior.RunNormally);
        p.Add("editor.cameraNav", _editor.CameraNav, EditTimeBehavior.RunNormally);
        if (_editor.Palette != null)
            p.Add("editor.palette", _editor.Palette, EditTimeBehavior.RunNormally);

        p.Add("cursorPosition", cursorLateUpdateSystem, EditTimeBehavior.RunNormally);
        p.Add("cursorDrawPrep", new CursorDrawPrepSystem(_world), EditTimeBehavior.RunNormally);

        p.Add("editor.shell", _editor.Shell, EditTimeBehavior.RunNormally);
        p.Add("editor.statusBar", _editor.StatusBar, EditTimeBehavior.RunNormally);
        if (_editor.EditorOpDriver != null)
            p.Add("editor.opDriver", _editor.EditorOpDriver, EditTimeBehavior.RunNormally);

        return p.Build();
    }

    private SequentialSystem<GameState> CreateDrawSystem()
    {
        var mainPass = new MasterRenderSystem(_spriteBatch, _graphicsDevice, _world,
            RenderTargetID.Main, _renderTargets[RenderTargetID.Main], _camera);
        var uiPass = new MasterRenderSystem(_spriteBatch, _graphicsDevice, _world,
            RenderTargetID.UI, _renderTargets[RenderTargetID.UI]);
        var hudPass = new MasterRenderSystem(_spriteBatch, _graphicsDevice, _world,
            RenderTargetID.HUD, _renderTargets[RenderTargetID.HUD]);

        var renderLayers = new List<RenderLayer>
        {
            RenderLayer.Main(_renderTargets[RenderTargetID.Main]),
            RenderLayer.UI(_renderTargets[RenderTargetID.UI]),
            RenderLayer.HUD(_renderTargets[RenderTargetID.HUD]),
            _editor.ChromeLayer,
        };
        var finalDraw = new FinalDrawSystem(_spriteBatch, _graphicsDevice, _viewportManager, renderLayers);

        var wantsScreenshot = PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_SCREENSHOT") == "1";
        var screenshotSystem = new ScreenshotCaptureSystem(_graphicsDevice, captureIntervalSeconds: 0.5f, DebugDir())
        {
            IsEnabled = wantsScreenshot
        };

        var p = _drawPipeline;
        p.AddGroup("drawPrep", EditTimeBehavior.RunNormally, g =>
        {
            g.Add("culling", new CullingSystem(_world, _camera));
            g.Add("spritePrep", new SpritePrepSystem(_world, _graphicsDevice, pixelPerfectRendering: false));
            g.Add("ySort", new YSortSystem(_world, _camera, _layers));
            g.Add("textPrep", new TextPrepSystem(_world, pixelPerfectRendering: false));
        });
        p.Add("editor.selection", _editor.Selection, EditTimeBehavior.RunNormally);
        p.Add("editor.overlayPrep", _editor.OverlayPrep, EditTimeBehavior.RunNormally);
        p.Add("renderMain", mainPass, EditTimeBehavior.RunNormally);
        p.Add("renderUI", uiPass, EditTimeBehavior.RunNormally);
        p.Add("renderHUD", hudPass, EditTimeBehavior.RunNormally);
        p.Add("editor.renderChrome", _editor.ChromeRender, EditTimeBehavior.RunNormally);
        p.Add("finalDraw", finalDraw, EditTimeBehavior.RunNormally);
        p.Add("screenshots", screenshotSystem, EditTimeBehavior.RunNormally);

        return p.Build();
    }

    public void Load(ScreenController screenController, ContentManager content)
    {
        // Cursor pipeline entity (systems are woven above).
        var cursorTextures = new Dictionary<CursorType, Texture2D>
        {
            [CursorType.Default] = content.Load<Texture2D>("Mouse sprites/Triangle Mouse icon 1"),
            [CursorType.Pointer] = content.Load<Texture2D>("Mouse sprites/Triangle Mouse icon 2"),
            [CursorType.Hand] = content.Load<Texture2D>("Mouse sprites/Catpaw Mouse icon"),
        };
        MonoDreams.Cursor.Cursor.Create(_world, cursorTextures, RenderTargetID.HUD);

        // The common Load-time editor wiring (mirrors DemoEditor.BindScene): name the active tab from
        // the bound scene id; register the scene-content reload Restart re-runs; publish the optional
        // bound-scene load now (a saved playground.mdscene comes up under the code-built demo scene)
        // unless a tab activation restores a snapshot instead; bind the Scenes catalog + switch hand-off.
        _editor.SetSceneId(SceneId);
        _editor.Transport.RebuildCodeContent = CreateDemoScene;
        _editor.Transport.ReloadSceneContent = () =>
            NativeLevelLoader.TryPublishSceneLoad(_world, content.RootDirectory, SceneId, _projectContext);
        CreateDemoScene();
        if (!_editor.RestorePendingActivation(screenController.State))
            NativeLevelLoader.TryPublishSceneLoad(_world, content.RootDirectory, SceneId, _projectContext);
        _editor.BindSceneCatalog(GameRoot.Screen.Editor,
            () => screenController.RegisteredScreens,
            entry => screenController.LoadScreen(entry.ScreenName));

        Logger.Info($"EditorScreen loaded: full editor overlay composed over a demo scene (id '{SceneId}'). " +
                    $"Project root: {(_projectContext is { Resolved: true } ? _projectContext.ProjectRoot : "(unresolved — Save disabled)")}.");
    }

    /// <summary>The screen's code-built content — none. The proto level is pure scene content
    /// (loaded from <c>Content/Levels/proto.mdscene</c>); the gameplay screen's player/HUD are
    /// deliberately not composed here yet (gameplay systems land in this screen gated with
    /// <c>GatedSystem(Freeze)</c> in a later pass — see docs/NEXT-STEPS.md).</summary>
    private void CreateDemoScene()
    {
    }

    public void Dispose()
    {
        UpdateSystem.Dispose();
        DrawSystem.Dispose();
        foreach (var rt in _renderTargets.Values) rt.Dispose();
        _world.Dispose();
        GC.SuppressFinalize(this);
    }
}
