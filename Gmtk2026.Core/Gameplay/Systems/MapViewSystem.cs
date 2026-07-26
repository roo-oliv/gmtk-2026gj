using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Level;
using MonoDreams.Draw;
using MonoDreams.State;
using MonoGame.Extended.BitmapFonts;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The menu's MAP page: the whole world as flat coloured rectangles, with a dot for every enemy, every
/// chest, the exit, and the player.
///
/// <para><b>The terrain comes from the TILE GRID, not from the generator.</b> The grid is what actually
/// exists in the world, so the map is right for a generated run AND for a hand-authored scene, and it
/// needs no new plumbing from <c>WorldGenerator</c> — nothing to keep in sync when generation changes.
/// Each cell is drawn in its <c>TilePaintValue.Color</c>, which means BIOME COLOUR IS FREE: every biome
/// band carries its own rock flavour (dirt / moss / stone / dark / snow / copper), so colouring by value
/// colours by biome without the map knowing what a biome is.</para>
///
/// <para><b>Two reductions keep it drawable.</b> The world is ~113k painted cells and a quad per cell
/// would be ~450k vertices — but a mesh here must stay under 65536 vertices, because past that
/// <c>DrawComponent.Get16BitIndices</c> falls back to 32-bit indices, which the Reach profile the web
/// build runs on REJECTS. So: cells are downsampled 2:1 by majority vote in <c>WorldMapData</c> (a
/// majority rather than "any solid" so walls and corridors shrink symmetrically instead of the rock
/// eating the gaps), and each row of blocks is then run-length merged into one quad per run of equal
/// value. That is ~2.5k quads for a full world, an order of magnitude inside the ceiling.</para>
///
/// <para><b>Geometry is baked at absolute HUD pixels</b> and the entities carry neither
/// <c>TransformComponent</c> nor <c>VisibleComponent</c> — the repo's chrome rule for overlay meshes
/// (see <c>MenuOverlaySystem.Quad</c>). The fit-to-panel scale is therefore applied at BUILD time, not
/// by a transform.</para>
///
/// <para><b>Nothing is rebuilt per frame.</b> The terrain mesh is built the first time the map is opened
/// and reused until the grid instance changes (a new run replaces it wholesale). The markers rebuild
/// once each time the page becomes visible, which is exactly often enough: the world is FROZEN while the
/// menu is up, so nothing can move behind the map you are reading. Hiding is done by dropping the vertex
/// array — <c>MasterRenderSystem</c> skips a mesh whose data is invalid — rather than by recolouring
/// thousands of vertices to transparent.</para>
///
/// <para><b>The legend is a picture of the map, not a description of it.</b> Each entry's swatch is the
/// SAME quad the map draws for that thing — same <c>Palette</c> colour, same <see cref="MapMarkers"/>
/// size, and the YOU swatch blinks on the player dot's own phase — because a legend drawn at a
/// convenient uniform size teaches the wrong thing: the whole reason enemies are 2px and chests 5px is
/// that a chest matters more, and a key that flattens them tells you those specks are something else.
/// The swatches therefore ride in the MARKER mesh rather than one of their own, so they are built by the
/// same code, from the same constants, and cannot drift from the dots they explain.</para>
/// </summary>
public sealed class MapViewSystem : ISystem<GameState>
{
    /// <summary>Hard vertex ceiling per mesh: a 16-bit index addresses 65536 vertices, and only 16-bit
    /// indices render on the Reach profile (the web build). Exceeding it does not fall over on desktop —
    /// it silently stops drawing in a browser, which is worse, so the build refuses to cross it.</summary>
    private const int MaxVertices = 65536;

    // Marker sizes come from MapMarkers, shared with the minimap so the two views cannot disagree about
    // how important a chest is.

    /// <summary>The player dot alternates white / hat-blue at this rate (Hz). With enemies down to single
    /// pixels the player would otherwise be just another dot; a blink is the one cue that survives being
    /// small, and it costs a colour swap rather than any extra geometry.</summary>
    private const float PlayerBlinkRate = 2.6f;

