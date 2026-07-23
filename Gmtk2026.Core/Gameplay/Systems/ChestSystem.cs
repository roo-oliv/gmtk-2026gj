using System;
using System.Collections.Generic;
using System.Linq;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The chest economy. At world start (and every reset) the world's chest budget — 3 high, 5
/// medium, 10 low — is dealt semi-randomly across the scene-authored candidate spots
/// (<c>ChestSpawnComponent</c>): spot positions are fixed, which tier lands where is rolled
/// (seeded by <c>MONODREAMS_SEED</c> when set, for deterministic replays). Opening costs coins
/// (E within reach): high chests roll A/S items, medium B/C, low D/E — the item goes straight to
/// the loadout (power up, speed down) and the inventory menu auto-opens (time freezes) so the new
/// tradeoff can be assessed on the spot.
/// </summary>
public sealed class ChestSystem : ISystem<GameState>
{
    private const int HighCount = 3, MediumCount = 5, LowCount = 10;
    private const int HighCost = 25, MediumCost = 12, LowCost = 5;

    private readonly EntitySet _spots;
    private readonly EntitySet _players;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;
    private readonly StatusLine _status;
    private readonly PauseGate _pause;
    private readonly IDisposable _resetSubscription;
    private Random _rng;
    private bool _dealt;

    public bool IsEnabled { get; set; } = true;

    public ChestSystem(World world, GameInputs inputs, PlayerTuning tuning, StatusLine status, PauseGate pause)
    {
        _spots = world.GetEntities().With<ChestSpawnComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .AsSet();
        _inputs = inputs;
        _t = tuning;
        _status = status;
        _pause = pause;
        _rng = MakeRng();
        _resetSubscription = world.Subscribe<RunReset>(OnReset);
    }

    private static Random MakeRng()
    {
        var env = MonoDreams.Platform.PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_SEED");
        return int.TryParse(env, out var seed) ? new Random(seed) : new Random();
    }

    private void OnReset(in RunReset _) => _dealt = false; // re-deal on the next update

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        if (!_dealt) Deal();

        if (_inputs.Interact.JustPressed()) TryOpenNearest();
    }

    /// <summary>Deals the tier budget across the candidate spots (sorted by position for a
    /// deterministic base order, then shuffled).</summary>
    private void Deal()
    {
        var spots = _spots.GetEntities().ToArray()
            .OrderBy(e => e.Get<TransformComponent>().Position.X)
            .ThenBy(e => e.Get<TransformComponent>().Position.Y)
            .ToList();
        if (spots.Count == 0) return;

        for (var i = spots.Count - 1; i > 0; i--)
        {
            var j = _rng.Next(i + 1);
            (spots[i], spots[j]) = (spots[j], spots[i]);
        }

        var dealtCount = 0;
        for (var i = 0; i < spots.Count; i++)
        {
            var spot = spots[i];
            char tier;
            int cost;
            if (i < HighCount) (tier, cost) = ('H', HighCost);
            else if (i < HighCount + MediumCount) (tier, cost) = ('M', MediumCost);
            else if (i < HighCount + MediumCount + LowCount) (tier, cost) = ('L', LowCost);
            else
            {
                // Surplus spot this run: no chest here.
                spot.Remove<ChestComponent>();
                Tint(spot, Color.Transparent);
                continue;
            }

            spot.Set(new ChestComponent(tier, cost));
            Tint(spot, TierColor(tier));
            dealtCount++;
        }

        _dealt = true;
        Logger.Info($"Chests dealt: {dealtCount} across {spots.Count} spots (3H/5M/10L budget).");
    }

    private void TryOpenNearest()
    {
        foreach (var player in _players.GetEntities())
        {
            var pos = player.Get<TransformComponent>().Position;
            Entity best = default;
            var bestDist = _t.InteractRadius;

            foreach (var spot in _spots.GetEntities())
            {
                if (!spot.Has<ChestComponent>() || spot.Get<ChestComponent>().Opened) continue;
                var dist = Vector2.Distance(pos, spot.Get<TransformComponent>().Position);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = spot;
                }
            }
            if (best == default) return;

            var chest = best.Get<ChestComponent>();
            var loadout = player.Get<PlayerLoadoutComponent>();
            if (loadout.Coins < chest.Cost)
            {
                _status.Show($"CHEST NEEDS {chest.Cost} COINS (YOU HAVE {loadout.Coins})");
                Logger.Info($"Chest ({chest.Tier}) refused: costs {chest.Cost}, wallet {loadout.Coins}.");
                return;
            }

            loadout.Coins -= chest.Cost;
            chest.Opened = true;
            Tint(best, Palette.ChestOpened);

            var item = Items.Roll(chest.Tier, _rng);
            loadout.Carried.Add(item);
            loadout.Recompute();
            _pause.MenuOpen = true; // new item → auto-open the inventory (time freezes)
            _status.Show($"GOT {item.Name} [{item.Tier}]"); // stats live on the auto-opened menu
            Logger.Info($"Chest ({chest.Tier}) opened for {chest.Cost}: {item.Name} [{item.Tier}] " +
                        $"— power x{loadout.DamageMultiplier:0.00}, speed {loadout.SpeedFactor:P0}, coins {loadout.Coins}. " +
                        "Inventory auto-opened.");
            return;
        }
    }

    private static Color TierColor(char tier) => tier switch
    {
        'H' => Palette.ChestHigh,
        'M' => Palette.ChestMedium,
        _ => Palette.ChestLow,
    };

    private static void Tint(Entity spot, Color color)
    {
        if (!spot.Has<SpriteInfoComponent>()) return;
        ref var sprite = ref spot.Get<SpriteInfoComponent>();
        sprite.Color = color;
    }

    public void Dispose()
    {
        _resetSubscription.Dispose();
        _spots.Dispose();
        _players.Dispose();
    }
}
