#nullable enable
using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Level;
using MonoDreams.Extension;
using MonoDreams.LevelEditor.Tile;
using MonoDreams.LevelEditor.Component;
using MonoDreams.State;

namespace MonoDreams.LevelEditor.System;

/// <summary>
/// Bakes every <see cref="TileGridComponent"/> into its DERIVED entities — the boundary-bake
/// pattern, applied to the paint grid: tile SPRITES (one per painted cell with visuals, source
/// rect picked by the value's autotile rules) and COLLIDERS (greedy-merged rectangles per value —
/// never per-cell: flush-adjacent colliders seam-catch swept AABBs, and merged rects are what the
/// reference levels hand-author). Products are <c>SetParent</c>-ed children tagged
/// <see cref="BakedProductComponent"/>: <b>never serialized</b> (the scene persists only the grid
/// component), disposed + re-created on every bake — so replacing a tileset PNG, editing a rule,
/// or repainting cells re-derives the world. Runs in BOTH the editor and the game (the scene
/// reader adding the component IS the bake trigger, the component-lifecycle convention).
///
/// <para><b>Debounce.</b> A component-ADDED bakes immediately (a loaded scene must collide on
/// frame one). A CHANGED (paint stroke edits publish <c>NotifyChanged</c>) waits
/// <see cref="QuietFrames"/> frames of silence — mid-stroke repaints don't thrash thousands of
/// entities per frame; the paint overlay gives the live feedback instead.</para>
///
/// <para><b>Game seam.</b> <paramref name="configureCollider"/> lets the game attach its own
/// components to a baked collider (a hazard marker on "Thorn" rects) keyed by the paint value —
/// the module never references a game component. <paramref name="resolveTexture"/> is the screen's
/// content-or-<c>file:</c> resolver (the same one the scene reader and the animation system use).</para>
/// </summary>
public sealed class TileGridBakeSystem : ISystem<GameState>
{
    /// <summary>Frames of change-silence before a changed grid re-bakes (~0.13s at 60fps).</summary>
    public const int QuietFrames = 8;

    private readonly World _world;
    private readonly Func<string, Texture2D?>? _resolveTexture;
    private readonly Action<Entity, TilePaintValue>? _configureCollider;
    private readonly EntitySet _bakedSet;
    private readonly IDisposable _addedSubscription;
    private readonly IDisposable _changedSubscription;
    private readonly HashSet<Entity> _bakeNow = new();
    private readonly Dictionary<Entity, int> _quiet = new();
    private readonly List<Entity> _disposeBuffer = new();
    private readonly List<Entity> _readyBuffer = new();
    private readonly Dictionary<string, Texture2D?> _textureBySheet = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _warnedSheets = new(StringComparer.OrdinalIgnoreCase);

    public bool IsEnabled { get; set; } = true;

    /// <summary>Total bakes performed (test observability).</summary>
    public int BakeCount { get; private set; }

