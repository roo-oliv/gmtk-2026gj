using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>One speck of a <c>ParticleBurst</c>: a velocity, a fuse, and nothing else. No collider, no
/// ground probe, no interaction — it flies, fades and is gone.</summary>
public sealed class ParticleComponent(Vector2 velocity, float seconds, Color tint)
{
    public Vector2 Velocity = velocity;
    public float Remaining = seconds;
    public readonly float Total = seconds;

    /// <summary>The burst's colour at full strength. The fade scales THIS rather than the sprite's
    /// current colour, which would compound every frame and blink the speck out in three.</summary>
    public readonly Color Tint = tint;
}
