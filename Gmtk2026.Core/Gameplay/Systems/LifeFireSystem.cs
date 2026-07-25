using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The blue life fires enemies shed WHEN THEY DIE (<c>AttackSystem</c> spawns one per kill): each
/// drifts a short way along the attacker→enemy vector, decelerating to a stop — no gravity, it just
/// floats there with a gentle bob. Touching one burns it back into the meter as one life point; at
/// full life fires are left floating for later. All fires go out on run reset.
///
/// <para>Dropping only on death is the economy: finishing a fight pays, and walking away from a
/// wounded enemy pays nothing.</para>
/// </summary>
public sealed class LifeFireSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly EntitySet _fires;
    private readonly PlayerTuning _t;
    private readonly IDisposable _resetSubscription;
    private readonly List<Entity> _collected = [];
    private bool _clearRequested;

    public bool IsEnabled { get; set; } = true;

    public LifeFireSystem(World world, PlayerTuning tuning)
    {
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<HealthComponent>()
            .With<TransformComponent>()
            .AsSet();
        _fires = world.GetEntities().With<LifeFireComponent>().With<TransformComponent>().AsSet();
        _t = tuning;
        _resetSubscription = world.Subscribe<RunReset>(OnReset);
    }

    private void OnReset(in RunReset _) => _clearRequested = true;

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            foreach (var fire in _fires.GetEntities()) _collected.Add(fire);
            foreach (var fire in _collected) fire.Dispose();
            _collected.Clear();
        }
        if (!IsEnabled) return;
        var dt = state.Time;

        foreach (var fire in _fires.GetEntities())
        {
            var f = fire.Get<LifeFireComponent>();
            var transform = fire.Get<TransformComponent>();

            // Drift out, decelerate to a float; then only the bob remains (a sine VELOCITY, so the
            // settled position oscillates a few px without storing a rest anchor).
            var bob = new Vector2(0, MathF.Sin(state.TotalTime * 2.6f + f.BobPhase) * 12f);
            transform.Position += (f.Drift + bob) * dt;
            f.Drift = MoveToward(f.Drift, Vector2.Zero, _t.LifeFireDriftDecel * dt);
        }

        foreach (var player in _players.GetEntities())
        {
            var health = player.Get<HealthComponent>();
            if (health.Current >= health.Max) return; // full life — leave the fires floating for later

            var pos = player.Get<TransformComponent>().Position;
            foreach (var fire in _fires.GetEntities())
            {
                if (Vector2.DistanceSquared(pos, fire.Get<TransformComponent>().Position) >
                    _t.LifeFirePickupRadius * _t.LifeFirePickupRadius) continue;

                var heal = Math.Min(fire.Get<LifeFireComponent>().Heal, health.Max - health.Current);
                health.Current += heal;
                Logger.Info($"Life fire collected (+{heal:0.#} → {health.Current:0} points).");
                _collected.Add(fire);
                if (health.Current >= health.Max) break;
            }

            foreach (var fire in _collected) fire.Dispose();
            _collected.Clear();
            return;
        }
    }

    private static Vector2 MoveToward(Vector2 value, Vector2 target, float maxDelta)
    {
        var to = target - value;
        var dist = to.Length();
        return dist <= maxDelta || dist < 1e-5f ? target : value + to / dist * maxDelta;
    }

    public void Dispose()
    {
        _resetSubscription.Dispose();
        _players.Dispose();
        _fires.Dispose();
    }
}
