using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>One speck of a <c>ParticleBurst</c>: a velocity, a fuse, and nothing else. No collider, no
/// ground probe, no interaction — it flies, fades and is gone.</summary>
public sealed class ParticleComponent(Vector2 velocity, float seconds, Color tint,
    float gravityScale = 1f, float drag = 0f)
{
    public Vector2 Velocity = velocity;
    public float Remaining = seconds;
    public readonly float Total = seconds;

    /// <summary>How much of the system's fall this speck feels — 1 for debris, near 0 for a spark. See
    /// <c>ParticleBurst.GravityScale</c>.</summary>
    public readonly float GravityScale = gravityScale;

    /// <summary>Per-second velocity decay: 0 coasts, high values shoot-and-stop.</summary>
    public readonly float Drag = drag;

    /// <summary>The burst's colour at full strength. The fade scales THIS rather than the sprite's
    /// current colour, which would compound every frame and blink the speck out in three.</summary>
    public readonly Color Tint = tint;
}
