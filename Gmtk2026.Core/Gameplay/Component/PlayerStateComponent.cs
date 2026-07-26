using System.Collections.Generic;
using DefaultEcs;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>Which direction an open swing is aimed. Each has its own art sheets, its own damage box and
/// its own reaction on connecting; everything else about the swing is shared.</summary>
public enum SwingKind
{
    /// <summary>Along the facing (the 96x40 atlas cells + forward FX sheet).</summary>
    Forward,

    /// <summary>Over her head. Connecting shoves her DOWN.</summary>
    Up,

    /// <summary>Below her, airborne only. Connecting POGOES her up — the traversal move.</summary>
    Down,
}

/// <summary>
/// The player's runtime controller state: facing, contact flags (written each frame by
/// <c>PlayerContactSystem</c>), jump-assist timestamps, sword cooldown, hurt-knockback lock, and
/// the hazard-recovery bookkeeping (<see cref="LastSafePosition"/> — thorns rewind to the last
/// ground stood on). Code-built on the player entity — never serialized.
/// </summary>
public sealed class PlayerStateComponent
{
    // Facing (+1 right / -1 left) — the sword's default direction.
    public int Facing = 1;

    // Contact flags for the current frame (previous physics pass).
    public bool Grounded;
    public bool WallLeft;
    public bool WallRight;
    public float LastGroundedTime = float.MinValue;
    public float LastWallTime = float.MinValue;
    public int LastWallDir;

    // Jump assists.
    public float JumpPressedTime = float.MinValue;
    public float VarJumpTimer;
    public float WallJumpLockTimer;

    // Sword.
    public float AttackCooldownTimer;
    public float AttackRecoilTimer; // hit recoil owns vx while > 0 (jumping still allowed)

    // Getting hit.
    public float HurtLockTimer;   // knockback owns velocity while > 0
    public float InvulnTimer;
    public Vector2 LastSafePosition;

    // The active forward swing (owned by AttackSystem): windup → crescent → trail on this clock,
    // direction locked at the press — the detached effect and the live hitbox never flip with a
    // mid-swing turn, Hollow-Knight-style. Each enemy is damaged once per swing.
    public float SwingTimer;   // counts down from the swing's total seconds; <= 0 = no swing
    public int SwingDir;       // ±1, locked at the press

    /// <summary>Which of the three swings is open. All of them share the whole windup → crescent → trail
    /// clock and differ only in geometry and which sheet the effect comes from, so this is a kind rather
    /// than a second set of timers — and an enum rather than a pair of bools, now that there are three.</summary>
    public SwingKind SwingKind;
    public bool SwingRecoiled; // the once-per-swing connect recoil has fired
    /// <summary>Where the damaging window's hitbox sits, sampled ONCE when the crescent starts (the
    /// swing lands where it was aimed instead of trailing the player — see <c>AttackSystem</c>).</summary>
    public Microsoft.Xna.Framework.Vector2 SwingAnchor;
    public bool SwingAnchored;

    /// <summary>Where the PLAYER stood when the damaging window opened. The hitbox centre derives from it
    /// and the effect sprite is pinned at it, so the two cannot disagree about where the swing happened.</summary>
    public Microsoft.Xna.Framework.Vector2 SwingOrigin;
    public readonly HashSet<Entity> SwingHits = [];

    // Animation bookkeeping (owned by PlayerAnimationSystem).
    public float TakeoffAnimSeconds; // brief launch frame right after leaving the ground upward
    public float LandAnimSeconds;    // brief touchdown frame right after landing
    public bool AnimWasGrounded = true;
    public int AnimClip = -1;        // last applied WitchSprites clip (-1 = none yet)
    public int AnimFacing;           // facing the clip was written for

    // HEALING — owned by FlameHealSystem, read by LifeHudSystem. It lives here rather than in its own
    // component because it is exactly what the rest of this class is: per-frame player state that one
    // system writes and others read.

    /// <summary>Seconds into the flame currently being burned; 0 when nothing is being consumed. The
    /// flame is spent when this reaches <c>PlayerTuning.FlameConsumeSeconds</c>, which is why releasing
    /// mid-burn KEEPS it — it was never paid for.</summary>
    public float FlameBurnTimer;

    /// <summary>Flames spent so far toward the current heart (0..FlamesPerHeart-1). Reset on release,
    /// and those flames are gone: an abandoned heal costs what it ate.</summary>
    public int FlamesBurned;

    /// <summary>What the meter should be flashing this frame.</summary>
    public HealFeedback HealFeedback;

    /// <summary>Free-running while any heal feedback is showing, so the blink has a phase of its own
    /// rather than riding wall-clock time — a flash that starts mid-cycle reads as a glitch.</summary>
    public float HealBlinkClock;

    /// <summary>Counts down after a heart is won; while &gt; 0 that heart flashes white.</summary>
    public float HeartWonFlash;

    /// <summary>Which heart index won, for the flash above (-1 = none).</summary>
    public int HeartWonIndex = -1;

    /// <summary>Set when a hit interrupts a heal, cleared when the heal key comes up. Without the latch a
    /// player who never lets go simply resumes as soon as she lands, which is not what "the hit cancelled
    /// it" means — a cancel should cost you the press.</summary>
    public bool HealLockedOut;
}

/// <summary>What holding the heal key is currently telling the player, and therefore what
/// <c>LifeHudSystem</c> blinks. Each state is an ANSWER to the key, so pressing it always produces
/// visible feedback even when nothing can happen.</summary>
public enum HealFeedback
{
    /// <summary>Not holding, or nothing to say.</summary>
    None,

    /// <summary>Burning flames: the flame being consumed blinks.</summary>
    Consuming,

    /// <summary>Already at full hearts — every heart blinks, and no flame is touched.</summary>
    HeartsFull,

    /// <summary>Fewer than a heart's worth of flames — the empty slots still needed blink, and no flame
    /// is touched. Holding the key with 3 flames must not quietly eat all 3.</summary>
    NeedMoreFlames,
}
