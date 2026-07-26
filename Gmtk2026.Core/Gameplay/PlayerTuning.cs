using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Every feel constant of the character and the world loop in one place — tweak here, rebuild,
/// replay.
///
/// <para>Current direction: <b>the cycle arena.</b> One bounded arena, no left-to-right run.
/// Carried items only ever make you stronger — there is no carry-weight speed tax.
/// Combat is a Hollow-Knight-style short sword (facing slash, up-slash,
/// airborne down-slash with a pogo bounce) over a deliberately heavy, floaty jump. The clock runs
/// <see cref="CycleSeconds"/> down; at zero a QUARTER of the enemies are sacrificed and the survivors
/// harden by a quarter (<c>WorldCycleSystem.CullFraction</c> / <c>PowerStep</c>), over and over, until one
/// is left.</para>
///
/// <para><b>Health is counted in HEARTS</b> (see <c>HeartSprites</c>): five of them, drawn as the top
/// row of the HUD. No halves — a hit takes a whole heart, which is what makes the row readable at a
/// glance. Keep every damage and heal integral; a fraction would be a heart the row cannot draw.</para>
///
/// <para><b>Blue fires are the SECOND currency, not health.</b> They drop off kills into
/// <c>PlayerLoadoutComponent.Flames</c> (capped at <see cref="MaxFlames"/>), and holding the heal key
/// burns <see cref="FlamesPerHeart"/> of them, one every <see cref="FlameConsumeSeconds"/>, to buy back
/// one heart — so healing is a deliberate, interruptible act with a price, and a half-finished attempt
/// costs you the flames it already ate. Empty flame slots draw as RED fires (<c>FireSprites.RedKey</c>),
/// which is what distinguishes "spent" from the dimmed-blue ghost the old meter used.</para>
/// </summary>
public sealed class PlayerTuning
{
    // Body. The visual is the 32px witch sprite (WitchSprites); the collider is deliberately
    // small and forgiving — leg-to-leg wide, feet-to-hat-lace tall, measured off the idle frame.
    public Vector2 ColliderSize = new(8, 18);

    // Run (item-free baseline is FAST; the loadout's speed factor scales MaxRun only).
    public float MaxRun = 144f;          // px/s at zero items
    public float RunAccel = 3800f;       // px/s²
    public float RunDecel = 2800f;       // px/s² toward 0 with no input
    public float TurnMult = 1.7f;        // accel multiplier when reversing
    public float AirMult = 0.85f;        // accel multiplier while airborne

    // Gravity & jumping (tight, Meat-Boy-adjacent).
    public float Gravity = 1950f;
    public float MaxFall = 530f;
    // HEAVY + FLOATY (Hollow-Knight-ish): the same full-hold apex (~84px — deliberately just over
    // the DOWN-SLASH hitbox height, SlashSize.X = 74px, so a pogo always clears what the slash
    // below her reaches) reached with a gentler gravity, so the arc hangs. Airtime 0.78s vs the
    // 0.57s of the old snappier tuning.
    public float JumpSpeed = -285f;      // vy at takeoff (held during VarJumpTime)
    public float VarJumpTime = 0.21f;    // s of sustain while jump held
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
    // Enemy health is on the same scale, so the hit COUNTS are what this really sets
    // (skeleton 3, skull 2).
    public float SwordDamage = 1.2f;
    // Just over the swing's own length, so a re-press cannot cut the visual short — but no longer,
    // because a cooldown is dead time and the pogo bounce round-trip must still beat it for pogos to
    // chain.
    public float SwordCooldown = 0.32f;
    public Vector2 SlashSize = new(74, 54);   // vertical slash box (up/down swings, no art yet)
    public float SlashOffset = 48f;           // vertical hitbox center distance from the player
    // The forward swing timeline: windup → crescent (the DAMAGING window) → trail (cosmetic).
    //
    // A PLAYER attack's startup is a responsiveness budget, not a telegraph: Hollow Knight's nail and
    // Dead Cells' fast weapons start in ~3 frames, and anything past ~5 reads as input lag. 0.20s (12
    // frames!) was enemy-telegraph territory — an ENEMY's windup is the thing that SHOULD be
    // readable. 3 frames of windup keeps a hint of anticipation without costing response.
    public float AttackWindupSeconds = 0.05f;   // 3 frames — anticipation, not a telegraph
    public float AttackCrescentSeconds = 0.10f; // 6 frames — the hitbox is live for exactly this
    public float AttackTrailSeconds = 0.12f;    // follow-through: VISUAL ONLY, deals no damage
    // The forward slash box matches the DRAWN crescent, measured off the art rather than guessed:
    // witch_attack_forward_sfx.png frame 1 spans x21..76 and y27..63 in a 96px cell whose anchor
    // (her legs / the collider centre) is x16, feet row 35 — so relative to the collider centre the
    // crescent covers +5..+60 across and -28..+8 up. The box runs from the collider's front edge
    // (+4, so point-blank enemies still get clipped) to the crescent's reach.
    //
    // The rework roughly doubled that reach (+46 -> +60), which was the point: the up/down swings
    // reach ~75px (SlashOffset 48 + half of SlashSize.Y), and a forward swing that stopped at 46 was
    // the odd one out.
    // 60 wide, not 56: the UNION of the crescent (x +5..+60 from her centre) and the trail (+42..+64), so
    // the whole drawn arc can connect now that the trail damages. Height already covered both.
    public Vector2 ForwardSlashSize = new(60, 36);

