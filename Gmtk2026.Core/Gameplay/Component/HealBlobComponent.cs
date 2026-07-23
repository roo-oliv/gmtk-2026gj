using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>A little life blob shed by an enemy when a slash connects: it drifts a short way
/// along the attacker→enemy vector (no gravity), then floats in place with a gentle bob until
/// the player touches it to heal. Runtime-only, never serialized.</summary>
public sealed class HealBlobComponent(float heal, Vector2 drift, float bobPhase)
{
    public float Heal = heal;
    public Vector2 Drift = drift; // decays to zero — then the blob just floats
    public float BobPhase = bobPhase;
}