    /// <summary>The legend's row along the BOTTOM of the panel body, and the gap between it and the map.
    /// The map is fitted into the body MINUS both, so overlap is impossible by construction rather than by
    /// a margin that happens to be big enough for today's world — and it costs nothing here, because a
    /// 440x~190-block world is width-limited in this panel and was already leaving that band empty.</summary>
    private const int LegendRowHeight = 22;
    private const int LegendGap = 12;
    private const int LegendCentreY = MenuOverlaySystem.BodyBottom - LegendRowHeight / 2;
    private const int MapBottom = MenuOverlaySystem.BodyBottom - LegendRowHeight - LegendGap;

    /// <summary>A fixed cell every swatch is centred in, so a 2px enemy speck and a 7px exit dot still
    /// leave their labels on one baseline — the swatches differ in size on purpose, the LAYOUT must not.
    /// Then the gap to the label, and the gap between entries (wide enough that a swatch reads as
    /// belonging to the word on its right, never to the one on its left).</summary>
    private const int SwatchCell = 12;
    private const int SwatchGap = 8;
    private const int EntryGap = 38;

    /// <summary>Over the marker mesh, under the tab strip (0.992) — and far above the gameplay HUD's 0.96,
    /// which is the floor everything in the menu has to clear or the coin counter paints through it.</summary>
    private const float LegendTextDepth = MenuOverlaySystem.PageDepth + 0.006f;

    /// <summary>What the map draws, in the order the eye should meet it: the two things worth walking to,
    /// then the thing to avoid, then yourself. Colour and size are READ from the same constants the markers
    /// use — never restated — so a change to either shows up in both places at once.</summary>
    private static readonly (string Label, Color Color, int Size)[] LegendEntries =
    [
        ("CHEST", Palette.MapChest, MapMarkers.Chest),
        ("NECROMANCER", Palette.MapExit, MapMarkers.Exit),
        ("ENEMY", Palette.MapEnemy, MapMarkers.Enemy),
        ("YOU", Palette.MapPlayer, MapMarkers.Player),
    ];

    private readonly World _world;
    private readonly PauseGate _pause;
    private readonly EntitySet _grids;
    private readonly EntitySet _enemies;
    private readonly EntitySet _chests;
    private readonly EntitySet _goals;
    private readonly EntitySet _players;
    private readonly EntitySet _texts;

    private readonly Entity _terrain;
    private readonly Entity _markers;

    // The legend: four POOLED label entities, created once with the row's measured layout and thereafter
    // only re-tinted (creating text per frame would churn the draw set for a caption that never changes),
    // plus the x of each swatch so BuildMarkers can put the quads back in the same places.
    private readonly BitmapFont? _font;
    private readonly Entity[] _labels = new Entity[LegendEntries.Length];
    private readonly float[] _swatchCentreX = new float[LegendEntries.Length];
    private bool _legendReady;
    private int _legendPlayerVertexStart = -1;

    // The built geometry, held so hiding can drop it from the DrawComponent and put it back unchanged.
    private VertexPositionColor[]? _terrainVertices;
    private int[]? _terrainIndices;
    private VertexPositionColor[]? _markerVertices;
    private int[]? _markerIndices;

    // The world -> map transform, fixed when the terrain is built so markers land on the terrain they
    // belong to. Everything here is in HUD pixels except _worldOrigin, which is world pixels.
    private readonly WorldMapData _map;
    private int _builtForWorld;
    private Vector2 _worldOrigin;
    private Vector2 _mapOrigin;
    private float _pxPerWorld;
    private bool _markersBuilt;
    private int _playerVertexStart = -1;

    public bool IsEnabled { get; set; } = true;

