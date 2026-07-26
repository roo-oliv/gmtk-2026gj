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
}
