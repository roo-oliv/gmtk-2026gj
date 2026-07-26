using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Message;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Hazards hurt and rewind. A Hazard-layer contact (thorns, lava) costs health and puts the player
/// back on the last stable ground stood on (<c>LastSafePosition</c> — Hollow-Knight-style hazard
/// recovery) with a short invulnerability window; health emptied → the run ends
/// (<see cref="RunResetReason.Death"/>). Runs after collision resolution and before
/// <c>TransformCommitSystem</c> (the rewind teleport must land inside the frame's commit so the
/// next swept-collision delta stays sane).
///
/// <para><b>Leaving the world counts as a hazard.</b> Given <paramref name="worldBounds"/>, a player
/// outside the world rect is treated exactly like a thorn hit — cost, then rewind. Nothing should
/// ever get out there (the generated world is framed in solid rock on all four sides), so this is a
/// LAST RESORT that converts the one unrecoverable failure — falling forever, run soft-locked — into
/// a survivable one, and says so in the log so the real cause gets found. Every occurrence is a bug
/// worth chasing, not an expected event.</para>
/// </summary>
public sealed class HazardResponseSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly EntitySet _players;
    private readonly List<CollisionMessage> _hits = [];
    private readonly IDisposable _subscription;
    private readonly PlayerTuning _t;
    private readonly Action<Entity> _flashCollider; // debug_colliders: attack landings only
    private readonly Func<Microsoft.Xna.Framework.Rectangle?> _worldBounds;

    public bool IsEnabled { get; set; } = true;

    public HazardResponseSystem(World world, PlayerTuning tuning, Action<Entity> flashCollider = null,
        Func<Microsoft.Xna.Framework.Rectangle?> worldBounds = null)
    {
        _world = world;
        _players = world.GetEntities().With<PlayerStateComponent>().With<HealthComponent>().AsSet();
        _subscription = world.Subscribe<CollisionMessage>(On);
        _t = tuning;
        _flashCollider = flashCollider;
        _worldBounds = worldBounds;
    }

    private void On(in CollisionMessage message)
    {
        if (message.Layer == CollisionLayers.Hazard) _hits.Add(message);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        var bounds = _worldBounds?.Invoke();
        if (_hits.Count == 0 && bounds == null) return;

        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();

            // Outside the world: rewind whether or not the invuln window is open — an escaped player
            // has nothing to be invulnerable ON, and waiting a second means falling another 500px.
            var escaped = bounds is { } rect
                && player.Has<TransformComponent>()
                && !rect.Contains(player.Get<TransformComponent>().Position.ToPoint());
            if (escaped)
            {
                Logger.Warning($"Player left the world at {player.Get<TransformComponent>().Position} — " +
                               "rewound to the last safe ground. This should not happen; the world is " +
                               "framed in solid rock, so treat it as a collision bug.");
            }
            else if (s.InvulnTimer > 0) continue;

            if (!escaped)
            {
                var touched = false;
                foreach (var hit in _hits)
                {
                    if (hit.BodyA == player)
                    {
                        touched = true;
                        break;
                    }
                }
                if (!touched) continue;
            }

            var health = player.Get<HealthComponent>();
            health.Current -= _t.ThornDamage;
            _flashCollider?.Invoke(player);
            _world.Publish(new PlayerDamaged(player.Get<TransformComponent>().Position, _t.ThornDamage));
            Logger.Info($"{(escaped ? "Fell out of the world!" : "Thorns!")} -{_t.ThornDamage:0} fires → " +
                        $"{Math.Max(0, health.Current):0} points.");

            if (health.Current <= 0)
            {
                health.Current = 0;
                _world.Publish(new RunReset(RunResetReason.Death));
            }
            else
            {
                PlayerOps.Teleport(player, s.LastSafePosition);
                s.VarJumpTimer = 0;
                s.InvulnTimer = _t.HurtInvulnSeconds;
            }
        }

        _hits.Clear();
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _players.Dispose();
    }
}