    public MapViewSystem(World world, PauseGate pause, WorldMapData map, BitmapFont? font = null)
    {
        _world = world;
        _pause = pause;
        _map = map;
        _font = font;
        _grids = world.GetEntities().With<TileGridComponent>().With<TransformComponent>().AsSet();
        _enemies = world.GetEntities().With<EnemyComponent>().With<TransformComponent>().AsSet();
        _chests = world.GetEntities().With<ChestComponent>().With<TransformComponent>().AsSet();
        // The objective dot is the NECROMANCER: the touchable exit is gone, and he stands on the cell
        // it used to occupy, so the map keeps pointing at the thing that ends the world.
        _goals = world.GetEntities().With<NecromancerComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities().With<PlayerStateComponent>().With<TransformComponent>().AsSet();
        _texts = world.GetEntities().With<DynamicTextComponent>().AsSet();

        _terrain = MeshEntity(world, "MapTerrain", MenuOverlaySystem.PageDepth);
        _markers = MeshEntity(world, "MapMarkers", MenuOverlaySystem.PageDepth + 0.005f);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        var visible = _pause.MenuOpen && _pause.Tab == MenuTab.Map;
        if (!visible)
        {
            Hide(_terrain);
            Hide(_markers);
            TintLabels(Color.Transparent);
            _markersBuilt = false;
            return;
        }

        EnsureTerrain();
        if (_terrainVertices == null) return;   // no grid in the world — nothing to map

        EnsureLegend();
        TintLabels(Palette.MenuText);

        if (!_markersBuilt)
        {
            BuildMarkers();
            _markersBuilt = true;
        }

        BlinkPlayer(state.TotalTime);
        Show(_terrain, _terrainVertices, _terrainIndices!);
        if (_markerVertices != null) Show(_markers, _markerVertices, _markerIndices!);
    }

    /// <summary>Rebuilds the terrain mesh when the shared reduction changes. The reduction itself lives
    /// in <see cref="WorldMapData"/> so the minimap reads the same blocks (see that class for why).</summary>
    private void EnsureTerrain()
    {
        _map.Refresh(_grids);
        if (!_map.Ready)
        {
            _terrainVertices = null;
            _terrainIndices = null;
            _builtForWorld = 0;
            return;
        }

        // Keyed on the reduction's VERSION, never on its dimensions: every generated world is the same
        // lattice size, so a hash of width/height/block-count is identical run after run and the mesh
        // cached for world 1 would be drawn for world 2 forever.
        if (_map.Version == _builtForWorld && _terrainVertices != null) return;
        _builtForWorld = _map.Version;
        BuildTerrain();
    }

    private void BuildTerrain()
    {
        var bw = _map.Width;
        var bh = _map.Height;

        // Fit the whole world into the panel body, uniformly so the layout is not distorted, then centre
        // what is left over.
        var bodyW = MenuOverlaySystem.BodyRight - MenuOverlaySystem.BodyLeft;
        var bodyH = MapBottom - MenuOverlaySystem.BodyTop;   // the legend's band is not the map's to use
        var scale = MathF.Min((float)bodyW / bw, (float)bodyH / bh);
        _mapOrigin = new Vector2(
            MenuOverlaySystem.BodyLeft + (bodyW - bw * scale) * 0.5f,
            MenuOverlaySystem.BodyTop + (bodyH - bh * scale) * 0.5f);
        _worldOrigin = _map.WorldOrigin;
        _pxPerWorld = scale / _map.WorldPerBlock;

        var vertices = new List<VertexPositionColor>(4096);
        var indices = new List<int>(6144);
        var truncated = false;

        for (var by = 0; by < bh && !truncated; by++)
        {
            var bx = 0;
            while (bx < bw)
            {
                var value = _map.At(bx, by);
                if (value == 0) { bx++; continue; }

                // Run-length merge: one quad per run of equal value along the row.
                var run = bx;
                while (run + 1 < bw && _map.At(run + 1, by) == value) run++;

                if (vertices.Count + 4 > MaxVertices) { truncated = true; break; }

                // Round on the SHARED boundary, so neighbouring quads meet exactly and the map has no
                // hairline seams — the same reason terrain colliders are merged, one dimension down.
                var left = MathF.Round(_mapOrigin.X + bx * scale);
                var right = MathF.Round(_mapOrigin.X + (run + 1) * scale);
                var top = MathF.Round(_mapOrigin.Y + by * scale);
                var bottom = MathF.Round(_mapOrigin.Y + (by + 1) * scale);
                if (right <= left) right = left + 1;
                if (bottom <= top) bottom = top + 1;

                AddQuad(vertices, indices, left, top, right, bottom, _map.Colors[value]);
                bx = run + 1;
            }
        }

        if (truncated)
            Logger.Warning($"[map] terrain mesh hit the {MaxVertices}-vertex ceiling and was cut short — " +
                        "the map is incomplete; raise Downsample or split the mesh across entities.");

        _terrainVertices = vertices.ToArray();
        _terrainIndices = indices.ToArray();
        Logger.Debug($"[map] full-map mesh: {indices.Count / 6} quad(s), {vertices.Count} vertices, " +
                     $"{scale:0.00}px per block.");
    }

