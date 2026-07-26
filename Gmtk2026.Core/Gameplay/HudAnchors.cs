using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Where HUD widgets currently sit, in HUD pixels — shared state in the manner of <c>StatusLine</c>, for
/// the cases where something OUTSIDE the HUD has to aim at it.
///
/// <para>Only one so far: a collected coin flies to the counter's coin icon, and that icon moves as the
/// number's digit count changes. The flight cannot hardcode the target without silently drifting off the
/// icon the first time the player passes 9 coins, and reaching into <c>StatsHudSystem</c> for it would
/// couple a gameplay system to a HUD system. The widget publishes where it is; whoever needs it reads.</para>
/// </summary>
public sealed class HudAnchors
{
    /// <summary>Centre of the coin icon beside the counter. Written by <c>StatsHudSystem</c>.</summary>
    public Vector2 CoinIcon = new(60, 70);

    /// <summary>Centre of each flame slot, at REST — written once by <c>LifeHudSystem</c>, which owns the
    /// row's layout. A collected fire flies to the slot it will light.
    ///
    /// <para>Resting centres on purpose: the row juddes sideways when a heal is refused, and a flame in
    /// flight aiming at the live position would chase a moving target for the last 100ms of its
    /// trip.</para></summary>
    public Vector2[] FlameSlots = [];

    /// <summary>The slot a flame at <paramref name="index"/> should land on, falling back to the row's
    /// start so a flight can never aim at (0,0) if the HUD has not built its rows yet.</summary>
    public Vector2 FlameSlot(int index) =>
        FlameSlots.Length == 0 ? new Vector2(36, 66)
            : FlameSlots[System.Math.Clamp(index, 0, FlameSlots.Length - 1)];
}
