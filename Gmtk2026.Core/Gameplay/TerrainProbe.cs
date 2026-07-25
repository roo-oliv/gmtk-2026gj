using DefaultEcs;
using Microsoft.Xna.Framework;
using MonoDreams.Component;
using MonoDreams.Component.Level;

namespace Gmtk2026.Gameplay;

/// <summary>
/// "Is there terrain at this point?" answered by CELL LOOKUP instead of by scanning colliders.
///
/// <para>AI look-ahead (a skeleton's wall and ledge probes) and every dropped coin's ground check used
/// to loop every collider entity in the world per probe — with a carved world that is ~700 colliders, times two
/// probes, times every awake enemy: ~70k rectangle tests a frame, the single most expensive thing in
/// the game. But the terrain IS a tile grid, so a probe is a dictionary lookup: O(1), and it does not
/// care how big the world is.</para>
///
/// <para><b>Grid-authored terrain only.</b> With a paint grid present this answers from the grid
/// alone, so a collider that is NOT painted terrain (a hand-placed Solid Box marker) is invisible to
/// AI probes — both the generated world and the authored arena paint their terrain, so that holds
/// today; author terrain as paint and it keeps holding. With no grid in the world at all
/// (<see cref="HasGrid"/> false) the caller keeps its collider-scanning fallback.</para>
/// </summary>
public sealed class TerrainProbe
{
    /// <summary>Probe sampling step as a fraction of a cell — a probe ray is a few cells long, so
    /// half-cell steps cannot skip a cell.</summary>
    private const float StepFraction = 0.5f;

    private readonly EntitySet _grids;

    // Cached per grid instance: which value ids block, plus the grid's anchor and cell size.
    private TileGridComponent _grid;
    private Vector2 _anchor;
    private float _cell = 8f;
    private bool[] _blocks = new bool[256];

    public TerrainProbe(World world) =>
        _grids = world.GetEntities().With<TileGridComponent>().With<TransformComponent>().AsSet();

    /// <summary>Whether a paint grid exists to probe (false ⇒ the caller should fall back).</summary>
    public bool HasGrid
    {
        get
        {
            Refresh();
            return _grid != null;
        }
    }

    /// <summary>Whether the cell under <paramref name="worldPoint"/> holds terrain that blocks
    /// enemies (a value whose baked colliders sit on the EnemySolid layer — so lava and water, which
    /// are hazard/visual paints, correctly do not read as walls).</summary>
    public bool IsSolid(Vector2 worldPoint)
    {
        Refresh();
        if (_grid == null) return false;

        var x = (int)MathF.Floor((worldPoint.X - _anchor.X) / _cell);
        var y = (int)MathF.Floor((worldPoint.Y - _anchor.Y) / _cell);
        return _grid.Cells.TryGetValue(TileGridComponent.Pack(x, y), out var value) && _blocks[value];
    }

    /// <summary>Whether terrain lies within <paramref name="maxT"/> along <paramref name="dir"/> from
    /// <paramref name="from"/> — the probe ray, sampled at half-cell steps.</summary>
    public bool RayHits(Vector2 from, Vector2 dir, float maxT)
    {
        Refresh();
        if (_grid == null) return false;

        var step = MathF.Max(1f, _cell * StepFraction);
        for (var t = 0f; t <= maxT; t += step)
            if (IsSolid(from + dir * t)) return true;
        return IsSolid(from + dir * maxT); // always test the far end exactly
    }

    /// <summary>
    /// The SURFACE under <paramref name="from"/>: walks cells straight down up to
    /// <paramref name="maxDistance"/> and reports the world y of the first solid cell's TOP edge —
    /// the line a falling thing comes to rest on.
    ///
    /// <para>This is what lets dropped coins and corpses land without colliders. Hundreds of them
    /// tumbling through the broadphase would be real work for something that is cosmetic the moment
    /// it stops moving; a cell lookup per frame per item is not.</para>
    /// </summary>
    public bool TryGroundBelow(Vector2 from, float maxDistance, out float surfaceY)
    {
        surfaceY = 0f;
        Refresh();
        if (_grid == null) return false;

        var cellX = (int)MathF.Floor((from.X - _anchor.X) / _cell);
        var startY = (int)MathF.Floor((from.Y - _anchor.Y) / _cell);
        var lastY = (int)MathF.Floor((from.Y + maxDistance - _anchor.Y) / _cell);

        for (var cellY = startY; cellY <= lastY; cellY++)
        {
            if (!_grid.Cells.TryGetValue(TileGridComponent.Pack(cellX, cellY), out var value)) continue;
            if (!_blocks[value]) continue;
            surfaceY = _anchor.Y + cellY * _cell;
            return surfaceY >= from.Y;
        }
        return false;
    }

    /// <summary>Re-reads the live grid (a run rebuilds it) and re-derives the blocking table when the
    /// component instance changed.</summary>
    private void Refresh()
    {
        foreach (var entity in _grids.GetEntities())
        {
            var grid = entity.Get<TileGridComponent>();
            var anchor = entity.Get<TransformComponent>().WorldPosition;
            if (!ReferenceEquals(grid, _grid))
            {
                _grid = grid;
                _cell = MathF.Max(1f, grid.CellSize);
                _blocks = new bool[256];
                foreach (var value in grid.Values)
                {
                    if (value.ActiveLayers == null) continue;
                    foreach (var layer in value.ActiveLayers)
                        if (layer == CollisionLayers.EnemySolid) _blocks[value.Id] = true;
                }
            }
            _anchor = anchor;
            return;
        }
        _grid = null;
    }

    public void Dispose() => _grids.Dispose();
}
