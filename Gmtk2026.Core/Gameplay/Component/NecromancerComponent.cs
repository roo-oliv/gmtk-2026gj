using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// The Necromancer. One per world, standing in the central room, and the only way out of it.
///
/// <para><b>He is not an <c>EnemyComponent</c>.</b> He shares the contact damage and the swing hitbox with
/// the bestiary, but nothing else: he does not patrol, does not chase, is not culled by the countdown (he is
/// the one casting it), does not sleep outside the activation radius, and has a health pool two orders of
/// magnitude off a skeleton's. Bolting all of that onto the enemy brain as exceptions would have made every
/// branch in <c>EnemyBehaviorSystem</c> ask "unless it is the boss".</para>
///
/// <para><b>Regeneration is the fight's clock.</b> Five seconds without taking a hit and he starts clawing
/// health back, slowly — which turns "chip at him between dodges" into a race rather than a formality, and
/// means a player who runs away to heal comes back to a fight rather than to a finished one.</para>
/// </summary>
public sealed class NecromancerComponent
{
    public float Health;
    public float MaxHealth;

    /// <summary>Seconds since the last hit landed on him. <see cref="RegenDelaySeconds"/> resets it.</summary>
    public float SinceDamaged;

    /// <summary>Contact damage, in hearts, and the touch cooldown he shares with the bestiary.</summary>
    public float ContactDamage = 1f;

    /// <summary>Which attack pattern is running, and how far through it. Owned by
    /// <c>NecromancerAttackSystem</c>; nothing else should write these.</summary>
    public int Pattern;
    public float PatternTime;
    public float NextPatternAt;

    /// <summary>True once his health hits zero — the frame the world starts winding up to advance. Kept as a
    /// flag rather than disposing him on the spot, because the defeat ceremony still needs something to
    /// point a camera at.</summary>
    public bool Defeated;

    public float Fraction => MaxHealth <= 0f ? 0f : MathHelper.Clamp(Health / MaxHealth, 0f, 1f);

    /// <summary>Seconds of not being hit before he starts healing, and how much he claws back per second
    /// (as a fraction of his maximum). Slow enough to be a nudge rather than a wall.</summary>
    public const float RegenDelaySeconds = 5f;
    public const float RegenPerSecond = 0.03f;
}

/// <summary>
/// One of the Necromancer's flames — the purple one that damages, or the white one that only warns.
///
/// <para><b>A flame is its own little state machine</b> rather than two entity kinds, because the warning
/// and the thing it warns about must occupy exactly the same point: spawning a second entity to replace the
/// first is how a telegraph ends up a pixel out and stops being a promise.</para>
/// </summary>
public sealed class BossFlameComponent
{
    /// <summary>Seconds left of the white warning. While positive the flame is HARMLESS and drawn white;
    /// at zero it turns purple and starts biting.</summary>
    public float Telegraph;

    /// <summary>Seconds left before it vanishes (and throws its sparks).</summary>
    public float Life;

    /// <summary>Damage in hearts, dealt once per touch cooldown, exactly like a body.</summary>
    public float Damage = 1f;

    /// <summary>Pattern bookkeeping: where it orbits around, at what radius, and its phase. A FLYING flame
    /// uses <see cref="Velocity"/> instead and leaves the orbit fields alone.</summary>
    public Vector2 Origin;
    public float Radius;
    public float Angle;
    public float AngularSpeed;
    public Vector2 Velocity;
    public bool Orbiting;

    public bool Live => Telegraph <= 0f;
}
