using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>A red life fire prised out of an enemy by a slash (<c>AttackSystem</c>, one per
/// <c>PlayerTuning.LifeFireHitsPerDrop</c> connecting hits): it drifts a short way along the
/// attacker→enemy vector (no gravity), then floats in place with a gentle bob until the player
/// touches it and it burns back into her meter as one point. Runtime-only, never serialized.</summary>
public sealed class LifeFireComponent(float heal, Vector2 drift, float bobPhase)
{
    /// <summary>Life points this fire restores — one red fire's worth.</summary>
    public float Heal = heal;
    public Vector2 Drift = drift; // decays to zero — then the fire just floats
    public float BobPhase = bobPhase;
}
