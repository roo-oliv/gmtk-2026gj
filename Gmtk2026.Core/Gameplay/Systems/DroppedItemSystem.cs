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
/// Items lying in the world (dropped from the inventory): walking over one picks it back up after
/// its short drop delay — the drop is a real decision, not a toggle, but nothing is lost forever.
/// Picking one up auto-opens the inventory (any item gain does). All dropped items evaporate on
/// run reset.
/// </summary>
public sealed class DroppedItemSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly EntitySet _drops;
    private readonly PlayerTuning _t;
    private readonly StatusLine _status;
    private readonly PauseGate _pause;
    private readonly IDisposable _resetSubscription;
    private readonly List<Entity> _collected = [];
    private bool _clearRequested;

    public bool IsEnabled { get; set; } = true;

    public DroppedItemSystem(World world, PlayerTuning tuning, StatusLine status, PauseGate pause)
    {
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .AsSet();
        _drops = world.GetEntities().With<DroppedItemComponent>().With<TransformComponent>().AsSet();
        _t = tuning;
        _status = status;
        _pause = pause;
        _resetSubscription = world.Subscribe<RunReset>(OnReset);
    }

    private void OnReset(in RunReset _) => _clearRequested = true;

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            foreach (var drop in _drops.GetEntities()) _collected.Add(drop);
            foreach (var drop in _collected) drop.Dispose();
            _collected.Clear();
        }
        if (!IsEnabled) return;

        foreach (var player in _players.GetEntities())
        {
            var pos = player.Get<TransformComponent>().Position;
            var loadout = player.Get<PlayerLoadoutComponent>();

            foreach (var drop in _drops.GetEntities())
            {
                var item = drop.Get<DroppedItemComponent>();
                if (state.TotalTime < item.PickupAt) continue;
                if (Vector2.DistanceSquared(pos, drop.Get<TransformComponent>().Position) >
                    _t.ItemPickupRadius * _t.ItemPickupRadius) continue;

                loadout.Carried.Add(item.Item);
                loadout.Recompute();
                _pause.MenuOpen = true; // new item → auto-open the inventory (time freezes)
                _status.Show($"PICKED UP {item.Item.Name} [{item.Item.Tier}]"); // stats live on the menu
                Logger.Info($"Picked up {item.Item.Name} [{item.Item.Tier}] — power x{loadout.DamageMultiplier:0.00}. " +
                            "Inventory auto-opened.");
                _collected.Add(drop);
            }

            foreach (var drop in _collected) drop.Dispose();
            _collected.Clear();
            return;
        }
    }

    public void Dispose()
    {
        _resetSubscription.Dispose();
        _players.Dispose();
        _drops.Dispose();
    }
}
