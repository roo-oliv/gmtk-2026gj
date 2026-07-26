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
/// floats there with a gentle bob. Touching one adds it to the carried FLAME STOCK
/// (<c>PlayerLoadoutComponent.Flames</c>); with the stock full they are left floating for later. All
/// fires go out on run reset.
///
/// <para>Dropping only on death is the economy: finishing a fight pays, and walking away from a
/// wounded enemy pays nothing.</para>
///
/// <para><b>A fire no longer heals on contact.</b> It is now the CURRENCY for healing — four of them,
/// burned by holding the heal key (<c>FlameHealSystem</c>), buy one heart back. Picking one up is
/// therefore always worth doing (it is stock, not a wasted overheal), which is why the only gate left
/// here is a full stock rather than full health.</para>
///
/// <para><b>Touching one does not credit it either.</b> This publishes <c>FlameCollected</c> and
/// <c>FlameFlightSystem</c> flies blue specks to the HUD slot, crediting on arrival — so the count going up
/// is the end of the animation. The cap therefore has to include flames still in the air.</para>
/// </summary>
public sealed class LifeFireSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly EntitySet _players;
    private readonly EntitySet _fires;
    private readonly PlayerTuning _t;
    private readonly IDisposable _resetSubscription;
    private readonly List<Entity> _collected = [];
    private bool _clearRequested;

    public bool IsEnabled { get; set; } = true;

    public LifeFireSystem(World world, PlayerTuning tuning)
    {
        _world = world;
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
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
            var loadout = player.Get<PlayerLoadoutComponent>();
            // Flames ALREADY IN FLIGHT count against the cap: they are not spendable yet, but they are
            // spoken for, and without this a player standing in a pile of fires collects past the cap and
            // the surplus lands on a slot that does not exist.
            if (loadout.Flames + loadout.FlamesInFlight >= loadout.FlameCapacity) return;

            var pos = player.Get<TransformComponent>().Position;
            foreach (var fire in _fires.GetEntities())
            {
                if (Vector2.DistanceSquared(pos, fire.Get<TransformComponent>().Position) >
                    _t.LifeFirePickupRadius * _t.LifeFirePickupRadius) continue;

                // The stock is NOT credited here — FlameFlightSystem does it when the specks reach the
                // slot, so the row lighting up is the end of the animation. The sound and the particles
                // belong to this moment; the count does not.
                var slot = loadout.Flames + loadout.FlamesInFlight;
                loadout.FlamesInFlight++;
                _world.Publish(new FlameCollected(fire.Get<TransformComponent>().Position, slot));
                Logger.Debug($"Flame collected — in flight to slot {slot}.");
                _collected.Add(fire);
                if (loadout.Flames + loadout.FlamesInFlight >= loadout.FlameCapacity) break;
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
