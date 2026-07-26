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
/// The always-on minimap: a CROP of the same reduced world the menu's map page draws
/// (<see cref="WorldMapData"/>), centred on the player and scrolling with them, with the player a plain
/// black dot in the middle — on a pale ring, because on the dark backdrop the dot alone would vanish into
/// every unpainted room (see <c>Palette.MiniMapPlayerRing</c>).
///
/// <para><b>No blink here, unlike the full map.</b> The full map has to solve "where am I among 300 enemy
/// pixels", which is what its blinking dot is for. On the minimap the player is always dead centre by
/// construction, so a blink would be a flicker at the edge of vision solving a problem that does not
/// exist.</para>
///
/// <para><b>It shows what the full map shows</b> — enemies, chests and the exit — on the same dark
/// backdrop, so the two views read as one map at two zooms rather than as two widgets that disagree. The
/// markers use the map's own sizes and colours, from <c>MapMarkers</c>, for the same reason.</para>
///
/// <para><b>Markers rebuild every frame; terrain does not.</b> Enemies move, so their dots cannot be
/// cached on block crossings the way the crop is — but only the ones inside the crop are built, so this is
/// a handful of quads rather than the world's ~300. Terrain still rebuilds only when the player crosses
/// into a new block.</para>
///
/// <para>The crop's terrain mesh is rebuilt only on block crossings — roughly once every 16 world pixels of
/// travel instead of 60 times a second. Geometry is baked at absolute HUD pixels and the entities carry neither
/// <c>TransformComponent</c> nor <c>VisibleComponent</c>, per the chrome rule (see
/// <c>MenuOverlaySystem.Quad</c>).</para>
///
/// <para>Hidden while the pause menu is open: the full map is showing the same world better, and the
/// minimap would sit on top of the panel.</para>
/// </summary>
public sealed class MiniMapSystem : ISystem<GameState>
{
    /// <summary>
    /// Crop size in blocks, and HUD pixels per block. 90x60 blocks at 16 world px each is ~1440x960 world
    /// pixels — a few screens of context around a 427x240 view, enough to see where a corridor goes
    /// without becoming a second full map.
    ///
    /// <para>Kept SMALL at 180x120 so it stays a corner element: an earlier 240x160 version read as a box
    /// competing with the game rather than as an aid to it.</para>
    /// </summary>
    private const int CropBlocksX = 90;
    private const int CropBlocksY = 60;
    private const int PixelsPerBlock = 2;

    private const int Width = CropBlocksX * PixelsPerBlock;   // 180
    private const int Height = CropBlocksY * PixelsPerBlock;   // 120

    /// <summary>Bottom-right, inset from the edges. The bottom-left is the coin counter's and the top is
    /// the life meter's and the countdown's; this corner freed up when the HUD controls hint went away.</summary>
    private const int Left = 1280 - Width - 20;
    private const int Top = 720 - Height - 20;

    private const int Border = 2;
    private const int PlayerDotSize = 4;

    /// <summary>Under the menu's band (which starts at 0.97) and over the rest of the HUD.</summary>
    private const float BackdropDepth = 0.930f;
    private const float TerrainDepth = 0.932f;
    private const float PlayerDepth = 0.934f;

    private readonly PauseGate _pause;
    private readonly WorldMapData _map;
    private readonly EntitySet _grids;
    private readonly EntitySet _players;

    private readonly Entity _border;
    private readonly Entity _backdrop;
    private readonly Entity _terrain;
    private readonly Entity _markers;
    private readonly Entity _playerRing;
    private readonly Entity _player;
    private readonly EntitySet _enemies;
    private readonly EntitySet _chests;
    private readonly EntitySet _goals;

    private VertexPositionColor[]? _terrainVertices;
    private int[]? _terrainIndices;
    private VertexPositionColor[]? _markerVertices;
    private int[]? _markerIndices;
    private Point _builtCentre = new(int.MinValue, int.MinValue);
    private int _builtVersion = -1;

    public bool IsEnabled { get; set; } = true;

