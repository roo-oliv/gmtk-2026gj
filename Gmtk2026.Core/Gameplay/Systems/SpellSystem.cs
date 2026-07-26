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
using MonoDreams.Extensions.Monogame;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The ATTACK SPELLS her items grant: a ring of red fires that turns around her, and seekers the game
/// throws at whatever is nearest. Both are the Necromancer's two patterns handed to the player —
/// deliberately, since she has already been taught to read them from the other side of the room.
///
/// <para><b>Nothing here is bound to a key.</b> The player has ONE attack input (J/X for the broom); a
/// spell is what the loadout does on its own. So the ring is always on for as long as she holds the item
/// and the seekers fire on their own beat, which is also what makes the items feel like they are fighting
/// FOR her rather than like a second weapon she has to remember she owns.</para>
///
/// <para><b>Copies of the seeker item add PROJECTILES, not rate</b> (<c>ItemStat.Seeker</c>). Both were on
/// the table and the count wins for two reasons: a cooldown compounds toward zero, so a stacked build ends
/// up with a continuous stream in which no individual shot is legible — the exact failure the boss's fan
/// spacing exists to avoid — while a volley of four keeps the beat and the reading; and extra projectiles
/// SPREAD, each taking the nearest target not already spoken for, so a stack answers a crowd instead of
/// over-killing one skeleton. It also keeps the item's value linear and honest against the fixed beat.</para>
///
/// <para><b>Spells scale on their own multiplier</b> (<c>ItemStat.SpellDamage</c>), never on sword damage.
/// One stat per item is the house rule, and the consequence here is the good one: a sword build and a spell
/// build are different builds rather than the same build with extra sparkles.</para>
///
/// <para><b>A spell hit pays no coins.</b> It publishes <see cref="EnemyStruck"/> — so the blow sounds and
/// the collider flashes like any other — with <c>Coins: 0</c>, because an always-on hitbox that also minted
/// currency would make standing next to something tough a coin faucet. A spell KILL pays in full
/// (<see cref="EnemyDied"/> with rewards), since a kill is a kill and the blue fire it sheds is the health
/// economy, not a weapon's reward.</para>
///
/// <para><b>Spell fires carry no collider</b>, for <c>NecromancerAttackSystem</c>'s reason exactly: a
/// projectile on the Enemy layer becomes an enemy to everything that queries one — the sword, the minimap,
/// the countdown cull. The overlap test is done here by hand against the same boxes <c>AttackSystem</c>
/// tests, and the Necromancer is checked separately because he carries no <c>EnemyComponent</c>.</para>
///
/// <para>Positions are left fractional; <c>SpritePrepSystem(pixelPerfectRendering: true)</c> snaps what is
/// DRAWN to whole world pixels, so the ring keeps its precision and the screen keeps the one-pixel rule.</para>
/// </summary>
public sealed class SpellSystem : ISystem<GameState>
{
    // ── The ring ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>Halo radius. Sized against the BODY (8x18) rather than against the room: at 26px the fires
    /// clear her silhouette by a comfortable margin and still sit well inside the forward swing's ~60px
    /// reach, so the ring is a thing wrapped around her and never a second, longer weapon.</summary>
    private const float OrbitRadius = 26f;

    /// <summary>Radians per second — 62px/s at the rim, slower than her run (144px/s), so running through a
    /// skeleton drags the ring across it rather than teleporting a fire past.</summary>
    private const float OrbitSpeed = 2.4f;

    /// <summary>Hearts per touch, before the spell multiplier. A skeleton is 3: one fire grinds one down in
    /// ~3.7s against the sword's ~1s, which is the intended shape — the ring is chip damage that never
    /// misses and never asks for an input, not a replacement for swinging.</summary>
    private const float OrbitDamage = 0.45f;

    /// <summary>How long a ring fire needs before it can bite again (see
    /// <c>SpellFireComponent.Cooldown</c>). Also the ring's audible tempo, since every connecting hit sounds
    /// through <see cref="EnemyStruck"/> — much faster and a stacked ring is a drone.</summary>
    private const float OrbitHitCooldown = 0.55f;

    /// <summary>The ring's hitbox per fire: the 8px art's core, not its taper. Same judgement as the boss's
    /// flames — being burned by the wisp at the top of a flame reads as a bug.</summary>
    private static readonly Vector2 OrbitHitbox = new(6, 6);

