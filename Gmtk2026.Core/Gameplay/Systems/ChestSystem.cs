using System;
using System.Collections.Generic;
using System.Linq;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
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
///
/// <para><b>A deeper world does not hold MORE chests, it holds better ones</b> (<c>WorldProgress.LootBonus</c>,
/// passed to <c>Items.Roll</c>). The budget is a pacing decision — how often she stops, and what a coin is
/// worth — and that should not drift as the ladder climbs; what has to keep up with enemies that compound is
/// the quality of what is inside, which is the one dial that answers a harder world without changing how the
/// world is walked.</para>
/// </summary>
public sealed class ChestSystem : ISystem<GameState>
{
    // ~20% more chests than the original 3/5/10, and DEARER to match: more chests with the same prices just
    // makes coins meaningless, so the extra supply is paid for out of a bigger wallet requirement. The enemy
    // count is what funds it — roughly 290 spawns, each paying per hit.
    private const int HighCount = 4, MediumCount = 6, LowCount = 12;
    private const int HighCost = 34, MediumCost = 17, LowCost = 7;

    private readonly World _world;
    private readonly EntitySet _spots;
    private readonly EntitySet _players;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;
    private readonly StatusLine _status;
    private readonly PauseGate _pause;
    private readonly WorldProgress _progress;
    private readonly IDisposable _resetSubscription;
    private readonly Func<string, Texture2D> _resolveTexture;
    private Random _rng;
    private bool _dealt;

    public bool IsEnabled { get; set; } = true;

    public ChestSystem(World world, GameInputs inputs, PlayerTuning tuning, StatusLine status,
        PauseGate pause, Func<string, Texture2D> resolveTexture, WorldProgress? progress = null)
    {
        _world = world;
        _progress = progress ?? new WorldProgress();
        _resolveTexture = resolveTexture;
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
                // Surplus spot this run: no chest here. Hide it rather than skin it — the marker entity
                // stays so the next deal can use it.
                spot.Remove<ChestComponent>();
                spot.Remove<SpriteAnimationComponent>();
                if (spot.Has<SpriteInfoComponent>())
                {
                    ref var hidden = ref spot.Get<SpriteInfoComponent>();
                    hidden.Color = Color.Transparent;
                }
                continue;
            }

            spot.Set(new ChestComponent(tier, cost));
            Skin(spot, tier, ChestSprites.LockedFrame);
            dealtCount++;
        }

        _dealt = true;
        // Positions at Debug: chest placement is the one thing about a run you cannot see from a
        // screenshot (a chest three rooms away is invisible), and "why is there no chest near me" is
        // otherwise unanswerable.
        foreach (var spot in spots)
            if (spot.Has<ChestComponent>())
                Logger.Debug($"[chest] {spot.Get<ChestComponent>().Tier} " +
                             $"({spot.Get<ChestComponent>().Cost} coins) at {spot.Get<TransformComponent>().Position}");
        Logger.Info($"Chests dealt: {dealtCount} across {spots.Count} spots " +
                    $"({HighCount}H/{MediumCount}M/{LowCount}L budget, world {_progress.Number} " +
                    $"rolling at +{_progress.LootBonus:0.00} luck).");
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
                var dist = Vector2.Distance(pos, ChestAnchor(spot));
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
            Unlock(best, chest.Tier);
            _world.Publish(new ChestOpened(best.Get<TransformComponent>().Position, chest.Tier, best));

            var item = Items.Roll(chest.Tier, _rng, _progress.LootBonus);
            loadout.Carried.Add(item);
            loadout.Recompute();
            _world.Publish(new ItemGranted(item));
            // Freeze NOW, show the inventory LATER: the world stops on the spot, the lock breaks off and
            // the lid swings in full view, and only then does the panel come up — on the Inventory tab,
            // where the item that just landed is.
            _pause.BeginCeremony(ChestSprites.UnlockSeconds, MenuTab.Inventory);
            _status.Show($"GOT {item.Name} — {Items.RankName(item.Rank)}"); // stats live on the menu that follows
            Logger.Info($"Chest ({chest.Tier}) opened for {chest.Cost}: {item.Name} [{Items.RankName(item.Rank)}] " +
                        $"— power x{loadout.DamageMultiplier:0.00}, coins {loadout.Coins}. " +
                        "inventory opens after the unlock plays.");
            return;
        }
    }

    /// <summary>The point the activation region measures from: the chest's BASE, not its transform. The
    /// region is therefore centred on the chest horizontally and starts at its bottom vertically.</summary>
    private static Vector2 ChestAnchor(Entity spot) =>
        spot.Get<TransformComponent>().Position + new Vector2(0, ChestSprites.BaseOffset);

    /// <summary>
    /// Skins a dealt spot with its tier's chest art at a FIXED frame — locked when dealt, opened when the
    /// run already opened it. The marker's placeholder quad is replaced outright: source rect, size and
    /// origin all come from <c>ChestSprites</c>, and the tint goes back to white so the art shows its own
    /// colours instead of the tier colour the quad used to encode (the material now says the tier).
    /// </summary>
    private void Skin(Entity spot, char tier, int frame)
    {
        if (!spot.Has<SpriteInfoComponent>()) return;
        ref var sprite = ref spot.Get<SpriteInfoComponent>();
        sprite.AssetKey = ChestSprites.Key(tier);
        sprite.SpriteSheet = _resolveTexture(ChestSprites.Key(tier));
        sprite.Source = ChestSprites.CellRect(frame);
        sprite.Size = new Vector2(ChestSprites.CellWidth, ChestSprites.CellHeight);
        sprite.Origin = ChestSprites.Origin;
        sprite.Color = Color.White;
        spot.Remove<SpriteAnimationComponent>();   // a dealt chest is a still frame until it is unlocked
    }

    /// <summary>Plays the unlock strip once. <c>Loop = false</c> means the system holds the last frame and
    /// stops on its own, so "opened" needs no follow-up state — and a chest reloaded as already-open is
    /// simply skinned to the last frame instead (see <see cref="Skin"/>).</summary>
    private void Unlock(Entity spot, char tier)
    {
        if (!spot.Has<SpriteInfoComponent>()) return;
        Skin(spot, tier, ChestSprites.OpenedFrame);
        spot.Set(new SpriteAnimationComponent
        {
            Frames = ChestSprites.Clip(tier),
            DefaultFrameDuration = ChestSprites.FrameSeconds,
            Loop = false,
        });
    }

    public void Dispose()
    {
        _resetSubscription.Dispose();
        _spots.Dispose();
        _players.Dispose();
    }
}
