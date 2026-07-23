using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Message;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Rose-bush thorns: a Hazard-layer contact costs health and rewinds the player to the last
/// stable ground stood on (<c>LastSafePosition</c> — Hollow-Knight-style hazard recovery) with a
/// short invulnerability window; health emptied → the run ends
/// (<see cref="RunResetReason.Death"/>). Runs after collision resolution and before
/// <c>TransformCommitSystem</c> (the rewind teleport must land inside the frame's commit so the
/// next swept-collision delta stays sane).
/// </summary>
public sealed class HazardResponseSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly EntitySet _players;
    private readonly List<CollisionMessage> _hits = [];
    private readonly IDisposable _subscription;
    private readonly PlayerTuning _t;

    public bool IsEnabled { get; set; } = true;

    public HazardResponseSystem(World world, PlayerTuning tuning)
    {
        _world = world;
        _players = world.GetEntities().With<PlayerStateComponent>().With<HealthComponent>().AsSet();
        _subscription = world.Subscribe<CollisionMessage>(On);
        _t = tuning;
    }

    private void On(in CollisionMessage message)
    {
        if (message.Layer == CollisionLayers.Hazard) _hits.Add(message);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled || _hits.Count == 0)
        {
            _hits.Clear();
            return;
        }

        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();
            if (s.InvulnTimer > 0) continue;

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

            var health = player.Get<HealthComponent>();
            health.Current -= _t.ThornDamage;
            Logger.Info($"Thorns! -{_t.ThornDamage} HP → {Math.Max(0, health.Current)}.");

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