    public MiniMapSystem(World world, PauseGate pause, WorldMapData map)
    {
        _pause = pause;
        _map = map;
        _grids = world.GetEntities().With<TileGridComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities().With<PlayerStateComponent>().With<TransformComponent>().AsSet();
        _enemies = world.GetEntities().With<EnemyComponent>().With<TransformComponent>().AsSet();
        _chests = world.GetEntities().With<ChestComponent>().With<TransformComponent>().AsSet();
        // The objective dot is the NECROMANCER: the touchable exit is gone, and he stands on the cell
        // it used to occupy, so the map keeps pointing at the thing that ends the world.
        _goals = world.GetEntities().With<NecromancerComponent>().With<TransformComponent>().AsSet();

        _border = Quad(world, "MiniMapBorder",
            new Rectangle(Left - Border, Top - Border, Width + Border * 2, Height + Border * 2),
            Palette.MiniMapBorder, BackdropDepth);
        _backdrop = Quad(world, "MiniMapBackdrop", new Rectangle(Left, Top, Width, Height),
            Palette.MiniMapBackdrop, BackdropDepth + 0.001f);

        _terrain = MeshEntity(world, "MiniMapTerrain", TerrainDepth);
        _markers = MeshEntity(world, "MiniMapMarkers", TerrainDepth + 0.001f);

        // The player dot never moves — it is the centre of the crop by definition — so its geometry is
        // built once here and only its visibility changes.
        var centreX = Left + Width / 2;
        var centreY = Top + Height / 2;
        var half = PlayerDotSize / 2;
        _playerRing = Quad(world, "MiniMapPlayerRing",
            new Rectangle(centreX - half - 1, centreY - half - 1, PlayerDotSize + 2, PlayerDotSize + 2),
            Palette.MiniMapPlayerRing, PlayerDepth);
        _player = Quad(world, "MiniMapPlayer",
            new Rectangle(centreX - half, centreY - half, PlayerDotSize, PlayerDotSize),
            Palette.MiniMapPlayer, PlayerDepth + 0.001f);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        // The pause menu's map page shows the same world at full size; two maps at once is just clutter.
        if (_pause.MenuOpen)
        {
            Hide();
            return;
        }

        _map.Refresh(_grids);
        if (!_map.Ready)
        {
            Hide();
            return;
        }

        Vector2? playerPosition = null;
        foreach (var player in _players.GetEntities())
        {
            playerPosition = player.Get<TransformComponent>().WorldPosition;
            break;
        }
        if (playerPosition is not { } position)
        {
            Hide();
            return;
        }

        var centre = _map.BlockAt(position);
        // The crop caches on the centre block, which refreshes on any crossing — but a new run whose spawn
        // lands on the SAME block would keep the old world's crop, so the reduction's version invalidates
        // it too. (A content hash cannot: every generated world has identical dimensions.)
        if (centre != _builtCentre || _map.Version != _builtVersion || _terrainVertices == null)
        {
            _builtCentre = centre;
            _builtVersion = _map.Version;
            BuildCrop(centre);
        }
        BuildMarkers(centre);

        Show();
    }

    private void BuildCrop(Point centre)
    {
        var vertices = new List<VertexPositionColor>(2048);
        var indices = new List<int>(3072);

        var startX = centre.X - CropBlocksX / 2;
        var startY = centre.Y - CropBlocksY / 2;

        for (var row = 0; row < CropBlocksY; row++)
        {
            var column = 0;
            while (column < CropBlocksX)
            {
                var value = _map.At(startX + column, startY + row);
                if (value == 0) { column++; continue; }

                // Run-length merge along the row, exactly as the full map does — the crop is small, but
                // one quad per block would be 9600 of them for a view that is mostly solid rock.
                var run = column;
                while (run + 1 < CropBlocksX && _map.At(startX + run + 1, startY + row) == value) run++;

                var left = Left + column * PixelsPerBlock;
                var right = Left + (run + 1) * PixelsPerBlock;
                var top = Top + row * PixelsPerBlock;
                var bottom = Top + (row + 1) * PixelsPerBlock;
                AddQuad(vertices, indices, left, top, right, bottom, _map.Colors[value]);
                column = run + 1;
            }
        }

        _terrainVertices = vertices.Count > 0 ? vertices.ToArray() : null;
        _terrainIndices = indices.Count > 0 ? indices.ToArray() : null;
    }

