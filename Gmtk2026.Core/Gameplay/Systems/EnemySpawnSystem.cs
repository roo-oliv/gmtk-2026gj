#nullable enable
using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Creates live enemies at the scene-authored spawn points (<c>EnemySpawnComponent</c>) at world
/// start and on every reset. Every enemy spawns at TIER 0 ("low level"); <c>WorldCycleSystem</c>
/// culls and hardens them as the countdown cycles. Everything resets each run.
///
/// <para><b>This is where a WORLD's difficulty is applied, and it composes with the cycle's rather than
/// competing with it.</b> The bestiary's numbers below are world one's; <c>WorldProgress</c>'s health and
/// strength scales are baked into what is CREATED here, and <c>WorldCycleSystem</c> then multiplies the live
/// values from there every time the countdown turns over. Two multipliers on one number, applied at two
/// different moments — the world sets the floor a body starts from, the cycle raises it during the world —
/// which is why neither has to know about the other and why <c>RunFlowSystem</c> resets the cycle multiplier
/// on an advance (carrying it across would compound one world's countdown into the next one's first minute).</para>
///
/// <para><b>Count scales here too, because the markers cannot.</b> The generator's ~290 spawn markers are a
/// property of the layout, and the world is generated one world at a time from the same parameters — so the
/// extra tenth of a horde is spawned as a SECOND body beside a share of the existing posts rather than by
/// asking the generator for more. A twin is placed one body-width to the side and only where the terrain
/// actually has room for it (<see cref="TerrainProbe"/>): a missing twin costs a fraction of a percent of the
/// count, and a twin embedded in rock is a body that cannot be reached or killed.</para>
/// </summary>
public sealed class EnemySpawnSystem : ISystem<GameState>
{
    /// <summary>
    /// The bestiary's numbers. Health and contact damage are both in FIRES (see <c>PlayerTuning</c>'s
    /// class doc): the player's pool is six, so CONTACT DAMAGE IS A WHOLE COUNT OF FIRES and Hp is on
    /// the same scale against a 1.2 sword — three hits for a skeleton, two for a skull.
    ///
    /// <para><see cref="EnemyComponent.CoinsPerHit"/> is the strength dial for loot: the weakest thing
    /// in the world gives one coin per connecting blow, and anything harder gives more.</para>
    /// </summary>
    private static readonly Dictionary<EnemyKind, (float Hp, float Contact, int Coins, float Speed, bool Gravity)>
        Stats = new()
        {
            [EnemyKind.Skeleton] = (3f, 1, 1, 42, true),
            [EnemyKind.Skull] = (2f, 1, 2, 58, false),
        };

    private readonly World _world;
    private readonly EntitySet _spawnPoints;
    private readonly EntitySet _enemies;
    private readonly IDisposable _resetSubscription;
    private readonly Texture2D _pixel;
    private readonly Texture2D? _skeleton;
    private readonly Texture2D? _skull;
    private readonly WorldProgress _progress;
    private readonly TerrainProbe _probe;
    private readonly List<Entity> _toDispose = [];
    private bool _spawned;

    public bool IsEnabled { get; set; } = true;

    public EnemySpawnSystem(World world, Texture2D pixel, Texture2D? skeleton = null, Texture2D? skull = null,
        WorldProgress? progress = null)
    {
        _world = world;
        _pixel = pixel;
        _skeleton = skeleton;
        _skull = skull;
        _progress = progress ?? new WorldProgress();
        _probe = new TerrainProbe(world);
        _spawnPoints = world.GetEntities().With<EnemySpawnComponent>().With<TransformComponent>().AsSet();
        _enemies = world.GetEntities().With<EnemyComponent>().AsSet();
        _resetSubscription = world.Subscribe<RunReset>(OnReset);
        if (skeleton == null || skull == null)
            Logger.Warning($"Enemy art missing ({EnemySprites.SkeletonKey}) — enemies render as quads.");
    }

