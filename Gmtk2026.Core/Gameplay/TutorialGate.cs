namespace Gmtk2026.Gameplay;

/// <summary>
/// Whether the player is still inside the tutorial — shared state, in the manner of <c>StatusLine</c> and
/// <c>HudAnchors</c>, for the several systems that must behave differently before she has left it.
///
/// <para><b>The run is not ARMED until she crosses the one-way platform.</b> Before that the countdown does
/// not appear or tick and enemies do not notice her: a tutorial you can fail, on a clock, while something
/// chases you, is not a tutorial. Crossing is the starting gun, and it is a POSITION rather than a trigger
/// volume so there is nothing to walk around.</para>
///
/// <para>One-way by construction: <see cref="Crossed"/> is set once and only a run reset clears it, because
/// the platform she crossed cannot be re-entered from above anyway.</para>
/// </summary>
public sealed class TutorialGate
{
    /// <summary>World Y of the exit plate's top, or <see cref="float.MinValue"/> when there is no tutorial
    /// (a hand-authored scene, say) — in which case the run is armed from the start.</summary>
    public float ExitY = float.MinValue;

    /// <summary>She has passed above the exit.</summary>
    public bool Crossed;

    /// <summary>Whether the tutorial is still holding the run back.</summary>
    public bool Holding => ExitY > float.MinValue && !Crossed;

    public void Reset()
    {
        Crossed = false;
    }
}