    /// <summary>Dots for everything inside the crop, in the full map's own sizes and colours. Built fresh
    /// each frame because enemies move; clipped to the crop so the cost is the room, not the world.</summary>
    private void BuildMarkers(Point centre)
    {
        var vertices = new List<VertexPositionColor>(256);
        var indices = new List<int>(384);

        var startX = centre.X - CropBlocksX / 2;
        var startY = centre.Y - CropBlocksY / 2;

        void Add(Vector2 world, Color color, int size)
        {
            // World -> crop pixels. Anything outside the visible crop is skipped rather than clamped: a dot
            // pinned to the edge would claim something is there when it is off-map.
            var bx = (world.X - _map.WorldOrigin.X) / _map.WorldPerBlock - startX;
            var by = (world.Y - _map.WorldOrigin.Y) / _map.WorldPerBlock - startY;
            if (bx < 0 || by < 0 || bx >= CropBlocksX || by >= CropBlocksY) return;

            var cx = Left + bx * PixelsPerBlock;
            var cy = Top + by * PixelsPerBlock;
            var half = size / 2f;
            AddQuad(vertices, indices, MathF.Round(cx - half), MathF.Round(cy - half),
                MathF.Round(cx + half), MathF.Round(cy + half), color);
        }

        foreach (var chest in _chests.GetEntities())
        {
            if (chest.Get<ChestComponent>().Opened) continue;   // an emptied chest is not a destination
            Add(chest.Get<TransformComponent>().WorldPosition, Palette.MapChest, MapMarkers.Chest);
        }
        foreach (var goal in _goals.GetEntities())
            Add(goal.Get<TransformComponent>().WorldPosition, Palette.MapExit, MapMarkers.Exit);
        foreach (var enemy in _enemies.GetEntities())
            Add(enemy.Get<TransformComponent>().WorldPosition, Palette.MapEnemy, MapMarkers.Enemy);

        _markerVertices = vertices.Count > 0 ? vertices.ToArray() : null;
        _markerIndices = indices.Count > 0 ? indices.ToArray() : null;
    }

    private void Show()
    {
        Tint(_border, Palette.MiniMapBorder);
        Tint(_backdrop, Palette.MiniMapBackdrop);
        Tint(_playerRing, Palette.MiniMapPlayerRing);
        Tint(_player, Palette.MiniMapPlayer);
        if (_terrainVertices != null)
        {
            ref var draw = ref _terrain.Get<DrawComponent>();
            draw.Vertices = _terrainVertices;
            draw.Indices = _terrainIndices;
        }
        ref var markers = ref _markers.Get<DrawComponent>();
        markers.Vertices = _markerVertices;
        markers.Indices = _markerIndices;
    }

    private void Hide()
    {
        Tint(_border, Color.Transparent);
        Tint(_backdrop, Color.Transparent);
        Tint(_playerRing, Color.Transparent);
        Tint(_player, Color.Transparent);
        ref var draw = ref _terrain.Get<DrawComponent>();
        draw.Vertices = null;
        draw.Indices = null;
        ref var markers = ref _markers.Get<DrawComponent>();
        markers.Vertices = null;
        markers.Indices = null;
    }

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

    /// <summary>See <c>MenuOverlaySystem.Quad</c>: absolute HUD geometry, no transform, no visible tag.</summary>
    private static Entity Quad(World world, string name, Rectangle bounds, Color color, float depth)
    {
        var entity = world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        var draw = new DrawComponent { Target = RenderTargetID.HUD, LayerDepth = depth };
        draw.SetMeshData(new FilledRectangleMeshGenerator(bounds, color));
        entity.Set(draw);
        return entity;
    }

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

    private static void Tint(Entity entity, Color color)
    {
        ref var draw = ref entity.Get<DrawComponent>();
        var vertices = draw.Vertices;
        if (vertices == null) return;
        for (var i = 0; i < vertices.Length; i++) vertices[i].Color = color;
    }

    public void Dispose()
    {
        _grids.Dispose();
        _players.Dispose();
        _enemies.Dispose();
        _chests.Dispose();
        _goals.Dispose();
    }
}