    private void OnReset(in RunReset _) => _spawned = false; // respawn on the next update

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        if (!_spawned) Respawn();
    }

    /// <summary>Maps a spawn marker's authored kind string onto the bestiary. Unknown names are a
    /// content bug, reported by name — but they spawn a skeleton rather than nothing, so a scene
    /// authored against an older bestiary still plays.</summary>
    private static EnemyKind ParseKind(string kind) => kind.ToLowerInvariant() switch
    {
        "skull" => EnemyKind.Skull,
        "skeleton" => EnemyKind.Skeleton,
        _ => EnemyKind.Skeleton,
    };

    private void Respawn()
    {
        foreach (var enemy in _enemies.GetEntities()) _toDispose.Add(enemy);
        foreach (var enemy in _toDispose) enemy.Dispose();
        _toDispose.Clear();

        var points = _spawnPoints.GetEntities();
        // Which posts get a second body. A stride rather than a random pick, so the extra tenth is spread
        // across the whole world instead of clumping in whichever rooms the enumeration reached first — and
        // so a pinned seed spawns the same horde twice.
        var extra = (int)MathF.Round(points.Length * (_progress.CountScale - 1f));
        var stride = extra > 0 ? Math.Max(1, points.Length / extra) : 0;

        var count = 0;
        var twinned = 0;
        var crowded = 0;
        var index = 0;
        var unknown = new HashSet<string>();
        foreach (var point in points)
        {
            var authored = point.Get<EnemySpawnComponent>().Kind ?? "";
            var kind = ParseKind(authored);
            if (kind == EnemyKind.Skeleton && !authored.Equals("skeleton", StringComparison.OrdinalIgnoreCase))
                unknown.Add(authored);

            var pos = point.Get<TransformComponent>().Position;
            Spawn(kind, pos, facing: (int)(pos.X / 64) % 2 == 0 ? 1 : -1);
            count++;

            if (stride > 0 && index++ % stride == 0)
            {
                if (TryTwinSpot(pos, out var beside))
                {
                    // Facing AWAY from its host, so the pair walks apart instead of grinding into each other
                    // on the frame they are born (they separate on EnemySolid, but a shove is not a patrol).
                    Spawn(kind, beside, facing: beside.X < pos.X ? -1 : 1);
                    count++;
                    twinned++;
                }
                else crowded++;
            }
        }

        _spawned = true;
        if (unknown.Count > 0)
            Logger.Warning($"Spawn markers name enemies that are not in the bestiary " +
                           $"({string.Join(", ", unknown)}) — spawned skeletons instead.");
        Logger.Info($"Enemies spawned: {count} (tier 0) for world {_progress.Number} — " +
                    $"x{_progress.HealthScale:0.00} health, x{_progress.StrengthScale:0.00} strength, " +
                    $"{twinned} extra bodies ({crowded} post(s) had no room for one).");
    }

    /// <summary>Where a post's second body stands: one body-width to either side, whichever side the terrain
    /// leaves open. Both blocked ⇒ no twin — see the class doc.</summary>
    private bool TryTwinSpot(Vector2 home, out Vector2 beside)
    {
        var step = EnemySprites.Collider.X;
        // The parity of the cell keeps the pairs from all leaning the same way without needing an RNG the
        // rest of this system does not have.
        var first = (int)(home.X / step) % 2 == 0 ? step : -step;

        beside = home + new Vector2(first, 0);
        if (Free(beside)) return true;
        beside = home - new Vector2(first, 0);
        if (Free(beside)) return true;

        beside = home;
        return false;
    }

    /// <summary>Whether a body fits with its centre here — sampled at head, middle and feet, because a cell
    /// lookup at the centre alone happily reports a spot whose top half is inside the ceiling.</summary>
    private bool Free(Vector2 centre)
    {
        if (!_probe.HasGrid) return true;   // an authored scene with no paint grid: nothing to consult
        var half = EnemySprites.Collider.Y / 2f - 1f;
        return !_probe.IsSolid(centre)
               && !_probe.IsSolid(centre - new Vector2(0, half))
               && !_probe.IsSolid(centre + new Vector2(0, half));
    }

    private void Spawn(EnemyKind kind, Vector2 pos, int facing)
    {
        var stats = Stats[kind];
        var skin = kind == EnemyKind.Skull ? _skull : _skeleton;

        var enemy = _world.CreateEntity();
        enemy.Set(new EntityInfoComponent("Enemy", kind.ToString()));
        enemy.Set(new TransformComponent(pos));
        enemy.Set(new VelocityComponent());
        // The collider is the BODY, not the art cell: both sprites are 32x32 frames with a ~10px
        // creature in the middle wearing a blue flame that reaches outside it (EnemySprites).
        enemy.Set(new BoxColliderComponent(EnemySprites.Collider,
            [CollisionLayers.Enemy, CollisionLayers.EnemySolid]));
        enemy.Set(new SpriteInfoComponent
        {
            SpriteSheet = skin ?? _pixel,
            AssetKey = skin != null ? EnemySprites.Key(kind) : null,
            Source = skin != null ? EnemySprites.CellRect(0) : new Rectangle(0, 0, 1, 1),
            // 1:1 — one art pixel is one world pixel, the same as terrain and the player.
            Size = skin != null ? new Vector2(EnemySprites.Cell) : EnemySprites.Collider,
            Origin = skin != null ? EnemySprites.Origin(kind) : new Vector2(0.5f, 0.5f),
            Color = Color.White, // behaviour retints per state/tier every frame
            Target = RenderTargetID.Main,
            LayerDepth = 0.68f,
        });
        enemy.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        if (skin != null) enemy.Set(new SpriteAnimationComponent { Frames = EnemySprites.Clip(kind) });
        // The world's scales are applied ONCE, here, to what the body is made of — the cycle's step then
        // multiplies these live values as the countdown turns over.
        enemy.Set(new HealthComponent(stats.Hp * _progress.HealthScale));
        enemy.Set(new EnemyComponent(kind)
        {
            Home = pos,
            // Rounded to a WHOLE count of hearts, the same rule the cycle's step follows and for the same
            // reason: a heart is an icon in a row and there is no half of one to take. Below x1.5 the world
            // scale therefore buys nothing here, which is deliberate — the boss (NecromancerSystem) rounds
            // his contact damage identically, so the two never disagree about what a world is worth.
            ContactDamage = MathF.Max(1f, MathF.Round(stats.Contact * _progress.StrengthScale)),
            CoinsPerHit = stats.Coins,
            MoveSpeed = stats.Speed,
            UsesGravity = stats.Gravity,
            Dir = facing,
            // Deterministic per-position phase, so a crowd of skulls never bobs in lockstep.
            Phase = MathF.Abs(pos.X * 0.021f + pos.Y * 0.013f) % MathF.Tau,
        });
    }

    public void Dispose()
    {
        _resetSubscription.Dispose();
        _spawnPoints.Dispose();
        _enemies.Dispose();
        _probe.Dispose();
    }
}
