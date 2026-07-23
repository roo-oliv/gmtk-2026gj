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
/// The life blobs enemies shed when a slash connects (<c>AttackSystem</c> spawns them): each
/// drifts a short way along the attacker→enemy vector, decelerating to a stop — no gravity, it
/// just floats there with a gentle bob. Touching one heals a little; at full HP blobs are left
/// floating for later. All blobs evaporate on run reset.
/// </summary>
public sealed class HealBlobSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly EntitySet _blobs;
    private readonly PlayerTuning _t;
    private readonly IDisposable _resetSubscription;
    private readonly List<Entity> _collected = [];
    private bool _clearRequested;

    public bool IsEnabled { get; set; } = true;

    public HealBlobSystem(World world, PlayerTuning tuning)
    {
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<HealthComponent>()
            .With<TransformComponent>()
            .AsSet();
        _blobs = world.GetEntities().With<HealBlobComponent>().With<TransformComponent>().AsSet();
        _t = tuning;
        _resetSubscription = world.Subscribe<RunReset>(OnReset);
    }

    private void OnReset(in RunReset _) => _clearRequested = true;

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            foreach (var blob in _blobs.GetEntities()) _collected.Add(blob);
            foreach (var blob in _collected) blob.Dispose();
            _collected.Clear();
        }
        if (!IsEnabled) return;
        var dt = state.Time;

        foreach (var blob in _blobs.GetEntities())
        {
            var b = blob.Get<HealBlobComponent>();
            var transform = blob.Get<TransformComponent>();

            // Drift out, decelerate to a float; then only the bob remains (a sine VELOCITY, so the
            // settled position oscillates a few px without storing a rest anchor).
            var bob = new Vector2(0, MathF.Sin(state.TotalTime * 2.6f + b.BobPhase) * 12f);
            transform.Position += (b.Drift + bob) * dt;
            b.Drift = MoveToward(b.Drift, Vector2.Zero, _t.HealBlobDecel * dt);
        }

        foreach (var player in _players.GetEntities())
        {
            var health = player.Get<HealthComponent>();
            if (health.Current >= health.Max) return; // full HP — leave blobs floating for later

            var pos = player.Get<TransformComponent>().Position;
            foreach (var blob in _blobs.GetEntities())
            {
                if (Vector2.DistanceSquared(pos, blob.Get<TransformComponent>().Position) >
                    _t.HealBlobPickupRadius * _t.HealBlobPickupRadius) continue;

                var heal = Math.Min(blob.Get<HealBlobComponent>().Heal, health.Max - health.Current);
                health.Current += heal;
                Logger.Info($"Heal blob +{heal:0.#} HP → {health.Current:0}.");
                _collected.Add(blob);
                if (health.Current >= health.Max) break;
            }

            foreach (var blob in _collected) blob.Dispose();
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
        _blobs.Dispose();
    }
}
