namespace Gmtk2026.Gameplay.Component;

/// <summary>Hit points for anything that can take sword or contact damage (player and enemies).
/// Runtime-only, never serialized.
///
/// <para><b>For the player the unit is a HEART</b> — five of them, drawn as the beating heart row by
/// <c>LifeHudSystem</c>, and every touch that hurts her costs a whole one. <see cref="Current"/> is
/// therefore kept WHOLE for the player. Enemy pools are on their own scale and may be fractional;
/// nothing draws them.</para>
///
/// <para>Fires used to BE this pool (one blue fire per point). They are now a separate, spendable stock
/// on <c>PlayerLoadoutComponent.Flames</c> that buys hearts back through <c>FlameHealSystem</c>, so
/// health and the resource that restores it are two numbers instead of one.</para></summary>
public sealed class HealthComponent(float max)
{
    public float Max = max;
    public float Current = max;
}
