namespace Gmtk2026.Gameplay.Component;

/// <summary>Hit points for anything that can take sword or contact damage (player and enemies).
/// Runtime-only, never serialized.
///
/// <para>The unit is a <b>LIFE POINT = one red fire</b>; a blue fire is two of them
/// (<c>PlayerTuning.LifePointsPerFire</c>), and the player's whole pool is 10 points — five blue
/// fires, drawn as fires by <c>LifeHudSystem</c>. The player's <see cref="Current"/> is therefore
/// kept WHOLE (every damage and heal that touches her is an integer count of fires); enemy pools
/// are on the same scale but may be fractional — nothing draws them.</para></summary>
public sealed class HealthComponent(float max)
{
    public float Max = max;
    public float Current = max;
}
