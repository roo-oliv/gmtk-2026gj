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
/// start and on every reset, and manages the mid-world <b>boss gate</b>: while the boss lives the
/// gate is a solid wall; kill it and the gate opens (collider off, wall dimmed). Reset closes it
/// and respawns everything — everything resets each run.
/// </summary>
public sealed class EnemySpawnSystem : ISystem<GameState>
{
    private static readonly Dictionary<string, (EnemyKind Kind, Vector2 Size, float Hp, float Contact, int Bounty, float Speed, bool Gravity)> Stats = new()
    {
        ["walker"] = (EnemyKind.Walker, new Vector2(30, 26), 30, 12, 6, 90, true),
        ["flyer"] = (EnemyKind.Flyer, new Vector2(22, 22), 20, 8, 4, 130, false),
        ["lunger"] = (EnemyKind.Lunger, new Vector2(36, 28), 45, 20, 9, 60, true),
        ["boss"] = (EnemyKind.Boss, new Vector2(64, 56), 300, 30, 60, 70, true),
    };

    private readonly World _world;
    private readonly EntitySet _spawnPoints;
    private readonly EntitySet _enemies;
    private readonly EntitySet _gates;
    private readonly IDisposable _resetSubscription;
    private readonly Texture2D _pixel;
    private readonly List<Entity> _toDispose = [];
    private bool _spawned;

    public bool IsEnabled { get; set; } = true;

    public EnemySpawnSystem(World world, Texture2D pixel)
    {
        _world = world;
        _pixel = pixel;
        _spawnPoints = world.GetEntities().With<EnemySpawnComponent>().With<TransformComponent>().AsSet();
        _enemies = world.GetEntities().With<EnemyComponent>().AsSet();
        _gates = world.GetEntities().With<GateComponent>().AsSet();
        _resetSubscription = world.Subscribe<RunReset>(OnReset);
    }

    private void OnReset(in RunReset _) => _spawned = false; // respawn on the next update

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        if (!_spawned) Respawn();
        UpdateGate();
    }

    private void Respawn()
    {
        foreach (var enemy in _enemies.GetEntities()) _toDispose.Add(enemy);
        foreach (var enemy in _toDispose) enemy.Dispose();
        _toDispose.Clear();

        var count = 0;
        foreach (var point in _spawnPoints.GetEntities())
        {
            var kind = point.Get<EnemySpawnComponent>().Kind.ToLowerInvariant();
            if (!Stats.TryGetValue(kind, out var stats))
            {
                Logger.Warning($"Unknown enemy kind '{kind}' at a spawn point; skipped.");
                continue;
            }

            var pos = point.Get<TransformComponent>().Position;
            var enemy = _world.CreateEntity();
            enemy.Set(new EntityInfoComponent("Enemy", kind));
            enemy.Set(new TransformComponent(pos));
            enemy.Set(new VelocityComponent());
            enemy.Set(new BoxColliderComponent(stats.Size - new Vector2(4),
                [CollisionLayers.Enemy, CollisionLayers.EnemySolid]));
            enemy.Set(new SpriteInfoComponent
            {
                SpriteSheet = _pixel,
                Source = new Rectangle(0, 0, 1, 1),
                Size = stats.Size,
                Origin = new Vector2(0.5f, 0.5f),
                Color = Palette.Walker, // behavior retints per kind/state every frame
                Target = RenderTargetID.Main,
                LayerDepth = 0.68f,
            });
            enemy.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
            enemy.Set(new HealthComponent(stats.Hp));
            enemy.Set(new EnemyComponent(stats.Kind)
            {
                Home = pos,
                ContactDamage = stats.Contact,
                Bounty = stats.Bounty,
                MoveSpeed = stats.Speed,
                UsesGravity = stats.Gravity,
                // Start patrolling toward the world's near edge — enemies come AT the player.
                Dir = pos.X > 3200 ? 1 : -1,
            });
            count++;
        }

        // Reset closes the gate.
        foreach (var gate in _gates.GetEntities()) SetGate(gate, open: false);

        _spawned = true;
        Logger.Info($"Enemies spawned: {count} (boss gate closed).");
    }

    /// <summary>The gate stands while the boss lives; the frame no boss is alive, it opens.</summary>
    private void UpdateGate()
    {
        var bossAlive = false;
        foreach (var enemy in _enemies.GetEntities())
        {
            if (enemy.Get<EnemyComponent>().Kind != EnemyKind.Boss) continue;
            bossAlive = true;
            break;
        }
        if (bossAlive) return;

        foreach (var gate in _gates.GetEntities())
        {
            if (gate.Get<GateComponent>().Open) continue;
            SetGate(gate, open: true);
            Logger.Info("The world boss is down — the mid-world gate opens.");
        }
    }

    private static void SetGate(Entity gate, bool open)
    {
        gate.Get<GateComponent>().Open = open;
        if (gate.Has<BoxColliderComponent>())
            gate.Get<BoxColliderComponent>().Enabled = !open;
        if (gate.Has<SpriteInfoComponent>())
        {
            ref var sprite = ref gate.Get<SpriteInfoComponent>();
            sprite.Color = open ? Palette.GateOpen : Palette.Gate;
        }
    }

    public void Dispose()
    {
        _resetSubscription.Dispose();
        _spawnPoints.Dispose();
        _enemies.Dispose();
        _gates.Dispose();
    }
}
