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
/// The three enemy brains + the boss, in one prototype system (Dead-Cells-simple):
/// <list type="bullet">
///   <item><b>Walker</b> — patrols: walks its platform, flipping at walls and ledges (short
///   forward/down probes against terrain).</item>
///   <item><b>Flyer</b> — hovers with a bob at home; drifts toward the player in range.</item>
///   <item><b>Lunger</b> — waits; telegraphed windup (tint), then a fast horizontal lunge,
///   then recovery.</item>
///   <item><b>Boss</b> — a heavier leashed lunger guarding the mid-world gate, with a longer,
///   louder telegraph: an accelerating color flash counts down to the charge.</item>
/// </list>
/// Hurt (set by <c>AttackSystem</c>) staggers any of them briefly. Movement writes Velocity;
/// terrain collision resolves on the EnemySolid layer like any body.
/// </summary>
public sealed class EnemyBehaviorSystem : ISystem<GameState>
{
    private const float LungerWindupSeconds = 0.45f;
    private const float BossWindupSeconds = 0.85f;

    private readonly EntitySet _enemies;
    private readonly EntitySet _players;
    private readonly EntitySet _terrain;
    private readonly PlayerTuning _t;

    public bool IsEnabled { get; set; } = true;

    public EnemyBehaviorSystem(World world, PlayerTuning tuning)
    {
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

        foreach (var enemy in _enemies.GetEntities())
        {
            var brain = enemy.Get<EnemyComponent>();
            var vel = enemy.Get<VelocityComponent>();
            var pos = enemy.Get<TransformComponent>().Position;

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
                case EnemyKind.Walker: Walker(enemy, brain, vel, pos); break;
                case EnemyKind.Flyer: Flyer(brain, vel, pos, playerPos, state.TotalTime); break;
                case EnemyKind.Lunger: Lunger(brain, vel, pos, playerPos, dt, range: 300, lungeSpeed: 550); break;
                case EnemyKind.Boss:
                    Lunger(brain, vel, pos, playerPos, dt, range: 380, lungeSpeed: 585, leash: 430,
                        windupSeconds: BossWindupSeconds);
                    break;
            }

            var tint = brain.State == EnemyState.Windup
                ? brain.Kind == EnemyKind.Boss ? BossChargeFlash(brain.StateTimer) : Palette.EnemyWindup
                : BaseColor(brain.Kind);
            Tint(enemy, tint);
        }
    }

    private void Walker(Entity enemy, EnemyComponent brain, VelocityComponent vel, Vector2 pos)
    {
        var box = enemy.Get<BoxColliderComponent>();
        var half = box.Size / 2f;

        // Flip at walls (short forward probe) and at ledges (short down probe past the front edge).
        var front = new Vector2(pos.X + brain.Dir * (half.X + 6), pos.Y);
        if (TerrainHit(pos, new Vector2(brain.Dir, 0), half.X + 14) ||
            !TerrainHit(front, new Vector2(0, 1), half.Y + 26))
        {
            brain.Dir = -brain.Dir;
        }

        vel.Current.X = brain.Dir * brain.MoveSpeed;
        brain.State = EnemyState.Move;
    }

    private void Flyer(EnemyComponent brain, VelocityComponent vel, Vector2 pos, Vector2? playerPos, float time)
    {
        var bobbedHome = brain.Home + new Vector2(0, MathF.Sin(time * 2.1f) * 18f);
        var chasing = playerPos is { } p && Vector2.Distance(p, pos) < 420;
        var target = chasing ? playerPos!.Value : bobbedHome;

        var to = target - pos;
        var dist = to.Length();
        vel.Current = dist < 6f
            ? Vector2.Zero
            : to / dist * (chasing ? brain.MoveSpeed : brain.MoveSpeed * 0.55f);
        brain.State = EnemyState.Move;
    }

    private void Lunger(EnemyComponent brain, VelocityComponent vel, Vector2 pos, Vector2? playerPos,
        float dt, float range, float lungeSpeed, float leash = 0, float windupSeconds = LungerWindupSeconds)
    {
        switch (brain.State)
        {
            case EnemyState.Windup:
                brain.StateTimer -= dt;
                vel.Current.X = 0;
                if (brain.StateTimer <= 0)
                {
                    brain.State = EnemyState.Lunge;
                    brain.StateTimer = 0.38f;
                }
                break;

            case EnemyState.Lunge:
                brain.StateTimer -= dt;
                vel.Current.X = brain.Dir * lungeSpeed;
                if (brain.StateTimer <= 0)
                {
                    brain.State = EnemyState.Recover;
                    brain.StateTimer = 0.7f;
                }
                break;

            case EnemyState.Recover:
                brain.StateTimer -= dt;
                vel.Current.X = MoveToward(vel.Current.X, 0, 1600 * dt);
                if (brain.StateTimer <= 0) brain.State = EnemyState.Idle;
                break;

            default: // Idle
                vel.Current.X = 0;
                // A leashed boss strolls back to its arena post.
                if (leash > 0 && MathF.Abs(pos.X - brain.Home.X) > leash)
                    vel.Current.X = MathF.Sign(brain.Home.X - pos.X) * brain.MoveSpeed;
                if (playerPos is { } p &&
                    MathF.Abs(p.X - pos.X) < range && MathF.Abs(p.Y - pos.Y) < 140)
                {
                    brain.Dir = MathF.Sign(p.X - pos.X) >= 0 ? 1 : -1;
                    brain.State = EnemyState.Windup;
                    brain.StateTimer = windupSeconds;
                }
                break;
        }
    }

    /// <summary>Whether TERRAIN lies within <paramref name="maxT"/> along <paramref name="dir"/>
    /// from <paramref name="from"/>. Terrain = PASSIVE colliders on the EnemySolid layer — the
    /// passive check excludes enemy bodies (they carry EnemySolid too; without it a walker sees
    /// ITSELF as a wall and flips every frame, freezing in place).</summary>
    private bool TerrainHit(Vector2 from, Vector2 dir, float maxT)
    {
        foreach (var e in _terrain.GetEntities())
        {
            var box = e.Get<BoxColliderComponent>();
            if (!box.Enabled || !box.Passive || !box.ActiveLayers.Contains(CollisionLayers.EnemySolid)) continue;
            var rect = SATCollision.BoxWorldRect(box, e.Get<TransformComponent>());
            if (RayVsRect(from, dir, maxT, rect)) return true;
        }
        return false;
    }

    /// <summary>The boss's charge telegraph: a windup↔body color flash that speeds up as the
    /// lunge approaches. The flash phase is the integral of a linearly rising frequency (3→14 Hz
    /// over the windup), so the blink accelerates smoothly into a buzz right before launch.</summary>
    private static Color BossChargeFlash(float stateTimer)
    {
        const float startHz = 3f, endHz = 14f;
        var t = MathHelper.Clamp(BossWindupSeconds - stateTimer, 0, BossWindupSeconds);
        var phase = startHz * t + (endHz - startHz) * t * t / (2f * BossWindupSeconds);
        return (int)(phase * 2) % 2 == 0 ? Palette.EnemyWindup : Palette.Boss;
    }

    private static void Tint(Entity enemy, Color color)
    {
        if (!enemy.Has<SpriteInfoComponent>()) return;
        ref var sprite = ref enemy.Get<SpriteInfoComponent>();
        sprite.Color = color;
    }

    private static Color BaseColor(EnemyKind kind) => kind switch
    {
        EnemyKind.Walker => Palette.Walker,
        EnemyKind.Flyer => Palette.Flyer,
        EnemyKind.Lunger => Palette.Lunger,
        _ => Palette.Boss,
    };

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