    // The UPWARD swing's damage box. Measured off witch-attack-up-fx.png as the UNION of both drawn
    // frames, since the trail damages too: the crescent spans x -19..+23 and reaches 64px above her
    // centre, the trail 14px left to 17px right and 70px up. Taken symmetrically in x (+-23) so the box
    // does not depend on which way she happens to face — an upward swing is not aimed left or right — and
    // tall enough to cover the higher of the two frames.
    //
    // The first version of this was 34x46 centred 30px up, sized off a glance at the art rather than a
    // measurement: it fell 17px short of even the CRESCENT's reach, so the top of the visible burst
    // could not hit anything.
    public Vector2 UpSlashSize = new(46, 62);
    public float UpSlashCenterY = -39f;

    // The DOWNWARD swing's box, measured off witch-attack-down-fx.png the same way: the crescent spans
    // x -19..+23 and reaches 62px below her centre, the trail 46..68px below. Union, symmetric in x.
    public Vector2 DownSlashSize = new(46, 62);
    public float DownSlashCenterY = 38f;
    // +34, not +32: with the trail damaging, the box has to reach the trail's far edge (+64 from her
    // centre, 4px past the crescent's +60), and a 60-wide box centred at +32 would stop at +62.
    public Vector2 ForwardSlashCenter = new(34, -10);
    public bool ShowAttackHitbox = false;     // debug: outline the swing's hitbox while it's live
    // debug_colliders: outline the player / enemy / hazard colliders at all times, blinking WHITE
    // for a moment on every registered contact (drives ColliderDebugSystem — see GameplayScreen).
    // OFF by default now that the world holds ~300 enemies: the overlay builds one dynamic line mesh
    // per outlined collider EVERY frame, which is ~300 individual draw calls plus ~600 array
    // allocations — 0.4ms on desktop and far worse in a browser, where each dynamic draw call is
    // expensive. Flip it (and ShowAttackHitbox) back on when debugging contacts.
    public bool DebugColliders = false;
    public float PogoSpeed = -580f;           // bounce on a connecting airborne down-slash — big
                                              // enough that the bounce round-trip (~0.34s) beats
                                              // SwordCooldown, so pogos CHAIN
    public float SlashKnockback = 260f;       // pushed into the enemy
    public float HitRecoilX = 210f;           // player pushed opposite a connecting side slash
    public float HitRecoilDown = 190f;        // player pushed down by a connecting up-slash
    public float HitRecoilLockSeconds = 0.1f; // input can't fight the recoil while > 0 (jumps can)