    private void BuildMarkers()
    {
        var vertices = new List<VertexPositionColor>(512);
        var indices = new List<int>(768);

        // Order matters only for overlap: the player is drawn last so it is never hidden under a dot
        // for something standing on top of it.
        foreach (var chest in _chests.GetEntities())
        {
            // An emptied chest is not a destination. Tested HERE rather than in the set's predicate:
            // ChestSystem flips Opened through the component instance, and DefaultEcs only re-evaluates a
            // With(predicate) on Set — the set would keep handing back a chest that is already spent.
            // Same test, same reason, as MiniMapSystem, so the two maps cannot disagree.
            if (chest.Get<ChestComponent>().Opened) continue;
            AddMarker(vertices, indices, chest, Palette.MapChest, MapMarkers.Chest);
        }
        foreach (var goal in _goals.GetEntities())
            AddMarker(vertices, indices, goal, Palette.MapExit, MapMarkers.Exit);
        foreach (var enemy in _enemies.GetEntities())
            AddMarker(vertices, indices, enemy, Palette.MapEnemy, MapMarkers.Enemy);
        // The player goes LAST and its vertex range is remembered: the blink then recolours four known
        // vertices per frame instead of rebuilding the whole marker mesh for one dot.
        _playerVertexStart = -1;
        foreach (var player in _players.GetEntities())
        {
            _playerVertexStart = vertices.Count;
            AddMarker(vertices, indices, player, Palette.MapPlayer, MapMarkers.Player);
        }

        AddLegendSwatches(vertices, indices);

        _markerVertices = vertices.Count > 0 ? vertices.ToArray() : null;
        _markerIndices = indices.Count > 0 ? indices.ToArray() : null;
    }

    /// <summary>
    /// The legend's swatches, appended to the marker mesh so they are the same four vertices in the same
    /// colours as the dots they stand for — a legend that built its own quads from its own numbers would be
    /// a second definition of what a chest looks like, and the two would part company on the first tweak.
    /// </summary>
    private void AddLegendSwatches(List<VertexPositionColor> vertices, List<int> indices)
    {
        _legendPlayerVertexStart = -1;
        if (!_legendReady) return;

        for (var i = 0; i < LegendEntries.Length; i++)
        {
            var (_, color, size) = LegendEntries[i];
            // The player's swatch is remembered like the map's own dot: the blink recolours both, or the key
            // would show a steady white square beside a dot that is white only half the time.
            if (color == Palette.MapPlayer) _legendPlayerVertexStart = vertices.Count;
            AddDot(vertices, indices, new Vector2(_swatchCentreX[i], LegendCentreY), color, size);
        }
    }

