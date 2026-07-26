using DefaultEcs;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// A fire the player's ATTACK SPELLS put in the world — one component for both shapes, the
/// <c>BossFlameComponent</c> model: a flame either <see cref="Orbiting"/> (a member of the ring around her)
/// or flying at a <see cref="Target"/>, with the fields of the other shape left alone. Two components would
/// be two nearly identical sweeps in <c>SpellSystem</c> and two ways for "a spell fire" to be spelled.
///
/// <para><b>It is deliberately NOT <c>BossFlameComponent</c>, close as the two are.</b> That component is
/// what <c>NecromancerAttackSystem</c> queries: reusing it would hand him the player's fires to advance and
/// extinguish, and — because his <c>Burn</c> sweeps every flame carrying it — would make her own ring damage
/// her. The overlap is in the shape of the data, not in who owns it.</para>
///
/// <para>Runtime-only, never serialized.</para>
/// </summary>
public sealed class SpellFireComponent
{
    /// <summary>Hearts per touch, already scaled by the loadout's spell multiplier when the fire was made.
    /// Baked at birth rather than read live so a seeker in flight is worth what it was worth when it was
    /// cast — picking an item up mid-flight must not retroactively re-price a spell already in the air.</summary>
    public float Damage;

    // ── The ring ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>A member of the halo. Its position is written every frame from the player's transform, so
    /// it carries no velocity and never expires — the ring exists exactly as long as the items do.</summary>
    public bool Orbiting;

    /// <summary>Which slot of the ring this is. The angle is the system's shared phase plus
    /// <c>Slot * Tau / count</c>, so respacing the ring when a copy is picked up is arithmetic rather than
    /// a rebuild.</summary>
    public int Slot;

    /// <summary>Seconds until this fire can bite again. A ring fire is a CONTINUOUS hitbox, so without a
    /// cooldown it would deal damage once per frame; with one it is a drum beat the player can hear.
    ///
    /// <para>The cooldown is per FIRE, not per fire-and-target: a dictionary of victims per flame is
    /// bookkeeping nobody can see, and the visible consequence of the cheap version — a fire that just bit
    /// something passing through the ring's far side unpunished — is a ring that pulses instead of one that
    /// grinds, which is the better-feeling of the two anyway.</para></summary>
    public float Cooldown;

    // ── The seeker ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Current heading and speed. Steered toward <see cref="Target"/> at a capped turn rate, so a
    /// seeker arcs onto its mark instead of snapping to it — an instantly-correcting projectile reads as a
    /// hitscan with a delay.</summary>
    public Vector2 Velocity;

    /// <summary>What it is flying at. A dead target is not re-acquired: the fire keeps its last heading and
    /// burns out, which is what makes a volley into a dying crowd look like it was AIMED rather than like a
    /// homing missile shopping for a new victim.</summary>
    public Entity Target;

    /// <summary>Seconds before it goes out on its own. Bounds the whole spell: a seeker that never found
    /// anything must not become a permanent entity orbiting the world's edge.</summary>
    public float Life;
}