    // Life fires drop ON DEATH: kill an enemy and it leaves one blue fire behind (the same 8x8 flame
    // the meter draws), drifting out for you to walk into. Killing is the only way to heal, so a fight
    // you finish pays and a fight you flee does not.
    public int LifeFireGain = 1;              // flames added to the stock per pickup
    // The fire nudges clear of the body and stops: distance = speed² / (2·decel), so 98²/1200 ≈ 8px.
    // A pickup that sails across the room reads as loot; one that settles where the thing died reads as
    // the life leaving it.
    public float LifeFireDriftSpeed = 98f;    // along the blow's direction (away from whoever struck)
    public float LifeFireDriftDecel = 600f;   // px/s² drift decay (≈8px of travel, ~0.16s)
    public float LifeFirePickupRadius = 40f;

    // COINS and BODIES — everything a hit knocks loose (DebrisSystem). Both arc off with the momentum of
    // the blow and land on the first surface under them, then stop being physics entirely: no collider
    // while they fall (a tile-grid probe finds the floor) and nothing at all once they rest.
    public float DebrisGravity = 1500f;       // a shade lighter than the player's, so the arc reads
    public float DebrisMaxAirSeconds = 5f;    // fell down a pit with no floor: remove it
    public float CoinTossSpeedX = 90f;        // sideways throw, along the hit
    public float CoinTossSpeedY = 215f;       // the pop upward that makes it an arc (~15px of rise)
    public float CorpseTossSpeedX = 60f;      // a body carries less than the change does
    public float CorpseTossSpeedY = 120f;
    public float CoinPickupRadius = 22f;      // walk near it, in the air or on the ground
    public int MaxLiveCoins = 400;            // uncollected change is still transforms to walk

    // Getting hit. Damage is a whole number of HEARTS: one per touch from either enemy — so the pool is
    // five mistakes, and every one of them costs four flames to undo.
    public float PlayerMaxHealth = 5f;        // five hearts

    // HEALING: hold the heal key (H) to burn flames into hearts. The price and the pace are the whole
    // design — four flames is most of a full stock, and 0.3s each means a full heart takes 1.2s of
    // standing still, which is a real decision in a room with something in it.
    public int MaxFlames = 5;                 // the stock the player starts a run holding
    public int FlamesPerHeart = 4;
    public float FlameConsumeSeconds = 0.3f;  // per flame; release early and the burnt ones are gone

    /// <summary>How long a heart flashes white after it is won, and how long the "you cannot heal" answer
    /// (all hearts flashing at full health) lasts once the key goes down.</summary>
    public float HealFlashSeconds = 0.45f;

    // The TUTORIAL START. She begins a run one heart down with an empty stock, and the tutorial room lays
    // out exactly FlamesPerHeart flames — so the healing lesson is a thing she needs rather than a thing she
    // is told, and completing it leaves her whole with nothing spare.
    public int StartingHeartsMissing = 1;
    public bool StartWithEmptyFlames = true;
    public float HurtInvulnSeconds = 1.0f;
    public float HurtLockSeconds = 0.22f;     // input can't fight the knockback while > 0
    public float HurtKnockbackX = 320f;
    public float HurtKnockbackY = -220f;
    public float ThornDamage = 1f;            // one heart; thorns also rewind to the last safe ground

    // Enemies. The world holds ~300 spawn points, so only the ones near the player simulate
    // (EnemyBehaviorSystem sleeps the rest, colliders included). Comfortably beyond the view's
    // half-diagonal (~245px at zoom 3), so nothing ever wakes up on screen.
    public float EnemyActivationRadius = 900f;

    /// <summary>How close the player has to be for an enemy to come after them. Inside the VIEW (at
    /// zoom 3 that is 427x240 world px, so a 213px half-width), because a chase that starts off screen
    /// is not a threat the player can read — it is an ambush.</summary>
    public float EnemyChaseRadius = 200f;

    // The world loop.
    public float CycleSeconds = 100f;         // one countdown cycle (displayed in whole seconds)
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
