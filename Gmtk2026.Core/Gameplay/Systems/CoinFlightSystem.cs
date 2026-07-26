using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Flies a collected coin from where it was picked up to the HUD counter, and credits the wallet when it
/// ARRIVES. The number going up is the end of the animation rather than the start of it, which is what makes
/// the coin feel like it was actually banked.
///
/// <para><b>The coin changes render target at pickup, not here.</b> <c>DebrisSystem</c> converts the world
/// position through the camera transform and moves the sprite onto the HUD target (see
/// <c>DebrisSystem.LaunchFlight</c>); this system only interpolates in HUD pixels. Doing it that way is what
/// keeps the coin from sliding sideways mid-flight as the camera carries on following the player — a
/// world-space flight would have to fight the camera every frame to hit a screen-space target.</para>
///
/// <para><b>The path arcs.</b> A straight line to the corner reads as a UI tween; lifting the middle of the
/// path makes it read as a thrown coin. The arc is a fixed lift perpendicular to nothing in particular —
/// just upward in screen space, which is the direction that looks thrown regardless of where the coin
/// started.</para>
///
/// <para>The destination is re-read every frame from <see cref="HudAnchors"/>: the icon shifts when the
/// counter gains a digit, and a coin in flight should land on the icon's new home rather than where it used
/// to be.</para>
/// </summary>
public sealed class CoinFlightSystem : ISystem<GameState>
{
    /// <summary>How high the arc lifts at its midpoint, in HUD pixels.</summary>
    private const float ArcLift = 46f;

    /// <summary>Arrival tolerance. The coin is removed when it is within this of the icon, so the last
    /// sub-pixel of the tween does not hold the counter back.</summary>
    private const float ArrivalSlack = 2f;

    private readonly World _world;
    private readonly EntitySet _flights;
    private readonly EntitySet _players;
    private readonly HudAnchors _anchors;
    private readonly List<Entity> _arrived = [];
    private readonly List<IDisposable> _subscriptions = [];
    private bool _clearRequested;

    public bool IsEnabled { get; set; } = true;

    public CoinFlightSystem(World world, HudAnchors anchors)
    {
        _world = world;
        _anchors = anchors;
        _flights = world.GetEntities().With<CoinFlightComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities().With<PlayerLoadoutComponent>().AsSet();
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) => _clearRequested = true));
    }

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            // A reset wipes coins in flight WITHOUT crediting them: the run they belonged to is over.
            foreach (var coin in _flights.GetEntities()) _arrived.Add(coin);
            foreach (var coin in _arrived) if (coin.IsAlive) coin.Dispose();
            _arrived.Clear();
        }
        if (!IsEnabled) return;

        var credited = 0;
        foreach (var coin in _flights.GetEntities())
        {
            var flight = coin.Get<CoinFlightComponent>();
            flight.To = _anchors.CoinIcon;
            flight.Elapsed += state.Time;

            var t = Math.Clamp(flight.Elapsed / flight.Total, 0f, 1f);
            // Ease out, so the coin leaves fast and settles onto the icon.
            var eased = 1f - (1f - t) * (1f - t);
            var position = Vector2.Lerp(flight.From, flight.To, eased);
            // A parabola that is zero at both ends and ArcLift at the middle.
            position.Y -= ArcLift * 4f * t * (1f - t);

            ref var transform = ref coin.Get<TransformComponent>();
            transform.Position = new Vector2(MathF.Round(position.X), MathF.Round(position.Y));

            if (t < 1f && Vector2.Distance(position, flight.To) > ArrivalSlack) continue;
            credited += flight.Value;
            _arrived.Add(coin);
        }

        if (_arrived.Count == 0) return;

        foreach (var coin in _arrived) if (coin.IsAlive) coin.Dispose();
        _arrived.Clear();

        if (credited <= 0) return;
        foreach (var player in _players.GetEntities())
        {
            var loadout = player.Get<PlayerLoadoutComponent>();
            loadout.Coins += credited;
            Logger.Debug($"Coin(s) banked: +{credited} — {loadout.Coins} total.");
            return;
        }
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _flights.Dispose();
        _players.Dispose();
    }
}
