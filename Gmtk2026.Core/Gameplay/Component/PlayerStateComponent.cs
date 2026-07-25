using System.Collections.Generic;
using DefaultEcs;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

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
    public bool SwingRecoiled; // the once-per-swing connect recoil has fired
    /// <summary>Where the damaging window's hitbox sits, sampled ONCE when the crescent starts (the
    /// swing lands where it was aimed instead of trailing the player — see <c>AttackSystem</c>).</summary>
    public Microsoft.Xna.Framework.Vector2 SwingAnchor;
    public bool SwingAnchored;
    public readonly HashSet<Entity> SwingHits = [];

    // Animation bookkeeping (owned by PlayerAnimationSystem).
    public float TakeoffAnimSeconds; // brief launch frame right after leaving the ground upward
    public float LandAnimSeconds;    // brief touchdown frame right after landing
    public bool AnimWasGrounded = true;
    public int AnimClip = -1;        // last applied WitchSprites clip (-1 = none yet)
    public int AnimFacing;           // facing the clip was written for
}
