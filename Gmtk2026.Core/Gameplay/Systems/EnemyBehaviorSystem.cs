using System;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.Extensions.Monogame;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The enemy brains — two of them, both hand-drawn (<c>EnemySprites</c>):
/// <list type="bullet">
///   <item><b>Skeleton</b> — walks. It patrols its platform, flipping at walls and at ledges (short
///   forward/down probes against terrain), and when the player comes within
///   <c>PlayerTuning.EnemyChaseRadius</c> it turns around and walks them down. It cannot jump and it
///   cannot fly, so a ledge or a wall is the end of the chase — which is the whole point of it.</item>
///   <item><b>Skull</b> — floats. It drifts around its post, homes in on a nearby player, and rides a
///   sine bob the entire time. The bob is not only decoration: a floating body pressed into a corner by
///   its own homing is nudged up and down out of it, so a skull never wedges itself and sits there.</item>
/// </list>
/// Hurt (set by <c>AttackSystem</c>) staggers either of them briefly. Movement writes Velocity; terrain
/// collision resolves on the EnemySolid layer like any body.
///
/// <para><b>Facing is a sprite FLIP</b> (<c>SpriteInfoComponent.FlipHorizontally</c>): the art is drawn
/// facing right, and the renderer mirrors it for left. Nothing is baked twice into a sheet, and dropping
/// in a newly drawn enemy costs one PNG.</para>
///
/// <para><b>Look-ahead probes read the tile grid, not the collider list</b> (<c>TerrainProbe</c>):
/// with a generated world the old per-probe scan over every collider was ~70k rectangle tests a frame.
/// A world with no paint grid falls back to that scan.</para>
///
/// <para><b>Only the enemies near the player think.</b> A generated world holds ~300 of them; beyond
/// <c>PlayerTuning.EnemyActivationRadius</c> an enemy is put to sleep — behaviour skipped, velocity
/// zeroed, collider DISABLED so it drops out of the collision broadphase entirely — and wakes on
/// approach. It is deliberately not despawned: the entity, its health and its cycle tier stay exactly
/// as they were, so a wounded enemy you walked away from is still wounded when you come back. That
/// keeps per-frame AI and collision work proportional to the room you are in rather than to the size
/// of the world.</para>
/// </summary>
public sealed class EnemyBehaviorSystem : ISystem<GameState>
{
    /// <summary>The skull's float: radians/second and the vertical speed it adds. Slow and wide enough
    /// to read as hovering, brisk enough to shake it loose of geometry.</summary>
    private const float SkullBobRate = 3.1f;
    private const float SkullBobSpeed = 55f;

    private readonly EntitySet _enemies;
    private readonly EntitySet _players;
    private readonly EntitySet _terrain;
    private readonly PlayerTuning _t;
    private readonly TutorialGate _gate;
    private readonly TerrainProbe _probe;

    public bool IsEnabled { get; set; } = true;