    /// <summary>
    /// Lays the legend out and creates its labels, ONCE. Not in the constructor: the row is centred off
    /// MEASURED widths (PixelOperator8 is proportional — counting characters drifts the row off centre the
    /// moment a word changes), and the font may have to be borrowed from entities the shell has created by
    /// the time the page is first opened.
    /// </summary>
    private void EnsureLegend()
    {
        if (_legendReady) return;
        var font = ResolveFont();
        if (font == null) return;   // no face, no labels — the map is exactly what it was before

        const float scale = MenuOverlaySystem.BodyTextScale;
        var widths = new float[LegendEntries.Length];
        float total = EntryGap * (LegendEntries.Length - 1);
        for (var i = 0; i < LegendEntries.Length; i++)
        {
            widths[i] = font.MeasureString(LegendEntries[i].Label).Width * scale;
            total += SwatchCell + SwatchGap + widths[i];
        }

        // Centred under a map that is itself centred, so the two share one axis rather than each having
        // their own.
        var x = MenuOverlaySystem.BodyLeft
                + (MenuOverlaySystem.BodyRight - MenuOverlaySystem.BodyLeft - total) * 0.5f;
        var top = MathF.Round(LegendCentreY - font.LineHeight * scale * 0.5f);

        for (var i = 0; i < LegendEntries.Length; i++)
        {
            _swatchCentreX[i] = MathF.Round(x + SwatchCell * 0.5f);
            _labels[i] = Text(_world, new Vector2(MathF.Round(x + SwatchCell + SwatchGap), top),
                LegendEntries[i].Label, scale, font);
            x += SwatchCell + SwatchGap + widths[i] + EntryGap;
        }

        _legendReady = true;
        _markersBuilt = false;   // whatever was built a moment ago has no swatches in it
    }

    /// <summary>
    /// The face the labels are drawn in: the one handed to the constructor, or — since the screen builds
    /// this system without one — the one the menu shell is already drawing its own chrome with. Borrowing
    /// beats loading a second copy, and it guarantees the legend can never be a different type from the tab
    /// strip above it. Resolved lazily, because those entities do not exist when this system is built.
    /// </summary>
    private BitmapFont? ResolveFont()
    {
        if (_font != null) return _font;

        BitmapFont? fallback = null;
        foreach (var entity in _texts.GetEntities())
        {
            var text = entity.Get<DynamicTextComponent>();
            if (text.Font == null || text.Target != RenderTargetID.HUD) continue;
            // EntityInfoComponent's single-argument form sets Type, not Name — the shell's text is
            // "MenuTabLabel", "MenuControls" and so on.
            if (entity.Has<EntityInfoComponent>() &&
                entity.Get<EntityInfoComponent>().Type.StartsWith("Menu", StringComparison.Ordinal))
                return text.Font;
            fallback ??= text.Font;
        }
        return fallback;
    }

    /// <summary>Showing and hiding the labels is a colour, exactly as it is for every other menu text: the
    /// entities live for the run and go transparent when the page is not up.</summary>
    private void TintLabels(Color color)
    {
        if (!_legendReady) return;
        foreach (var label in _labels)
        {
            ref var text = ref label.Get<DynamicTextComponent>();
            text.Color = color;
        }
    }

    /// <summary>Recolours the player's four vertices between white and the witch's own hat blue. Reads
    /// TotalTime, which keeps advancing while the world is frozen — the pause gates gameplay systems, not
    /// the clock the engine hands every system.</summary>
    private void BlinkPlayer(float time)
    {
        if (_markerVertices == null) return;
        var on = (int)(time * PlayerBlinkRate) % 2 == 0;
        var color = on ? Palette.MapPlayer : Palette.MapPlayerBlink;
        Recolor(_playerVertexStart, color);
        Recolor(_legendPlayerVertexStart, color);
    }

    private void Recolor(int start, Color color)
    {
        if (start < 0 || _markerVertices == null) return;
        for (var i = start; i < start + 4 && i < _markerVertices.Length; i++)
            _markerVertices[i].Color = color;
    }

    private void AddMarker(List<VertexPositionColor> vertices, List<int> indices, Entity entity,
        Color color, int size)
    {
        if (vertices.Count + 4 > MaxVertices) return;
        AddDot(vertices, indices, ToMap(entity.Get<TransformComponent>().WorldPosition), color, size);
    }

