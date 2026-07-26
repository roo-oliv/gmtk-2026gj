using System;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The locomotion: run with a turnaround boost and air control, variable-height jump (velocity
/// held while the button is down, cut on release, half-gravity apex) with coyote time and jump
/// buffering, wall slide + wall jump. The loadout's speed factor scales the run speed — item-free
/// you're Meat-Boy fast, a heavy loadout walks Hollow-Knight slow (drop items to speed back up).
/// A hurt knockback briefly owns velocity (<c>HurtLockTimer</c>).
///
/// <para>This is the physics pipeline's "Movement" stage: it only writes
/// <see cref="VelocityComponent.Current"/>; <c>TransformVelocitySystem</c> moves the body.</para>
/// </summary>
public sealed class PlayerControlSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;

    public bool IsEnabled { get; set; } = true;

    public PlayerControlSystem(World world, GameInputs inputs, PlayerTuning tuning)
    {
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<VelocityComponent>()
            .AsSet();
        _inputs = inputs;
        _t = tuning;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        var dt = state.Time;
        var now = state.TotalTime;

        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();
            var vel = player.Get<VelocityComponent>();
            // Items scale run speed multiplicatively (Items / PlayerLoadoutComponent).
            var maxRun = _t.MaxRun * player.Get<PlayerLoadoutComponent>().MoveSpeedMultiplier;

            s.WallJumpLockTimer = Math.Max(0, s.WallJumpLockTimer - dt);
            s.HurtLockTimer = Math.Max(0, s.HurtLockTimer - dt);
            s.AttackRecoilTimer = Math.Max(0, s.AttackRecoilTimer - dt);
            s.InvulnTimer = Math.Max(0, s.InvulnTimer - dt);

            // HEALING OWNS THE BODY. While flames are actually going in she cannot run, jump or turn: the
            // heal is a commitment, and being able to walk out of it for free would make the 1.2s cost
            // nothing. Gated on Consuming rather than on the key being down, so a REFUSED heal never
            // freezes the player — holding H with no flames must not be a way to get stuck.
            var healing = s.HealFeedback == HealFeedback.Consuming;
            if (healing)
            {
                // Zeroing vx is NOT cosmetic: the run block below is skipped entirely while healing, and
                // that block is the only thing that applies ground friction — left alone she would coast
                // at whatever speed she was running at, healing serenely across the room.
                vel.Current.X = 0f;
                s.JumpPressedTime = float.MinValue;   // drop a buffered jump rather than firing it on release
            }

            if (!healing && _inputs.Jump.JustPressed()) s.JumpPressedTime = now;

            // Facing locks while a swing window is open (Hollow Knight): you can move backward
            // mid-swing, but the body keeps facing the cast — the wall jump still overrides.
            var dir = healing ? 0 : _inputs.HorizontalAxis(state);
            if (dir != 0 && s.WallJumpLockTimer <= 0 && s.HurtLockTimer <= 0 && s.SwingTimer <= 0)
                s.Facing = dir;

            // --- Horizontal run (knockback, wall-jump, and sword-recoil locks own vx while active) ---
            if (!healing && s.WallJumpLockTimer <= 0 && s.HurtLockTimer <= 0 && s.AttackRecoilTimer <= 0)
            {
                var target = dir * maxRun;
                float accel;
                if (dir == 0) accel = _t.RunDecel;
                else if (vel.Current.X != 0 && Math.Sign(vel.Current.X) != dir) accel = _t.RunAccel * _t.TurnMult;
                else accel = _t.RunAccel;
                if (!s.Grounded) accel *= _t.AirMult;
                vel.Current.X = MoveToward(vel.Current.X, target, accel * dt);
            }

            // --- Vertical: sustain / gravity / wall slide ---
            var jumpHeld = _inputs.Jump.Pressed(state);
            if (s.VarJumpTimer > 0 && jumpHeld)
            {
                vel.Current.Y = _t.JumpSpeed;
                s.VarJumpTimer -= dt;
            }
            else
            {
                if (s.VarJumpTimer > 0)
                {
                    s.VarJumpTimer = 0;
                    if (vel.Current.Y < 0) vel.Current.Y *= _t.JumpCutFactor;
                }

                var g = _t.Gravity;
                if (jumpHeld && Math.Abs(vel.Current.Y) < _t.HalfGravThreshold) g *= 0.5f;
                vel.Current.Y = Math.Min(vel.Current.Y + g * dt, _t.MaxFall);

                var pressingWall = (s.WallLeft && dir < 0) || (s.WallRight && dir > 0);
                if (pressingWall && !s.Grounded && vel.Current.Y > _t.WallSlideMaxFall)
                    vel.Current.Y = _t.WallSlideMaxFall;
            }

            // --- Buffered jumps: ground (with coyote) first, wall jump as fallback ---
            if (now - s.JumpPressedTime <= _t.JumpBuffer && s.HurtLockTimer <= 0)
            {
                if (now - s.LastGroundedTime <= _t.CoyoteTime)
                {
                    vel.Current.Y = _t.JumpSpeed;
                    s.VarJumpTimer = _t.VarJumpTime;
                    s.JumpPressedTime = float.MinValue;
                    s.LastGroundedTime = float.MinValue;
                    s.Grounded = false;
                }
                else if (now - s.LastWallTime <= _t.WallCoyote)
                {
                    var away = -s.LastWallDir;
                    vel.Current.X = away * _t.WallJumpHSpeed;
                    vel.Current.Y = _t.JumpSpeed;
                    s.VarJumpTimer = _t.VarJumpTime;
                    s.WallJumpLockTimer = _t.WallJumpLockTime;
                    s.Facing = away;
                    s.JumpPressedTime = float.MinValue;
                    s.LastWallTime = float.MinValue;
                }
            }

            TintPlayer(player, s, now);
        }
    }

    /// <summary>Cheap state feedback while everything is flat quads: hurt-blink.</summary>
    private static void TintPlayer(Entity player, PlayerStateComponent s, float now)
    {
        if (!player.Has<SpriteInfoComponent>()) return;
        ref var sprite = ref player.Get<SpriteInfoComponent>();
        sprite.Color = s.InvulnTimer > 0 && (int)(now * 16) % 2 == 0 ? Palette.PlayerHurt : Palette.Player;
    }

    private static float MoveToward(float value, float target, float maxDelta) =>
        value + MathHelper.Clamp(target - value, -maxDelta, maxDelta);

    public void Dispose() => _players.Dispose();
}