    public EnemyBehaviorSystem(World world, PlayerTuning tuning, TerrainProbe probe = null,
        TutorialGate gate = null)
    {
        _gate = gate ?? new TutorialGate();
        _probe = probe ?? new TerrainProbe(world);
        _enemies = world.GetEntities()
            .With<EnemyComponent>()
            .With<VelocityComponent>()
            .With<TransformComponent>()
            .With<BoxColliderComponent>()
            .AsSet();
        _players = world.GetEntities().With<PlayerStateComponent>().With<TransformComponent>().AsSet();
        _terrain = world.GetEntities().With<BoxColliderComponent>().With<TransformComponent>().AsSet();
        _t = tuning;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        var dt = state.Time;

        Vector2? playerPos = null;
        foreach (var player in _players.GetEntities())
        {
            playerPos = player.Get<TransformComponent>().Position;
            break;
        }

        // Nothing wakes up while the tutorial holds the run: she is learning to attack on a skull that does
        // not fight back, and an enemy walking in from the world would be a different lesson entirely.
        if (_gate.Holding) return;

        var activationRadiusSquared = _t.EnemyActivationRadius * _t.EnemyActivationRadius;

        foreach (var enemy in _enemies.GetEntities())
        {
            var brain = enemy.Get<EnemyComponent>();
            var vel = enemy.Get<VelocityComponent>();
            var pos = enemy.Get<TransformComponent>().Position;

            // Asleep while the player is far away (see the class doc): no thinking, no falling, and
            // out of the broadphase. State is untouched, so waking is instant and lossless.
            var awake = playerPos is not { } focus
                        || Vector2.DistanceSquared(pos, focus) <= activationRadiusSquared;
            var collider = enemy.Get<BoxColliderComponent>();
            if (collider.Enabled != awake) collider.Enabled = awake;
            if (!awake)
            {
                vel.Current = Vector2.Zero;
                continue;
            }

            if (brain.UsesGravity)
                vel.Current.Y = Math.Min(vel.Current.Y + _t.Gravity * dt, _t.MaxFall);

            if (brain.State == EnemyState.Hurt)
            {
                brain.StateTimer -= dt;
                vel.Current.X = MoveToward(vel.Current.X, 0, 1400 * dt);
                if (brain.StateTimer <= 0) brain.State = EnemyState.Idle;
                Tint(enemy, Palette.EnemyHurt);
                continue;
            }

            switch (brain.Kind)
            {
                case EnemyKind.Skull: Skull(brain, vel, pos, playerPos, state.TotalTime); break;
                default: Skeleton(enemy, brain, vel, pos, playerPos); break;
            }

            Tint(enemy, BaseColor(enemy, brain));
            Face(enemy, brain);
        }
    }

    /// <summary>
    /// Walks: patrols, and walks the player down when one is close. Chasing does NOT flip at ledges —
    /// it commits, walks off, and falls, which is what makes a skeleton something you can lead away
    /// from a platform rather than a turret that tracks you across a room.
    /// </summary>
    private void Skeleton(Entity enemy, EnemyComponent brain, VelocityComponent vel, Vector2 pos,
        Vector2? playerPos)
    {
        var box = enemy.Get<BoxColliderComponent>();
        var half = box.Size / 2f;

        var chasing = playerPos is { } p
                      && Vector2.DistanceSquared(p, pos) < _t.EnemyChaseRadius * _t.EnemyChaseRadius;
        if (chasing)
        {
            brain.Dir = playerPos!.Value.X >= pos.X ? 1 : -1;
        }
        else
        {
            // Flip at walls (short forward probe) and at ledges (short down probe past the front edge).
            var front = new Vector2(pos.X + brain.Dir * (half.X + 6), pos.Y);
            if (TerrainHit(pos, new Vector2(brain.Dir, 0), half.X + 14) ||
                !TerrainHit(front, new Vector2(0, 1), half.Y + 26))
            {
                brain.Dir = -brain.Dir;
            }
        }

        vel.Current.X = brain.Dir * brain.MoveSpeed;
        brain.State = EnemyState.Move;
    }

    /// <summary>
    /// Floats: drifts around its post, homes in on a nearby player, and bobs throughout. The bob is a
    /// VELOCITY rather than an offset on the target, so it keeps working while homing — a skull shoved
    /// into a corner is lifted out of it instead of grinding there.
    /// </summary>
    private void Skull(EnemyComponent brain, VelocityComponent vel, Vector2 pos, Vector2? playerPos,
        float time)
    {
        var chasing = playerPos is { } p
                      && Vector2.DistanceSquared(p, pos) < _t.EnemyChaseRadius * _t.EnemyChaseRadius;
        var target = chasing ? playerPos!.Value : brain.Home;

        var to = target - pos;
        var dist = to.Length();
        vel.Current = dist < 6f
            ? Vector2.Zero
            : to / dist * (chasing ? brain.MoveSpeed : brain.MoveSpeed * 0.5f);

        // A floater has no patrol heading to face with, so its FACING comes from where it is actually
        // going. Without this it kept whatever Dir it spawned with and faced a fixed direction for its
        // whole life — which is the "skull is facing backwards" bug, since half of them spawn with -1.
        if (MathF.Abs(vel.Current.X) > 1f) brain.Dir = vel.Current.X >= 0 ? 1 : -1;

        vel.Current.Y += MathF.Sin(time * SkullBobRate + brain.Phase) * SkullBobSpeed;
        brain.State = EnemyState.Move;
    }

