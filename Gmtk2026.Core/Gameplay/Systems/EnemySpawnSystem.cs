#nullable enable
using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Creates live enemies at the scene-authored spawn points (<c>EnemySpawnComponent</c>) at world
/// start and on every reset. Every enemy spawns at TIER 0 ("low level"); <c>WorldCycleSystem</c>
/// culls and hardens them as the countdown cycles. Everything resets each run.
/// </summary>
public sealed class EnemySpawnSystem : ISystem<GameState>
{
    /// <summary>
    /// The bestiary's numbers. Health and contact damage are both in FIRES (see <c>PlayerTuning</c>'s
    /// class doc): the player's pool is six, so CONTACT DAMAGE IS A WHOLE COUNT OF FIRES and Hp is on
    /// the same scale against a 1.2 sword — three hits for a skeleton, two for a skull.
    ///
    /// <para><see cref="EnemyComponent.CoinsPerHit"/> is the strength dial for loot: the weakest thing
    /// in the world gives one coin per connecting blow, and anything harder gives more.</para>
    /// </summary>
    private static readonly Dictionary<EnemyKind, (float Hp, float Contact, int Coins, float Speed, bool Gravity)>
        Stats = new()
        {
            [EnemyKind.Skeleton] = (3f, 1, 1, 42, true),
            [EnemyKind.Skull] = (2f, 1, 2, 58, false),
        };

    private readonly World _world;
    private readonly EntitySet _spawnPoints;
    private readonly EntitySet _enemies;
    private readonly IDisposable _resetSubscription;
    private readonly Texture2D _pixel;
    private readonly Texture2D? _skeleton;
    private readonly Texture2D? _skull;
    private readonly List<Entity> _toDispose = [];
    private bool _spawned;

    public bool IsEnabled { get; set; } = true;

    public EnemySpawnSystem(World world, Texture2D pixel, Texture2D? skeleton = null, Texture2D? skull = null)
    {
        _world = world;
        _pixel = pixel;
        _skeleton = skeleton;
        _skull = skull;
        _spawnPoints = world.GetEntities().With<EnemySpawnComponent>().With<TransformComponent>().AsSet();
        _enemies = world.GetEntities().With<EnemyComponent>().AsSet();
        _resetSubscription = world.Subscribe<RunReset>(OnReset);
        if (skeleton == null || skull == null)
            Logger.Warning($"Enemy art missing ({EnemySprites.SkeletonKey}) — enemies render as quads.");
    }

    private void OnReset(in RunReset _) => _spawned = false; // respawn on the next update

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        if (!_spawned) Respawn();
    }

    /// <summary>Maps a spawn marker's authored kind string onto the bestiary. Unknown names are a
    /// content bug, reported by name — but they spawn a skeleton rather than nothing, so a scene
    /// authored against an older bestiary still plays.</summary>
    private static EnemyKind ParseKind(string kind) => kind.ToLowerInvariant() switch
    {
        "skull" => EnemyKind.Skull,
        "skeleton" => EnemyKind.Skeleton,
        _ => EnemyKind.Skeleton,
    };

    private void Respawn()
    {
        foreach (var enemy in _enemies.GetEntities()) _toDispose.Add(enemy);
        foreach (var enemy in _toDispose) enemy.Dispose();
        _toDispose.Clear();

        var count = 0;
        var unknown = new HashSet<string>();
        foreach (var point in _spawnPoints.GetEntities())
        {
            var authored = point.Get<EnemySpawnComponent>().Kind ?? "";
            var kind = ParseKind(authored);
            if (kind == EnemyKind.Skeleton && !authored.Equals("skeleton", StringComparison.OrdinalIgnoreCase))
                unknown.Add(authored);
            var stats = Stats[kind];

            var pos = point.Get<TransformComponent>().Position;
            var skin = kind == EnemyKind.Skull ? _skull : _skeleton;

            var enemy = _world.CreateEntity();
            enemy.Set(new EntityInfoComponent("Enemy", kind.ToString()));
            enemy.Set(new TransformComponent(pos));
            enemy.Set(new VelocityComponent());
            // The collider is the BODY, not the art cell: both sprites are 32x32 frames with a ~10px
            // creature in the middle wearing a blue flame that reaches outside it (EnemySprites).
            enemy.Set(new BoxColliderComponent(EnemySprites.Collider,
                [CollisionLayers.Enemy, CollisionLayers.EnemySolid]));
            enemy.Set(new SpriteInfoComponent
            {
                SpriteSheet = skin ?? _pixel,
                AssetKey = skin != null ? EnemySprites.Key(kind) : null,
                Source = skin != null ? EnemySprites.CellRect(0) : new Rectangle(0, 0, 1, 1),
                // 1:1 — one art pixel is one world pixel, the same as terrain and the player.
                Size = skin != null ? new Vector2(EnemySprites.Cell) : EnemySprites.Collider,
                Origin = skin != null ? EnemySprites.Origin(kind) : new Vector2(0.5f, 0.5f),
                Color = Color.White, // behaviour retints per state/tier every frame
                Target = RenderTargetID.Main,
                LayerDepth = 0.68f,
            });
            enemy.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
            if (skin != null) enemy.Set(new SpriteAnimationComponent { Frames = EnemySprites.Clip(kind) });
            enemy.Set(new HealthComponent(stats.Hp));
            enemy.Set(new EnemyComponent(kind)
            {
                Home = pos,
                ContactDamage = stats.Contact,
                CoinsPerHit = stats.Coins,
                MoveSpeed = stats.Speed,
                UsesGravity = stats.Gravity,
                Dir = (int)(pos.X / 64) % 2 == 0 ? 1 : -1, // alternate patrol headings across the world
                // Deterministic per-position phase, so a crowd of skulls never bobs in lockstep.
                Phase = MathF.Abs(pos.X * 0.021f + pos.Y * 0.013f) % MathF.Tau,
            });
            count++;
        }

        _spawned = true;
        if (unknown.Count > 0)
            Logger.Warning($"Spawn markers name enemies that are not in the bestiary " +
                           $"({string.Join(", ", unknown)}) — spawned skeletons instead.");
        Logger.Info($"Enemies spawned: {count} (tier 0).");
    }

    public void Dispose()
    {
        _resetSubscription.Dispose();
        _spawnPoints.Dispose();
        _enemies.Dispose();
    }
}
