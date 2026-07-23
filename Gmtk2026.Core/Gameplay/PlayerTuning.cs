using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Every feel constant of the character and the world loop in one place — tweak here, rebuild,
/// replay.
///
/// <para>Current direction: <b>roguelike world run.</b> You start Meat-Boy fast and every carried
/// item slows you down (see <c>Items.SpeedFactor</c> — the loadout's factor multiplies
/// <see cref="MaxRun"/>). Combat is a Hollow-Knight-style short sword (facing slash, up-slash,
/// airborne down-slash with a pogo bounce). One world, a 2-minute clock, kill-currency, tiered
/// chests, a boss gate at the world's center, the exit at the far edge.</para>
/// </summary>
public sealed class PlayerTuning
{
    // Body (visual quad vs slightly-forgiving collider box).
    public Vector2 PlayerSize = new(26, 36);
    public Vector2 ColliderSize = new(24, 34);

    // Run (item-free baseline is FAST; the loadout's speed factor scales MaxRun only).
    public float MaxRun = 360f;          // px/s at zero items
    public float RunAccel = 3800f;       // px/s²
    public float RunDecel = 2800f;       // px/s² toward 0 with no input
    public float TurnMult = 1.7f;        // accel multiplier when reversing
    public float AirMult = 0.85f;        // accel multiplier while airborne

    // Gravity & jumping (tight, Meat-Boy-adjacent).
    public float Gravity = 3400f;
    public float MaxFall = 820f;
    public float JumpSpeed = -420f;      // vy at takeoff (held during VarJumpTime)
    public float VarJumpTime = 0.20f;    // s of sustain while jump held
    public float JumpCutFactor = 0.45f;
    public float HalfGravThreshold = 130f;
    public float CoyoteTime = 0.10f;
    public float JumpBuffer = 0.12f;

    // Walls.
    public float WallSlideMaxFall = 190f;
    public float WallJumpHSpeed = 380f;
    public float WallJumpLockTime = 0.13f;
    public float WallCoyote = 0.10f;

    // Sword (Hollow-Knight-style short slash; damage scales with the loadout's power).
    public float SwordDamage = 12f;
    public float SwordCooldown = 0.32f;
    public Vector2 SlashSize = new(74, 54);   // horizontal slash box (rotated for up/down)
    public float SlashOffset = 48f;           // hitbox center distance from the player
    public float PogoSpeed = -580f;           // bounce on a connecting airborne down-slash — big
                                              // enough that the bounce round-trip (~0.34s) beats
                                              // SwordCooldown, so pogos CHAIN
    public float SlashKnockback = 260f;       // pushed into the enemy
    public float SlashFlashSeconds = 0.09f;
    public float HitRecoilX = 210f;           // player pushed opposite a connecting side slash
    public float HitRecoilDown = 190f;        // player pushed down by a connecting up-slash
    public float HitRecoilLockSeconds = 0.1f; // input can't fight the recoil while > 0 (jumps can)

    // Heal blobs (every connecting slash sheds a couple from the enemy; touch to heal).
    public int HealBlobsPerHit = 2;
    public float HealBlobHeal = 2f;           // HP per blob
    public float HealBlobSpeed = 220f;        // initial drift along attacker→enemy, decaying to a float
    public float HealBlobDecel = 600f;        // px/s² drift decay (≈40px of travel, ~0.37s)
    public float HealBlobPickupRadius = 40f;

    // Getting hit.
    public float PlayerMaxHealth = 100f;
    public float HurtInvulnSeconds = 1.0f;
    public float HurtLockSeconds = 0.22f;     // input can't fight the knockback while > 0
    public float HurtKnockbackX = 320f;
    public float HurtKnockbackY = -220f;
    public float ThornDamage = 15f;           // thorns also rewind to the last safe ground

    // The world loop.
    public float WorldSeconds = 120f;         // the per-world countdown (2:00 prototype)
    public float TimerUrgentBelow = 20f;      // HUD timer turns red
    public float InteractRadius = 70f;        // chest opening reach
    public float ItemPickupRadius = 44f;      // walking over a dropped item
    public float ItemDropPickupDelay = 1.5f;  // a just-dropped item can't be instantly regrabbed
    public float ResetInvulnSeconds = 0.5f;

    // Camera follow (free-exploration world).
    public float CameraDampingX = 8f;
    public float CameraDampingY = 6f;
    public float CameraMaxDistanceX = 200f;
    public float CameraMaxDistanceY = 150f;
}