    /// <summary>Whether TERRAIN lies within <paramref name="maxT"/> along <paramref name="dir"/>
    /// from <paramref name="from"/>. Terrain = PASSIVE colliders on the EnemySolid layer — the
    /// passive check excludes enemy bodies (they carry EnemySolid too; without it a skeleton sees
    /// ITSELF as a wall and flips every frame, freezing in place).</summary>
    private bool TerrainHit(Vector2 from, Vector2 dir, float maxT)
    {
        // Painted terrain answers from the GRID — O(1) per sample instead of a scan over every
        // collider in the world (see TerrainProbe: that scan was the game's most expensive system).
        if (_probe.HasGrid) return _probe.RayHits(from, dir, maxT);

        foreach (var e in _terrain.GetEntities())
        {
            var box = e.Get<BoxColliderComponent>();
            if (!box.Enabled || !box.Passive || !box.ActiveLayers.Contains(CollisionLayers.EnemySolid)) continue;
            var rect = SATCollision.BoxWorldRect(box, e.Get<TransformComponent>());
            if (RayVsRect(from, dir, maxT, rect)) return true;
        }
        return false;
    }

    private static void Tint(Entity enemy, Color color)
    {
        if (!enemy.Has<SpriteInfoComponent>()) return;
        ref var sprite = ref enemy.Get<SpriteInfoComponent>();
        sprite.Color = color;
    }

    /// <summary>Faces a skinned enemy by MIRRORING it: the art is drawn facing right, so left is the
    /// same frames flipped (the animator owns the frame; this owns the direction). Quad fallbacks have
    /// no facing.</summary>
    private static void Face(Entity enemy, EnemyComponent brain)
    {
        if (!enemy.Has<SpriteInfoComponent>()) return;
        ref var sprite = ref enemy.Get<SpriteInfoComponent>();
        if (sprite.AssetKey == null) return;
        sprite.FlipHorizontally = brain.Dir < 0;
    }

    /// <summary>Skinned enemies render on the TIER tint (White at tier 0, hotter each cycle
    /// survived — the sprite carries identity, the tint carries danger); the quad fallback keeps
    /// the legacy per-kind palette colors.</summary>
    private static Color BaseColor(Entity enemy, EnemyComponent brain)
    {
        if (enemy.Has<SpriteInfoComponent>() && enemy.Get<SpriteInfoComponent>().AssetKey != null)
            return Palette.EnemyTier(brain.Tier);
        return brain.Kind == EnemyKind.Skull ? Palette.QuadSkull : Palette.QuadSkeleton;
    }

    private static float MoveToward(float value, float target, float maxDelta) =>
        value + MathHelper.Clamp(target - value, -maxDelta, maxDelta);

    private static bool RayVsRect(Vector2 origin, Vector2 dir, float maxT, CollisionRect rect)
    {
        var tMin = 0f;
        var tMax = maxT;
        for (var axis = 0; axis < 2; axis++)
        {
            var o = axis == 0 ? origin.X : origin.Y;
            var d = axis == 0 ? dir.X : dir.Y;
            var lo = axis == 0 ? rect.Left : rect.Top;
            var hi = axis == 0 ? rect.Right : rect.Bottom;
            if (MathF.Abs(d) < 1e-6f)
            {
                if (o < lo || o > hi) return false;
                continue;
            }
            var t1 = (lo - o) / d;
            var t2 = (hi - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return false;
        }
        return true;
    }

    public void Dispose()
    {
        _enemies.Dispose();
        _players.Dispose();
        _terrain.Dispose();
    }
}
