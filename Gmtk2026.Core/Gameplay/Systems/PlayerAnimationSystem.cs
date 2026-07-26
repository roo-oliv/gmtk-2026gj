using System;
using Microsoft.Xna.Framework;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Picks the witch's animation clip from the controller state each frame and hands playback to
/// the engine's <c>SpriteAnimationSystem</c> (register this right before it). Priority: swing
/// pose (windup / swing / recover off the swing-phase clock — <c>AttackSystem</c> runs the same
/// clock for the detached effect and the damage window, so all three stay in step, with the pose
/// facing the swing's locked direction) &gt; airborne jump phase &gt; landing squash &gt; walk
/// &gt; idle. Jump frames are keyed on vertical VELOCITY, not time — the physics owns the arc
/// (the artist's baked arc was stripped at atlas bake, see <see cref="WitchSprites"/>) — with
/// brief takeoff/land frames on the ground transitions. Facing swaps to the atlas's mirrored row
/// and moves the sprite origin so the feet stay anchored to the collider's bottom-center.
/// </summary>
public sealed class PlayerAnimationSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly PlayerTuning _t;

    /// <summary>Wall-contact edge, so sliding down a wall makes ONE sound, not sixty.</summary>
    private readonly World _world;

    private bool _wasOnWall;

    public bool IsEnabled { get; set; } = true;

    public PlayerAnimationSystem(World world, PlayerTuning tuning)
    {
        _world = world;
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<VelocityComponent>()
            .With<SpriteInfoComponent>()
            .With<SpriteAnimationComponent>()
            .AsSet();
        _t = tuning;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        var dt = state.Time;

        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();
            var vy = player.Get<VelocityComponent>().Current.Y;
            var vx = player.Get<VelocityComponent>().Current.X;

            s.TakeoffAnimSeconds = Math.Max(0, s.TakeoffAnimSeconds - dt);
            s.LandAnimSeconds = Math.Max(0, s.LandAnimSeconds - dt);
            if (s.Grounded && !s.AnimWasGrounded)
            {
                s.LandAnimSeconds = WitchSprites.LandSeconds;
                // This system already owns the airborne->grounded edge for its own clip change, so it is
                // the honest place to announce a landing rather than re-deriving the edge elsewhere.
                _world.Publish(new PlayerLanded(OnWall: false));
            }
            else if (!s.Grounded && (s.WallLeft || s.WallRight) && !_wasOnWall)
            {
                _world.Publish(new PlayerLanded(OnWall: true));
            }
            _wasOnWall = !s.Grounded && (s.WallLeft || s.WallRight);
            if (!s.Grounded && s.AnimWasGrounded && vy < 0) s.TakeoffAnimSeconds = WitchSprites.TakeoffSeconds;
            s.AnimWasGrounded = s.Grounded;

            int clip;
            var facing = s.Facing;
            if (s.SwingTimer > 0)
            {
                var elapsed = _t.AttackWindupSeconds + _t.AttackCrescentSeconds + _t.AttackTrailSeconds
                              - s.SwingTimer;
                // Same three phases whichever way she swings; which SHEET they come from is the kind.
                var phase = elapsed < _t.AttackWindupSeconds ? 0
                    : elapsed < _t.AttackWindupSeconds + _t.AttackCrescentSeconds ? 1 : 2;
                clip = s.SwingKind switch
                {
                    SwingKind.Up => WitchSprites.ClipUpAttackWindup + phase,
                    SwingKind.Down => WitchSprites.ClipDownAttackWindup + phase,
                    _ => WitchSprites.ClipAttackWindup + phase,
                };
                facing = s.SwingDir;
            }
            else if (!s.Grounded) clip = s.TakeoffAnimSeconds > 0 ? WitchSprites.ClipJumpTakeoff : AirClip(vy);
            else if (s.LandAnimSeconds > 0) clip = WitchSprites.ClipJumpLand;
            else if (Math.Abs(vx) > WitchSprites.WalkSpeedThreshold) clip = WitchSprites.ClipWalk;
            else clip = WitchSprites.ClipIdle;

            if (clip == s.AnimClip && facing == s.AnimFacing) continue;
            s.AnimClip = clip;
            s.AnimFacing = facing;

            var left = facing < 0;
            ref var anim = ref player.Get<SpriteAnimationComponent>();
            anim.Frames = WitchSprites.Clip(clip, left);
            anim.Loop = true;
            anim.Playing = true;
            anim.Time = 0;
            anim.FrameIndex = -1; // apply the new clip's first frame this very frame

            // The up-attack clips draw from a sheet with a different cell size, so the SIZE and ORIGIN move
            // with the clip. Without this her feet jump ~48px the instant an up-swing starts.
            ref var sprite = ref player.Get<SpriteInfoComponent>();
            if (WitchSprites.IsVerticalAttackClip(clip))
            {
                sprite.Size = new Vector2(WitchSprites.VertCellWidth, WitchSprites.VertCellHeight);
                var up = WitchSprites.IsUpAttackClip(clip);
                sprite.Origin = up
                    ? (left ? WitchSprites.UpOriginLeft : WitchSprites.UpOriginRight)
                    : (left ? WitchSprites.DownOriginLeft : WitchSprites.DownOriginRight);
            }
            else
            {
                sprite.Size = new Vector2(WitchSprites.CellWidth, WitchSprites.CellHeight);
                sprite.Origin = left ? WitchSprites.OriginLeft : WitchSprites.OriginRight;
            }
        }
    }

    /// <summary>The airborne frame for a vertical velocity, apex band matched to the controller's
    /// half-gravity window so the pose flips exactly where the jump feel changes.</summary>
    private static int AirClip(float vy) => vy switch
    {
        < -280f => WitchSprites.ClipJumpRise,
        < -130f => WitchSprites.ClipJumpRiseLate,
        <= 130f => WitchSprites.ClipJumpApex,
        <= 450f => WitchSprites.ClipJumpFall,
        _ => WitchSprites.ClipJumpFallFast,
    };

    public void Dispose() => _players.Dispose();
}