    /// <summary>
    /// One dot, EXACTLY <paramref name="size"/> pixels square. The corner is snapped and the far edge
    /// derived from it, never snapped independently: rounding both ends of a centre ± half-size makes the
    /// size depend on where the dot landed — .NET rounds .5 to EVEN, so a 7px exit dot came out 6px on an
    /// odd centre and 8px on an even one. The legend is drawn with this too, which is what lets it promise
    /// that its swatch is the same dot rather than something the same colour.
    /// </summary>
    private static void AddDot(List<VertexPositionColor> vertices, List<int> indices, Vector2 centre,
        Color color, int size)
    {
        var left = MathF.Round(centre.X - size * 0.5f);
        var top = MathF.Round(centre.Y - size * 0.5f);
        AddQuad(vertices, indices, left, top, left + size, top + size, color);
    }

    /// <summary>World pixels to map pixels, using the transform fixed when the terrain was built.</summary>
    private Vector2 ToMap(Vector2 world) => _mapOrigin + (world - _worldOrigin) * _pxPerWorld;

    private static void AddQuad(List<VertexPositionColor> vertices, List<int> indices,
        float left, float top, float right, float bottom, Color color)
    {
        var start = vertices.Count;
        vertices.Add(new VertexPositionColor(new Vector3(left, top, 0), color));
        vertices.Add(new VertexPositionColor(new Vector3(right, top, 0), color));
        vertices.Add(new VertexPositionColor(new Vector3(right, bottom, 0), color));
        vertices.Add(new VertexPositionColor(new Vector3(left, bottom, 0), color));
        indices.Add(start);
        indices.Add(start + 1);
        indices.Add(start + 2);
        indices.Add(start);
        indices.Add(start + 2);
        indices.Add(start + 3);
    }

    /// <summary>See <c>MenuOverlaySystem.Quad</c> for why there is no transform and no visible tag.</summary>
    private static Entity MeshEntity(World world, string name, float depth)
    {
        var entity = world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        entity.Set(new DrawComponent
        {
            Type = DrawElementType.Mesh,
            Target = RenderTargetID.HUD,
            LayerDepth = depth,
            PrimitiveType = PrimitiveType.TriangleList,
        });
        return entity;
    }

    /// <summary>A legend label. Text is the one thing that cannot join a mesh, so each is its own entity —
    /// and unlike the chrome quads around it, text DOES need a transform (that is where
    /// <c>TextPrepSystem</c> reads its position) and a <c>VisibleComponent</c> (the render pass filters on
    /// it, and nothing else will add it here).</summary>
    private static Entity Text(World world, Vector2 position, string content, float scale, BitmapFont font)
    {
        var entity = world.CreateEntity();
        entity.Set(new EntityInfoComponent("MapLegendLabel"));
        entity.Set(new TransformComponent(position));
        entity.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = LegendTextDepth,
            TextContent = content,
            Font = font,
            Color = Color.Transparent,   // shown by the first Update that finds the page open
            Scale = scale,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        entity.Set<VisibleComponent>();
        return entity;
    }

    /// <summary>Hiding drops the geometry: <c>MasterRenderSystem</c> skips a mesh whose data is not
    /// valid, which costs one reference write instead of recolouring every vertex.</summary>
    private static void Hide(Entity entity)
    {
        ref var draw = ref entity.Get<DrawComponent>();
        draw.Vertices = null;
        draw.Indices = null;
    }

    private static void Show(Entity entity, VertexPositionColor[] vertices, int[] indices)
    {
        ref var draw = ref entity.Get<DrawComponent>();
        draw.Vertices = vertices;
        draw.Indices = indices;
    }

    public void Dispose()
    {
        _grids.Dispose();
        _enemies.Dispose();
        _chests.Dispose();
        _goals.Dispose();
        _players.Dispose();
        _texts.Dispose();
    }
}