    // ── The seekers ──────────────────────────────────────────────────────────────────────────────

    /// <summary>The volley's beat. Long enough that a volley is an EVENT — you see it leave, you see it
    /// land — rather than a stream.</summary>
    private const float SeekInterval = 1.8f;

    /// <summary>The retry when the room is empty. A volley that found nothing must not burn the whole
    /// interval on empty air, or walking into a fight costs up to 1.8s of silence from an item whose whole
    /// promise is that it fights without being asked.</summary>
    private const float SeekRetry = 0.25f;

    /// <summary>Hearts per seeker, before the multiplier — three quarters of a sword blow, once every
    /// <see cref="SeekInterval"/>. It is aimed and it travels, so it is worth more per hit than a ring fire
    /// and much less per second.</summary>
    private const float SeekerDamage = 0.9f;

    private const float SeekerSpeed = 165f;

    /// <summary>How fast a seeker may turn. Capped rather than free: a projectile that corrects instantly is
    /// a hitscan with a delay, and the arc is the whole reason the shot is watchable.</summary>
    private const float SeekerTurn = 5.5f;

    /// <summary>Flight time — 396px at speed, comfortably past the far edge of a 427px view.</summary>
    private const float SeekerSeconds = 2.4f;

    private static readonly Vector2 SeekerHitbox = new(6, 6);

    /// <summary>How far a seeker must have travelled before rock can stop it. Launched from her centre, a
    /// seeker's first few pixels are inside the wall she may be standing against; testing from frame one
    /// makes a fire puff out on the spot every time she hugs a corner.</summary>
    private const float SeekerArmDistance = 12f;

    // ── Drawing ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>In FRONT of the player (0.70) for the near half of the ring, and BEHIND her for the far
    /// half. Two numbers rather than one is what makes a flat circle of sprites read as a ring going round
    /// her instead of a decal painted over her chest.</summary>
    private const float FireDepthFront = 0.73f;
    private const float FireDepthBehind = 0.66f;

    private readonly World _world;
    private readonly PlayerTuning _t;
    private readonly Texture2D _pixel;
    private readonly Texture2D? _redFire;
    private readonly WorldProgress _progress;

    private readonly EntitySet _players;
    private readonly EntitySet _enemies;
    private readonly EntitySet _boss;
    private readonly EntitySet _fires;
    private readonly TerrainProbe _probe;
    private readonly List<Entity> _doomed = [];
    private readonly List<Entity> _taken = [];
    private readonly List<IDisposable> _subscriptions = [];

    private float _orbitPhase;
    private float _seekTimer = SeekInterval;
    private bool _clearRequested;

    public bool IsEnabled { get; set; } = true;

