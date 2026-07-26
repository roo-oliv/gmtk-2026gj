using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// A collected coin on its way to the HUD counter. From the moment this lands on a coin the piece is no
/// longer debris and no longer collectable — it is an animation with a destination.
///
/// <para>Positions are in HUD pixels: the coin is converted out of world space at pickup (through the
/// camera transform) and moved on the HUD target from there, so it does not slide around as the camera
/// keeps following the player mid-flight.</para>
///
/// <para><see cref="Value"/> rides along because the wallet is credited on ARRIVAL, not on pickup — the
/// number going up is the end of the animation, not the start of it.</para>
/// </summary>
public sealed class CoinFlightComponent(Vector2 from, Vector2 to, float seconds, int value)
{
    public readonly Vector2 From = from;
    public Vector2 To = to;
    public readonly float Total = seconds;
    public readonly int Value = value;
    public float Elapsed;
}