    public TileGridBakeSystem(World world,
        Func<string, Texture2D?>? resolveTexture = null,
        Action<Entity, TilePaintValue>? configureCollider = null)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _resolveTexture = resolveTexture;
        _configureCollider = configureCollider;
        _bakedSet = world.GetEntities().With<BakedProductComponent>().With<ChildOfComponent>().AsSet();
        _addedSubscription = world.SubscribeEntityComponentAdded<TileGridComponent>(OnAdded);
        _changedSubscription = world.SubscribeEntityComponentChanged<TileGridComponent>(OnChanged);
    }

    private void OnAdded(in Entity entity, in TileGridComponent value) => _bakeNow.Add(entity);

    private void OnChanged(in Entity entity, in TileGridComponent oldValue, in TileGridComponent newValue) =>
        _quiet[entity] = 0;

    /// <summary>Forces a re-bake of every live grid next Update — the editor's asset-refresh hook
    /// (a re-scanned tileset PNG must re-skin the baked tiles).</summary>
    public void InvalidateAll()
    {
        _textureBySheet.Clear();
        _warnedSheets.Clear();
        using var grids = _world.GetEntities().With<TileGridComponent>().AsSet();
        foreach (var grid in grids.GetEntities()) _bakeNow.Add(grid);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        if (_bakeNow.Count > 0)
        {
            foreach (var grid in _bakeNow)
            {
                if (grid.IsAlive) Bake(grid);
                _quiet.Remove(grid);
            }
            _bakeNow.Clear();
        }

        if (_quiet.Count == 0) return;
        _readyBuffer.Clear();
        foreach (var (grid, frames) in _quiet)
        {
            if (!grid.IsAlive) { _readyBuffer.Add(grid); continue; }
            if (frames + 1 >= QuietFrames) _readyBuffer.Add(grid);
            else _quiet[grid] = frames + 1;
        }
        foreach (var grid in _readyBuffer)
        {
            if (grid.IsAlive) Bake(grid);
            _quiet.Remove(grid);
        }
    }

    /// <summary>Regenerates one grid's derived children (dispose + re-create). Public so tests can
    /// force a bake without the subscription plumbing.</summary>
    public void Bake(Entity grid)
    {
        if (!grid.IsAlive || !grid.Has<TileGridComponent>()) return;

        DisposeProducts(grid);

        var data = grid.Get<TileGridComponent>();
        if (data.Cells.Count == 0 || data.Values.Count == 0) { BakeCount++; return; }

        var cell = Math.Max(1f, data.CellSize);
        foreach (var value in data.Values)
        {
            if (value.Id == 0) continue;

            // Colliders: greedy-merged rectangles (cell units → local units; the grid entity's
            // transform is the anchor, children are parented so local IS the layout).
            if (value.ActiveLayers is { Length: > 0 })
            {
                var rects = TileGridBaking.MergeRectangles(data.Cells, value.Id);
                for (var i = 0; i < rects.Count; i++)
                {
                    var r = rects[i];
                    var size = new Vector2(r.Width * cell, r.Height * cell);
                    var center = new Vector2(r.X * cell, r.Y * cell) + size / 2f;

                    var collider = _world.CreateEntity();
                    collider.Set(new BakedProductComponent());
                    collider.Set(new EntityInfoComponent(value.EntityType ?? value.Name, $"{value.Name}_{i:00}"));
                    collider.Set(new TransformComponent(center));
                    collider.Set(new BoxColliderComponent(size,
                        activeLayers: new HashSet<int>(value.ActiveLayers), passive: value.Passive));
                    _configureCollider?.Invoke(collider, value);
                    collider.SetParent(grid);
                    Logger.Debug($"[level] TileGrid collider '{value.Name}_{i:00}': world " +
                                 $"{collider.Get<TransformComponent>().WorldPosition} size {size} " +
                                 $"layers [{string.Join(",", value.ActiveLayers)}] " +
                                 $"tagged={collider.Has<MonoDreams.Component.Collision.ColliderTagComponent>()}");
                }
            }

            // Tile sprites: one per cell, autotile-picked. A missing/unresolvable sheet logs once
            // and skips visuals (colliders above still bake — paint stays functional).
            if (!string.IsNullOrEmpty(value.TilesetKey))
            {
                var texture = ResolveSheet(value.TilesetKey!);
                if (texture == null) continue;

                var rules = TileGridBaking.ParseRules(value.AutotileRules);
                var tileSize = Math.Max(1, value.TileSize);
                foreach (var (key, id) in data.Cells)
                {
                    if (id != value.Id) continue;
                    var (x, y) = TileGridComponent.Unpack(key);
                    var mask = TileGridBaking.NeighborMask(data.Cells, x, y, value.Id);
                    var source = TileGridBaking.PickTile(rules, mask, x, y, tileSize);

                    var tile = _world.CreateEntity();
                    tile.Set(new BakedProductComponent());
                    tile.Set(new TransformComponent(data.CellTopLeft(x, y)));
                    tile.Set(new SpriteInfoComponent
                    {
                        SpriteSheet = texture,
                        AssetKey = value.TilesetKey,
                        Source = source,
                        Size = new Vector2(cell, cell),
                        Color = Color.White,
                        Target = RenderTargetID.Main,
                        LayerDepth = value.LayerDepth,
                    });
                    tile.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
                    tile.SetParent(grid);
                }
            }
        }

        BakeCount++;
        Logger.Debug($"[level] TileGrid baked: {data.Cells.Count} cell(s), {data.Values.Count} value(s).");
    }

    private Texture2D? ResolveSheet(string key)
    {
        if (_textureBySheet.TryGetValue(key, out var cached)) return cached;
        var texture = _resolveTexture?.Invoke(key);
        if (texture == null && _warnedSheets.Add(key))
            Logger.Warning($"[level] TileGrid tileset '{key}' did not resolve — painting bakes colliders only.");
        _textureBySheet[key] = texture;
        return texture;
    }

    private void DisposeProducts(Entity grid)
    {
        _disposeBuffer.Clear();
        foreach (var baked in _bakedSet.GetEntities())
            if (baked.IsAlive && baked.Get<ChildOfComponent>().Parent == grid)
                _disposeBuffer.Add(baked);
        foreach (var baked in _disposeBuffer)
            if (baked.IsAlive) baked.Dispose();
    }

    public void Dispose()
    {
        _addedSubscription.Dispose();
        _changedSubscription.Dispose();
        _bakedSet.Dispose();
    }
}
