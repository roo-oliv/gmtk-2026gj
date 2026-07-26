using System;
using System.Collections.Generic;
using DefaultEcs;
using Microsoft.Xna.Framework;
using MonoDreams.Component;
using MonoDreams.Component.Level;
using MonoDreams.State;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Marker sizes shared by the full map and the minimap, in the pixels of whichever view draws them.
///
/// <para>Both views show the same things, so the sizes live in one place: a chest that reads as important
/// on the map and as an afterthought on the minimap would make the two look like different games. Enemies
/// are deliberately the smallest — a full world holds ~300 of them, and at chest size they drowned the
/// layout in red.</para>
/// </summary>
public static class MapMarkers
{
    public const int Enemy = 2;
    public const int Chest = 5;
    public const int Exit = 7;
    public const int Player = 7;
}

/// <summary>
/// The world reduced to a coarse block grid — the shared source for BOTH map views (the menu's full map
/// and the always-on minimap).
///
/// <para><b>One derivation, two readers.</b> Reducing 113k painted cells is the expensive part of drawing
/// a map, and the two views want the same reduction at different crops and scales. Deriving it twice
/// would double the cost and, worse, let the two drift: a corridor visible on one map and closed on the
/// other is the kind of bug nobody reports precisely. So this object owns the reduction and each view owns
/// only its own geometry.</para>
///
/// <para><b>The reduction.</b> Each block is <see cref="Downsample"/> x <see cref="Downsample"/> cells,
/// holding whichever painted value won a MAJORITY of them (0 = open space). A majority rather than "any
/// solid" matters: with "any", a 4-cell corridor beside a ragged wall reads as closed, and a corridor you
/// cannot see is worse on a map than a wall one block too thin. Values keep their
/// <c>TilePaintValue.Color</c>, which is why biome colour costs nothing — each biome band already paints
/// its own rock flavour.</para>
///
/// <para>Rebuilt only when the tile grid instance changes or its cell count moves, so a run generates it
/// once (~100ms in Release for a full world) and both views reuse it for the whole run.</para>
/// </summary>
public sealed class WorldMapData
{
    /// <summary>Cells per block, per axis.</summary>
    public const int Downsample = 2;

    /// <summary>Block grid dimensions.</summary>
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>Row-major block values (0 = open). Index with <see cref="At"/>.</summary>
    public byte[] Blocks { get; private set; } = Array.Empty<byte>();

    /// <summary>Colour per painted value id, resolved once rather than per cell.</summary>
    public Color[] Colors { get; private set; } = new Color[256];

    /// <summary>World position of block (0,0)'s top-left corner, and the world size of one block.</summary>
    public Vector2 WorldOrigin { get; private set; }
    public float WorldPerBlock { get; private set; } = Downsample * 8f;

    /// <summary>Whether there is a world to draw.</summary>
    public bool Ready => Width > 0 && Height > 0;

    /// <summary>
    /// Bumped once per actual reduction, and the ONLY safe cache key for a consumer that holds derived
    /// geometry. Anything hashed from the CONTENT — width, height, block count — is identical for every
    /// generated world (the lattice is a fixed size), so a run that regenerates produces the same hash and
    /// a cached mesh survives forever: the map then draws the FIRST world for the rest of the session.
    /// </summary>
    public int Version { get; private set; }

    private TileGridComponent? _builtFor;
    private int _builtCellCount;

    public byte At(int bx, int by) =>
        bx < 0 || by < 0 || bx >= Width || by >= Height ? (byte)0 : Blocks[by * Width + bx];

    /// <summary>Block coordinates containing a world point (may be outside the grid — callers clamp).</summary>
    public Point BlockAt(Vector2 world) => new(
        (int)MathF.Floor((world.X - WorldOrigin.X) / WorldPerBlock),
        (int)MathF.Floor((world.Y - WorldOrigin.Y) / WorldPerBlock));

    /// <summary>Rebuilds if the grid changed. Cheap to call every frame; the work happens once per world.</summary>
    public void Refresh(EntitySet grids)
    {
        foreach (var entity in grids.GetEntities())
        {
            var grid = entity.Get<TileGridComponent>();
            if (ReferenceEquals(grid, _builtFor) && grid.Cells.Count == _builtCellCount) return;
            Build(grid, entity.Get<TransformComponent>().WorldPosition);
            _builtFor = grid;
            _builtCellCount = grid.Cells.Count;
            return;
        }

        // No grid in the world: forget the last one so a reader does not draw a stale map.
        Width = Height = 0;
        Blocks = Array.Empty<byte>();
        _builtFor = null;
        _builtCellCount = 0;
    }

    private void Build(TileGridComponent grid, Vector2 anchor)
    {
        Version++;   // before the early-out, so "the world became empty" invalidates caches too
        if (grid.Cells.Count == 0)
        {
            Width = Height = 0;
            Blocks = Array.Empty<byte>();
            return;
        }

        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var key in grid.Cells.Keys)
        {
            var (x, y) = TileGridComponent.Unpack(key);
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }

        Width = (maxX - minX) / Downsample + 1;
        Height = (maxY - minY) / Downsample + 1;
        Blocks = new byte[Width * Height];
        var votes = new Dictionary<byte, int>(4);

        for (var by = 0; by < Height; by++)
        for (var bx = 0; bx < Width; bx++)
        {
            votes.Clear();
            var filled = 0;
            for (var dy = 0; dy < Downsample; dy++)
            for (var dx = 0; dx < Downsample; dx++)
            {
                var cx = minX + bx * Downsample + dx;
                var cy = minY + by * Downsample + dy;
                if (!grid.Cells.TryGetValue(TileGridComponent.Pack(cx, cy), out var value) || value == 0)
                    continue;
                filled++;
                votes[value] = votes.GetValueOrDefault(value) + 1;
            }

            if (filled * 2 < Downsample * Downsample) continue;
            byte best = 0;
            var bestCount = 0;
            foreach (var (value, count) in votes)
                if (count > bestCount) { best = value; bestCount = count; }
            Blocks[by * Width + bx] = best;
        }

        Colors = new Color[256];
        foreach (var value in grid.Values)
            Colors[value.Id] = new Color(value.Color.R, value.Color.G, value.Color.B);

        var cellSize = MathF.Max(1f, grid.CellSize);
        WorldOrigin = anchor + new Vector2(minX * cellSize, minY * cellSize);
        WorldPerBlock = Downsample * cellSize;

        Logger.Debug($"[map] world reduced to {Width}x{Height} blocks ({Downsample}:1 from " +
                     $"{grid.Cells.Count} cells), {WorldPerBlock}px per block.");
    }
}