    public SpellSystem(World world, PlayerTuning tuning, Texture2D pixel, Texture2D? redFire,
        WorldProgress progress)
    {
        _world = world;
        _t = tuning;
        _pixel = pixel;
        _redFire = redFire;
        _progress = progress;

        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .AsSet();
        _enemies = world.GetEntities()
            .With<EnemyComponent>()
            .With<HealthComponent>()
            .With<TransformComponent>()
            .With<BoxColliderComponent>()
            .AsSet();
        _boss = world.GetEntities()
            .With<NecromancerComponent>()
            .With<TransformComponent>()
            .With<BoxColliderComponent>()
            .AsSet();
        _fires = world.GetEntities().With<SpellFireComponent>().With<TransformComponent>().AsSet();
        _probe = new TerrainProbe(world);

        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) => _clearRequested = true));

        if (redFire == null)
            Logger.Warning($"Spell fire art missing ({FireSprites.RedKey}) — spells render as quads.");
    }

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            // Every fire out, silently: the world these belonged to is being thrown away, and a puff of
            // embers over a regenerating level is a ghost of the last run. The ring rebuilds itself on the
            // next frame from the items she still holds, which is the whole reason it is reconciled rather
            // than created on pickup.
            foreach (var fire in _fires.GetEntities()) _doomed.Add(fire);
            Sweep(sparks: false);
            _seekTimer = SeekInterval;
        }
        if (!IsEnabled) return;

        var dt = state.Time;
        _orbitPhase = (_orbitPhase + OrbitSpeed * dt) % MathF.Tau;

        foreach (var player in _players.GetEntities())
        {
            var loadout = player.Get<PlayerLoadoutComponent>();
            var origin = player.Get<TransformComponent>().Position;

            Ring(loadout, origin, dt);

            _seekTimer -= dt;
            if (_seekTimer <= 0f) Volley(loadout, origin);
            break;
        }

        Fly(dt);
        Sweep(sparks: true);
    }

    // ── The ring ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Reconciles the halo against the item count and sweeps it round her.
    ///
    /// <para><b>Reconciled every frame rather than built on pickup.</b> It is one comparison, it cannot
    /// drift, and it covers every way the inventory can change — chest, ground pickup, discard, run reset,
    /// world advance — without any of them having to know the ring exists. That is <c>PlayerStatsSystem</c>'s
    /// argument for the pools, and it applies here for the same reason.</para>
    /// </summary>
    private void Ring(PlayerLoadoutComponent loadout, Vector2 origin, float dt)
    {
        var want = loadout.OrbitFires;
        // A ring fire is PERMANENT, so its damage is re-priced every frame instead of baked at birth: a
        // spell-damage item picked up now should strengthen the ring she is already wearing.
        var damage = OrbitDamage * loadout.SpellMultiplier;
        var have = 0;

        foreach (var fire in _fires.GetEntities())
        {
            var f = fire.Get<SpellFireComponent>();
            if (!f.Orbiting) continue;
            if (f.Slot >= want)
            {
                // Slots are only ever created contiguously from `have` upward, so "slot past the end" is
                // exactly the set of fires an item loss orphaned.
                _doomed.Add(fire);
                continue;
            }

            have++;
            f.Damage = damage;
            f.Cooldown = MathF.Max(0f, f.Cooldown - dt);

            var angle = _orbitPhase + f.Slot * MathF.Tau / want;
            var at = origin + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * OrbitRadius;
            fire.Get<TransformComponent>().Position = at;

            // The near half passes in front of her, the far half behind. cos < 0 is the far side because
            // the ring is swept from the +x axis; the two depths straddle the player's own 0.70.
            ref var sprite = ref fire.Get<SpriteInfoComponent>();
            sprite.LayerDepth = MathF.Sin(angle) >= 0f ? FireDepthFront : FireDepthBehind;

            if (f.Cooldown > 0f) continue;
            var box = new CollisionRect(at - OrbitHitbox / 2f, OrbitHitbox);
            // The blow travels the way the fire is going — tangentially — so the spark and the enemy's
            // knockback read as being swatted by something in orbit rather than pushed from her centre.
            var along = new Vector2(-MathF.Sin(angle), MathF.Cos(angle));
            if (Strike(box, along, f.Damage)) f.Cooldown = OrbitHitCooldown;
        }

        for (var slot = have; slot < want; slot++) Spawn(origin, damage, orbiting: true, slot);
    }

    // ── The seekers ──────────────────────────────────────────────────────────────────────────────

    /// <summary>One volley: a fire per copy of the item, each at the nearest target not already spoken
    /// for. An empty room re-arms on the short retry instead of spending the beat.</summary>
    private void Volley(PlayerLoadoutComponent loadout, Vector2 origin)
    {
        var count = loadout.Seekers;
        if (count <= 0)
        {
            _seekTimer = SeekInterval;
            return;
        }

        var damage = SeekerDamage * loadout.SpellMultiplier;
        _taken.Clear();
        for (var i = 0; i < count; i++)
        {
            // Exclusive first, so a stack SPREADS; falling back to a taken target rather than firing
            // nothing, so the last copy in a one-enemy room is never a dead item.
            var target = Nearest(origin, exclusive: true);
            if (!target.IsAlive) target = Nearest(origin, exclusive: false);
            if (!target.IsAlive) break;
            _taken.Add(target);

            var to = target.Get<TransformComponent>().Position - origin;
            var heading = to.LengthSquared() > 1e-4f ? Vector2.Normalize(to) : new Vector2(1, 0);
            var fire = Spawn(origin, damage, orbiting: false, slot: 0);
            var f = fire.Get<SpellFireComponent>();
            f.Velocity = heading * SeekerSpeed;
            f.Target = target;
            f.Life = SeekerSeconds;
        }

        var fired = _taken.Count;
        _taken.Clear();
        _seekTimer = fired > 0 ? SeekInterval : SeekRetry;
        if (fired > 0)
            Logger.Debug($"[spells] World {_progress.Number}: {fired} seeker(s) away at {damage:0.00} each.");
    }

    /// <summary>
    /// The nearest thing worth burning inside <c>PlayerTuning.EnemyChaseRadius</c> — the same distance at
    /// which an enemy notices HER, so "if it can see you, your fires can reach it" is one number rather
    /// than two that drift apart.
    ///
    /// <para>The Necromancer is a candidate even though he is not in the bestiary set: a seeker is most
    /// wanted in the one fight where she cannot always afford to be in sword range.</para>
    /// </summary>
    private Entity Nearest(Vector2 from, bool exclusive)
    {
        var best = default(Entity);
        var bestDistance = _t.EnemyChaseRadius * _t.EnemyChaseRadius;

        foreach (var enemy in _enemies.GetEntities())
        {
            if (exclusive && _taken.Contains(enemy)) continue;
            var distance = Vector2.DistanceSquared(from, enemy.Get<TransformComponent>().Position);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = enemy;
        }
        foreach (var boss in _boss.GetEntities())
        {
            if (boss.Get<NecromancerComponent>().Defeated) continue;
            if (exclusive && _taken.Contains(boss)) continue;
            var distance = Vector2.DistanceSquared(from, boss.Get<TransformComponent>().Position);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = boss;
        }
        return best;
    }

    /// <summary>Steers and advances every seeker, and ends the ones that connected, hit rock or ran out.</summary>
    private void Fly(float dt)
    {
        foreach (var fire in _fires.GetEntities())
        {
            var f = fire.Get<SpellFireComponent>();
            if (f.Orbiting) continue;

            f.Life -= dt;
            var transform = fire.Get<TransformComponent>();

            // A dead target is not replaced — the fire keeps its heading and burns out. Re-acquiring would
            // turn a volley aimed at a crowd into a missile shopping for whoever is left.
            if (f.Target.IsAlive && f.Target.Has<TransformComponent>())
            {
                var to = f.Target.Get<TransformComponent>().Position - transform.Position;
                if (to.LengthSquared() > 1e-4f)
                {
                    var want = Vector2.Normalize(to) * SeekerSpeed;
                    // Turn toward the target at a capped rate: a lerp on the VELOCITY would slow the fire
                    // down through every correction, so the direction is steered and the speed restored.
                    var steered = f.Velocity + (want - f.Velocity) * MathF.Min(1f, SeekerTurn * dt);
                    if (steered.LengthSquared() > 1e-4f)
                        f.Velocity = Vector2.Normalize(steered) * SeekerSpeed;
                }
            }

            transform.Position += f.Velocity * dt;

            var box = new CollisionRect(transform.Position - SeekerHitbox / 2f, SeekerHitbox);
            var blow = f.Velocity.LengthSquared() > 1e-4f ? Vector2.Normalize(f.Velocity) : new Vector2(1, 0);
            var spent = Strike(box, blow, f.Damage);

            var armed = (SeekerSeconds - f.Life) * SeekerSpeed > SeekerArmDistance;
            if (spent || f.Life <= 0f || (armed && _probe.IsSolid(transform.Position))) _doomed.Add(fire);
        }
    }

    // ── Damage ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Burns everything overlapping <paramref name="box"/>, by the same contract <c>AttackSystem</c> uses:
    /// health, stagger, knockback, <see cref="EnemyStruck"/> for the feedback and <see cref="EnemyDied"/>
    /// for the kill — never a second way to kill something. Returns whether anything was touched.
    ///
    /// <para><c>Coins: 0</c> is the one deliberate difference (see the class doc): the sword is what shakes
    /// change loose, a spell only pays when it finishes something.</para>
    /// </summary>
    private bool Strike(CollisionRect box, Vector2 dir, float damage)
    {
        var any = false;

        foreach (var enemy in _enemies.GetEntities())
        {
            var rect = SATCollision.BoxWorldRect(
                enemy.Get<BoxColliderComponent>(), enemy.Get<TransformComponent>());
            if (!box.Intersects(rect)) continue;

            var health = enemy.Get<HealthComponent>();
            // Already dead, waiting for Sweep. Disposing mid-enumeration is not allowed, so a kill lives one
            // more frame — and without this guard the next fire in the ring kills it a second time and
            // DebrisSystem pays out two bodies and two blue fires for one skeleton.
            if (health.Current <= 0f) continue;

            any = true;
            health.Current -= damage;

            var brain = enemy.Get<EnemyComponent>();
            var at = enemy.Get<TransformComponent>().Position;
            _world.Publish(new EnemyStruck(at, dir, Coins: 0));
            brain.State = EnemyState.Hurt;
            brain.StateTimer = 0.18f;
            if (enemy.Has<VelocityComponent>())
            {
                // A third of the sword's shove: a spell is a burn, not a blow, and a ring that punted
                // everything out of itself could never land a second tick.
                var vel = enemy.Get<VelocityComponent>();
                vel.Current.X = dir.X != 0 ? dir.X * _t.SlashKnockback * 0.33f : vel.Current.X;
            }

            if (health.Current > 0) continue;
            _world.Publish(new EnemyDied(brain.Kind, at, dir, Rewards: true));
            Logger.Info($"{brain.Kind} burned down by a spell.");
            _doomed.Add(enemy);
        }

        foreach (var boss in _boss.GetEntities())
        {
            if (boss.Get<NecromancerComponent>().Defeated) continue;
            var rect = SATCollision.BoxWorldRect(
                boss.Get<BoxColliderComponent>(), boss.Get<TransformComponent>());
            if (!box.Intersects(rect)) continue;

            any = true;
            // He is never knocked back and pays nothing per blow; what a hit on him buys is his
            // regeneration clock, which is NecromancerSystem's business to answer.
            _world.Publish(new NecromancerStruck(boss.Get<TransformComponent>().Position, damage));
        }

        return any;
    }

    // ── Lifecycle ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Births a fire in either shape. Everything about being a spell fire is here, once; what
    /// makes it a ring member or a seeker is the caller's.</summary>
    private Entity Spawn(Vector2 position, float damage, bool orbiting, int slot)
    {
        var fire = _world.CreateEntity();
        fire.Set(new EntityInfoComponent(orbiting ? "SpellRingFire" : "SpellSeeker"));
        fire.Set(new TransformComponent(position));

        var lit = _redFire != null;
        fire.Set(new SpriteInfoComponent
        {
            SpriteSheet = _redFire ?? _pixel,
            AssetKey = lit ? FireSprites.RedKey : null,
            Source = lit ? FireSprites.CellRect(0) : new Rectangle(0, 0, 1, 1),
            // The 8px cell at 1:1 — the camera's zoom is the only magnification in this game.
            Size = lit ? new Vector2(FireSprites.Cell) : new Vector2(6, 6),
            // CENTRE-anchored, unlike the boss's base-anchored flames: these are not standing on anything,
            // and a ring hung off its members' feet is visibly off-centre from the body it circles.
            Origin = lit ? new Vector2(FireSprites.Cell / 2f) : new Vector2(0.5f, 0.5f),
            Color = lit ? Color.White : Palette.LifeFire,
            Target = RenderTargetID.Main,
            LayerDepth = FireDepthFront,
        });
        fire.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        if (lit)
            fire.Set(new SpriteAnimationComponent
            {
                Frames = FireSprites.Clip(FireSprites.Flame.Spent),
                // Desynchronise the flicker off the slot (no RNG in a deterministic sim): a ring pulsing in
                // lockstep reads as one object with four heads, the boss ring's lesson.
                Time = slot * 0.037f + MathF.Abs(position.X * 0.013f) % 1f,
            });

        fire.Set(new SpellFireComponent { Damage = damage, Orbiting = orbiting, Slot = slot });
        return fire;
    }

    private void Sweep(bool sparks)
    {
        foreach (var fire in _doomed)
        {
            if (!fire.IsAlive) continue;
            // Enemies killed by a spell land in the same list, and they must NOT throw a spell fire's
            // embers — DebrisSystem already answered their death with a body and a blue fire.
            if (sparks && fire.Has<SpellFireComponent>())
                _world.Publish(new ParticleBurst(fire.Get<TransformComponent>().Position, Palette.LifeFire,
                    Count: 7, Speed: 54f, Seconds: 0.22f, Size: 2f, GravityScale: -0.18f, Drag: 3.5f));
            fire.Dispose();
        }
        _doomed.Clear();
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _players.Dispose();
        _enemies.Dispose();
        _boss.Dispose();
        _fires.Dispose();
        GC.SuppressFinalize(this);
    }
}
