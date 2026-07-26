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

    private readonly PauseGate _pause;
    private readonly EntitySet _grids;
    private readonly EntitySet _enemies;
    private readonly EntitySet _chests;
    private readonly EntitySet _goals;
    private readonly EntitySet _players;

    private readonly Entity _terrain;
    private readonly Entity _markers;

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

    public MapViewSystem(World world, PauseGate pause, WorldMapData map)
    {
        _pause = pause;
        _map = map;
        _grids = world.GetEntities().With<TileGridComponent>().With<TransformComponent>().AsSet();
        _enemies = world.GetEntities().With<EnemyComponent>().With<TransformComponent>().AsSet();
        _chests = world.GetEntities().With<ChestComponent>().With<TransformComponent>().AsSet();
        _goals = world.GetEntities().With<GoalComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities().With<PlayerStateComponent>().With<TransformComponent>().AsSet();

        _terrain = MeshEntity(world, "MapTerrain", MenuOverlaySystem.PageDepth);
        _markers = MeshEntity(world, "MapMarkers", MenuOverlaySystem.PageDepth + 0.005f);

        // NO LEGEND. The dots explain themselves once they are the only things on a quiet map — a gold
        // dot on a chest and a blinking dot where you are stopped needing a caption, and the caption was
        // costing a line of the panel plus a font dependency this system no longer has.
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        var visible = _pause.MenuOpen && _pause.Tab == MenuTab.Map;
        if (!visible)
        {
            Hide(_terrain);
            Hide(_markers);
            _markersBuilt = false;
            return;
        }

        EnsureTerrain();
        if (_terrainVertices == null) return;   // no grid in the world — nothing to map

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

        var stamp = _map.Width * 397 ^ _map.Height ^ _map.Blocks.Length;
        if (stamp == _builtForWorld && _terrainVertices != null) return;
        _builtForWorld = stamp;
        BuildTerrain();
    }

    private void BuildTerrain()
    {
        var bw = _map.Width;
        var bh = _map.Height;

        // Fit the whole world into the panel body, uniformly so the layout is not distorted, then centre
        // what is left over.
        var bodyW = MenuOverlaySystem.BodyRight - MenuOverlaySystem.BodyLeft;
        var bodyH = MenuOverlaySystem.BodyBottom - MenuOverlaySystem.BodyTop;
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
            AddMarker(vertices, indices, chest, Palette.MapChest, MapMarkers.Chest);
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

        _markerVertices = vertices.Count > 0 ? vertices.ToArray() : null;
        _markerIndices = indices.Count > 0 ? indices.ToArray() : null;
    }

    /// <summary>Recolours the player's four vertices between white and the witch's own hat blue. Reads
    /// TotalTime, which keeps advancing while the world is frozen — the pause gates gameplay systems, not
    /// the clock the engine hands every system.</summary>
    private void BlinkPlayer(float time)
    {
        if (_playerVertexStart < 0 || _markerVertices == null) return;
        var on = (int)(time * PlayerBlinkRate) % 2 == 0;
        var color = on ? Palette.MapPlayer : Palette.MapPlayerBlink;
        for (var i = _playerVertexStart; i < _playerVertexStart + 4 && i < _markerVertices.Length; i++)
            _markerVertices[i].Color = color;
    }

    private void AddMarker(List<VertexPositionColor> vertices, List<int> indices, Entity entity,
        Color color, int size)
    {
        if (vertices.Count + 4 > MaxVertices) return;
        var map = ToMap(entity.Get<TransformComponent>().WorldPosition);
        var half = size * 0.5f;
        AddQuad(vertices, indices,
            MathF.Round(map.X - half), MathF.Round(map.Y - half),
            MathF.Round(map.X + half), MathF.Round(map.Y + half), color);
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
    }
}
