using System;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Component;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Pushes the loadout's two INTEGER stats onto the components that own them: max hearts onto
/// <c>HealthComponent.Max</c>, and flame capacity onto <c>PlayerLoadoutComponent.FlameCapacity</c>.
///
/// <para><b>Why these two need a system when the other stats do not.</b> Damage, speed, crit and the rest are
/// read straight off the loadout at the moment they matter, so they need no propagation. Hearts and flame
/// slots are POOLS: they live on another component, they are drawn as a row of icons, and they have a CURRENT
/// value that has to move sensibly when the maximum does. That is behaviour, and behaviour belongs in a
/// system.</para>
///
/// <para><b>A new max heart is GRANTED, not just unlocked.</b> Picking up "+1 max heart" and finding the new
/// slot empty is a trap disguised as an upgrade — you paid for a chest and got homework. So the delta is
/// added to the current value too, which also means the item is never a downgrade at full health. Losing the
/// item (dropping it) takes the max back down and clamps current with it.</para>
///
/// <para>Reconciled every frame rather than on an event: it is two comparisons, it cannot drift, and it
/// covers every way the inventory can change (chest, pickup, drop, run reset) without any of them having to
/// remember to call it.</para>
/// </summary>
public sealed class PlayerStatsSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly PlayerTuning _t;

    public bool IsEnabled { get; set; } = true;

    public PlayerStatsSystem(World world, PlayerTuning tuning)
    {
        _t = tuning;
        _players = world.GetEntities()
            .With<HealthComponent>()
            .With<PlayerLoadoutComponent>()
            .With<PlayerStateComponent>()
            .AsSet();
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        foreach (var player in _players.GetEntities())
        {
            var health = player.Get<HealthComponent>();
            var loadout = player.Get<PlayerLoadoutComponent>();

            // Flat first, THEN the multiplier, THEN rounded UP: a pool is a row of whole icons, so the
            // ceiling is what makes "+30% max hearts" mean something on a pool of five rather than nothing.
            var wantHearts = MathF.Max(1f,
                MathF.Ceiling((_t.PlayerMaxHealth + loadout.BonusHearts) * loadout.HeartMultiplier));
            if (Math.Abs(wantHearts - health.Max) > 0.001f)
            {
                var delta = wantHearts - health.Max;
                health.Max = wantHearts;
                // Grant the gain; on a loss, clamp rather than subtract, so dropping an item you were not
                // yet using does not cost you a heart you already had.
                health.Current = delta > 0f
                    ? MathF.Min(wantHearts, health.Current + delta)
                    : MathF.Min(health.Current, wantHearts);
                Logger.Info($"Max hearts now {wantHearts:0} (items {loadout.BonusHearts:+0;-0;0}) — " +
                            $"at {health.Current:0}.");
            }

            var wantFlames = Math.Max(1,
                (int)MathF.Ceiling((_t.MaxFlames + loadout.BonusFlames) * loadout.FlameMultiplier));
            if (loadout.FlameCapacity != wantFlames)
            {
                loadout.FlameCapacity = wantFlames;
                loadout.Flames = Math.Min(loadout.Flames, wantFlames);
                Logger.Info($"Flame capacity now {wantFlames} (items {loadout.BonusFlames:+0;-0;0}).");
            }
            return;
        }
    }

    public void Dispose() => _players.Dispose();
}
