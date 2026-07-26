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
    private readonly TutorialGate _gate;
    private readonly Action<Entity> _flashCollider; // debug_colliders: attack landings only

    public bool IsEnabled { get; set; } = true;

    public EnemyContactSystem(World world, PlayerTuning tuning, Action<Entity> flashCollider = null,
        TutorialGate gate = null)
    {
        _gate = gate ?? new TutorialGate();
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
        // Nothing touches her while the tutorial holds the run. The behaviour gate already stops enemies
        // moving, but the tutorial's own skull and skeleton are enemies too — she is meant to walk up to
        // them and hit them, and taking damage for doing what the sign told her to would be a poor lesson.
        if (!IsEnabled || _hits.Count == 0 || _gate.Holding)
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

            // The Necromancer hurts on contact exactly as a body does, and reaches this point through the
            // same collision layer — but he carries no EnemyComponent (he is not part of the bestiary), so
            // the damage and the name are read from whichever of the two he is. Everything AFTER this — the
            // knockback, the invulnerability window, the death check — is deliberately shared: a boss you
            // walked into should feel identical to a skeleton you walked into, only bigger.
            var boss = enemy.Has<NecromancerComponent>() ? enemy.Get<NecromancerComponent>() : null;
            // A DEFEATED Necromancer is scenery. He keeps his collider through the victory beat (the world
            // is only swapped ~1.8s later, and disposing him mid-frame under the systems iterating him is
            // how you get a crash three frames on), so without this his corpse can still kill her during
            // the one moment in the run she has definitively won.
            if (boss is { Defeated: true }) continue;
            var brain = boss == null ? enemy.Get<EnemyComponent>() : null;
            var contact = boss?.ContactDamage ?? brain!.ContactDamage;
            var name = boss != null ? "the Necromancer" : brain!.Kind.ToString();

            var health = player.Get<HealthComponent>();
            health.Current -= contact;
            _flashCollider?.Invoke(player);
            _world.Publish(new PlayerDamaged(player.Get<TransformComponent>().Position, contact));
            Logger.Info($"Hit by {name} (-{contact:0} fires → " +
                        $"{Math.Max(0, health.Current):0} points).");

            var away = Math.Sign(player.Get<TransformComponent>().Position.X -
                                 enemy.Get<TransformComponent>().Position.X);
            // He never moves, so he has no facing to push away from — default to shoving her left, which is
            // only ever reached when she is standing exactly on his centre line.
            if (away == 0) away = boss != null ? -1 : -brain!.Dir;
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
        if (m.BodyA.IsAlive && m.BodyA.Has<PlayerStateComponent>() && Hurts(m.BodyB))
            return (m.BodyA, m.BodyB);
        if (m.BodyB.IsAlive && m.BodyB.Has<PlayerStateComponent>() && Hurts(m.BodyA))
            return (m.BodyB, m.BodyA);
        return (default, default);
    }

    /// <summary>Anything on the enemy layer that damages by being touched: a body, or the Necromancer.</summary>
    private static bool Hurts(Entity entity) =>
        entity.IsAlive && (entity.Has<EnemyComponent>() || entity.Has<NecromancerComponent>());

    public void Dispose()
    {
        _subscription.Dispose();
        _hits.Clear();
    }
}
