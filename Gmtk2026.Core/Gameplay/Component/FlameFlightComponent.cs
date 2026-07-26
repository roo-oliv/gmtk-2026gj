using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>One blue speck on its way from a collected fire to its HUD slot (<c>FlameFlightSystem</c>).
/// Runtime-only, never serialized.
///
/// <para>A collected flame is a HANDFUL of these, not one sprite: they leave together, spread slightly,
/// and land staggered, which reads as the fire being drawn into the meter rather than an icon sliding
/// there. Exactly one speck in the handful carries <see cref="Credits"/> — the last to arrive — so the
/// slot lights when the stream finishes and the count cannot be incremented several times.</para></summary>
public sealed class FlameFlightComponent(
    Vector2 from, Vector2 to, float total, float delay, float spread, bool credits)
{
    public Vector2 From = from;
    public Vector2 To = to;

    /// <summary>Seconds of travel once <see cref="Delay"/> has elapsed.</summary>
    public float Total = total;

    /// <summary>Seconds before this speck sets off — what staggers the handful into a stream.</summary>
    public float Delay = delay;

    /// <summary>Sideways offset at the middle of the path, in HUD pixels; signed, so specks fan out to
    /// both sides of the line.</summary>
    public float Spread = spread;

    /// <summary>Whether arriving credits the flame. True on exactly one speck per collected fire.</summary>
    public bool Credits = credits;

    public float Elapsed;
}
