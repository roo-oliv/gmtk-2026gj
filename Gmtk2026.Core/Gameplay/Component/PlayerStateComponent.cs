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
}
