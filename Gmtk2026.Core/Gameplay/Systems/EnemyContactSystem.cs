using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Physics;
using MonoDreams.Message;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Touch damage: an Enemy-layer contact between the player and an enemy costs health, knocks the
/// player away (with a short input lock, Hollow-Knight-style), and grants an invulnerability
/// window. Health emptied → the run ends (<see cref="RunResetReason.Death"/>).
/// </summary>
public sealed class EnemyContactSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly List<CollisionMessage> _hits = [];
    private readonly IDisposable _subscription;
    private readonly PlayerTuning _t;
    private readonly Action<Entity> _flashCollider; // debug_colliders: attack landings only

    public bool IsEnabled { get; set; } = true;

    public EnemyContactSystem(World world, PlayerTuning tuning, Action<Entity> flashCollider = null)
    {
        _world = world;
        _subscription = world.Subscribe<CollisionMessage>(On);
        _t = tuning;
        _flashCollider = flashCollider;
    }

    private void On(in CollisionMessage message)
    {
        if (message.Layer == CollisionLayers.Enemy) _hits.Add(message);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled || _hits.Count == 0)
        {
            _hits.Clear();
            return;
        }

        foreach (var hit in _hits)
        {
            // Both sides are active colliders, so both orderings arrive — normalize to (player, enemy).
            var (player, enemy) = Sides(hit);
            if (player == default || enemy == default) continue;

            var s = player.Get<PlayerStateComponent>();
            if (s.InvulnTimer > 0) continue;

            var brain = enemy.Get<EnemyComponent>();
            var health = player.Get<HealthComponent>();
            health.Current -= brain.ContactDamage;
            _flashCollider?.Invoke(player);
            _world.Publish(new PlayerDamaged(player.Get<TransformComponent>().Position,
                brain.ContactDamage));
            Logger.Info($"Hit by {brain.Kind} (-{brain.ContactDamage:0} fires → " +
                        $"{Math.Max(0, health.Current):0} points).");

            var away = Math.Sign(player.Get<TransformComponent>().Position.X -
                                 enemy.Get<TransformComponent>().Position.X);
            if (away == 0) away = -brain.Dir;
            var vel = player.Get<VelocityComponent>();
            vel.Current = new Vector2(away * _t.HurtKnockbackX, _t.HurtKnockbackY);

            s.InvulnTimer = _t.HurtInvulnSeconds;
            s.HurtLockTimer = _t.HurtLockSeconds;
            s.VarJumpTimer = 0;

            if (health.Current <= 0)
            {
                health.Current = 0;
                _world.Publish(new RunReset(RunResetReason.Death));
            }
        }

        _hits.Clear();
    }

    private static (Entity player, Entity enemy) Sides(in CollisionMessage m)
    {
        if (m.BodyA.IsAlive && m.BodyA.Has<PlayerStateComponent>() && m.BodyB.IsAlive && m.BodyB.Has<EnemyComponent>())
            return (m.BodyA, m.BodyB);
        if (m.BodyB.IsAlive && m.BodyB.Has<PlayerStateComponent>() && m.BodyA.IsAlive && m.BodyA.Has<EnemyComponent>())
            return (m.BodyB, m.BodyA);
        return (default, default);
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _hits.Clear();
    }
}
