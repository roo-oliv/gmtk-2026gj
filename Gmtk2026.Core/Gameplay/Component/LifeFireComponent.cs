using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>A blue flame shed by a dying enemy (<c>DebrisSystem</c>): it drifts a short way along the
/// attacker→enemy vector (no gravity), then floats in place with a gentle bob until the player touches it
/// and it joins her carried stock. Runtime-only, never serialized.
///
/// <para>It carries its own WORTH rather than deferring to tuning, so a fatter flame is a spawn-site
/// decision and not a global one. Picking it up no longer heals — four of them buy a heart
/// (<c>FlameHealSystem</c>).</para></summary>
public sealed class LifeFireComponent(int flames, Vector2 drift, float bobPhase)
{
    /// <summary>Flames this pickup adds to the carried stock.</summary>
    public int Flames = flames;
    public Vector2 Drift = drift; // decays to zero — then the fire just floats
    public float BobPhase = bobPhase;
}
