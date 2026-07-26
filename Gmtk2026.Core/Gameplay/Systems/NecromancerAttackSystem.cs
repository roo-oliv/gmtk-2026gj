using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.Extensions.Monogame;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The Necromancer's two flame patterns — the whole of the fight, since he himself never moves.
///
/// <para><b>He alternates a RING and a VOLLEY, and they ask opposite things of the player.</b> The
/// ORBIT hangs <see cref="RingFlames"/> flames on a turning circle around him: it is the keep-away
/// pattern, and closing to sword range means timing a gap in a ring whose direction and speed the
/// telegraph already showed. The FLIGHT fires <see cref="FlyVolleys"/> aimed fans outward: it is the
/// come-here pattern, since the fan's gaps WIDEN with distance (world one's pair is <see cref="FlyStep"/>
/// = 0.5 rad apart, so 30px at 60px from him and 60px at 120px) — standing off and reading it is safe,
/// but nothing is being hit while she does. Between the two there is <see cref="RestSeconds"/> of quiet,
/// which is the only window his regeneration can be beaten in.</para>
///
/// <para><b>World one is where the fight is LEARNED, and the ladder is where it is fought</b>
/// (<see cref="FlamesPerWorld"/>). The first Necromancer casts a three-flame ring and two-flame volleys —
/// few enough that both patterns are read on their first pass, which is all a boss met once per run gets.
/// Every world after adds ONE flame to each, so the density that makes him a bullet-hell arrives on the
/// same ladder as the items that answer it, rather than in the fight where she has neither.</para>
///
/// <para><b>Every flame is telegraphed, and the telegraph is the SAME ENTITY.</b> A flame is born white
/// and harmless for <c>BossFireSprites.TelegraphSeconds</c>, then turns purple and bites — one entity
/// changing two fields, never a white one disposed and a purple one created in its place. That is not
/// tidiness: the promise the warning makes is "the fire will be exactly HERE", and a spawn-and-swap is
/// how a telegraph ends up a pixel out, or a frame late, and stops being a promise at all.</para>
///
/// <para><b>A LOOP may run while it warns; a FLIGHT may not.</b> The ring turns through its white phase,
/// because an orbit repeats — showing it costs the pattern nothing and hands the player the two facts she
/// needs (which way, how fast). A flying flame instead hangs at its muzzle while white: let it travel and
/// the telegraph SPENDS the flight, so the flame crosses her harmlessly and ignites somewhere behind her.
/// The rule is "a telegraph shows the threat without consuming it", and the two patterns land on opposite
/// sides of it.</para>
///
/// <para><b>Rock stops a flight and not the ring</b>, read off the tile grid (<c>TerrainProbe</c>, the
/// same O(1) cell lookup the AI probes and the falling coins use — not the collider list). A flame
/// crossing the room has to be stopped by a terrace, or it burns her through a wall she is hiding behind;
/// a flame bound to him sweeps the floor he is standing on by construction, and extinguishing it there
/// would break the ring on every revolution. Both endings are the same ending: the flame goes out and
/// throws its embers, so a wall hit reads as an impact rather than as a disappearance.</para>
///
/// <para><b>Damage is <c>EnemyContactSystem</c>'s, done by hand.</b> Flames carry no collider — they are
/// not bodies, and putting them on the Enemy layer would have made them enemies to everything that
/// queries one (the sword, the minimap, the countdown cull). So the overlap test lives here, and what it
/// does on a hit is copied exactly: the invulnerability window is respected and re-armed, the knockback
/// and input lock are the tuning's own, <see cref="PlayerDamaged"/> is published (which is what buys the
/// hurt sound and the camera shake — this system publishes neither directly), and an emptied pool ends the
/// run through the same <see cref="RunReset"/>. There is one way to hurt the player and this is not a
/// second one.</para>
///
/// <para><b>Positions are left fractional on purpose.</b> An orbit angle and a flight vector are
/// continuous; <c>SpritePrepSystem(pixelPerfectRendering: true)</c> snaps the DRAWN position to whole
/// world pixels, so the sim keeps its precision and the screen keeps the one-pixel-size rule. Rounding the
/// simulation instead would make a slow ring visibly stair-step.</para>
/// </summary>
public sealed class NecromancerAttackSystem : ISystem<GameState>
{
    // ── The ladder ───────────────────────────────────────────────────────────────────────────────

    /// <summary>What a world advance is worth, for BOTH patterns and in one place: the two counts below are
    /// world one's, and everything that casts reads the derived properties. Sprinkling <c>+ Index</c> at
    /// the call sites is how the ring and the fan end up ramping at different rates by accident.</summary>
    private const int FlamesPerWorld = 1;

    /// <summary>Ring size this world. 3 / 4 / 5 / 6 / 7 over worlds one to five.</summary>
    private int RingFlames => OrbitFlames + _progress.Index * FlamesPerWorld;

    /// <summary>Volley size this world. 2 / 3 / 4 / 5 / 6 over worlds one to five — so the pair becomes a
    /// true centred fan in world two and only then starts filling in.</summary>
    private int FanFlames => FlyFlames + _progress.Index * FlamesPerWorld;

    // ── The ring ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>Three flames, a turning triangle — world one's ring, and the smallest count that is still a
    /// ring: two are a bar sweeping past, which offers no gap to time because the gap is everywhere the bar
    /// is not. At <see cref="OrbitRadius"/> the rim is 251px around, so neighbours sit an 84px arc apart,
    /// where she needs 12px of it (an 8px body threading two 4px hitboxes). Four left 63px, and the six it
    /// started at left the 42px that had her closing on a dodge she was TOLD about rather than one she saw
    /// coming. The first fight has to be one she solves while it is happening.
    ///
    /// <para>Up the ladder the arcs are 84 / 63 / 50 / 42 / 36px for 3..7 flames: the ring crowds without
    /// ever closing, since even seven leave three times the clearance a body needs. That is the intended
    /// shape — the ring's job is to price sword range, and a ring that cannot be entered at all would make
    /// his regeneration unbeatable rather than the fight hard.</para></summary>
    private const int OrbitFlames = 3;

    /// <summary>Ring radius. Deliberately just outside the forward swing's reach (~60px from her centre,
    /// so she must be within ~64px of him to connect): the ring is exactly the thing standing between her
    /// and sword range, rather than decoration she can ignore or a cage she cannot enter.</summary>
    private const float OrbitRadius = 40f;

    /// <summary>Radians per second — 68px/s at the rim, half her run speed, so a gap can be walked into
    /// rather than only jumped through.</summary>
    private const float OrbitSpeed = 1.7f;

    /// <summary>The purple phase is EXACTLY one revolution, derived rather than typed: a ring that stops
    /// half-swept leaves the flames somewhere arbitrary, and a player who has read one lap has read the
    /// whole pattern.</summary>
    private static readonly float OrbitSeconds = MathF.Tau / OrbitSpeed;

    // ── The volley ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Three fans on a fixed beat, each re-aimed at where she is NOW — one fan is dodged by
    /// standing still and waiting, three punish that. The one dial that did NOT come down with the others:
    /// the beat is the question repeated, and dropping a volley shortens the pattern, which only brings the
    /// next one forward. Fewer flames per cast is a difficulty cut; fewer casts is mostly a faster cycle.</summary>
    private const int FlyVolleys = 3;
    private const float FlyVolleyGap = 0.9f;

    /// <summary>World one throws PAIRS rather than fans: one flame on the aim line and one wing, which is
    /// the least a volley can be and still be a volley — a lone shot has nothing to punish a lazy dodge,
    /// and three flames re-aimed three times was the thing making the first Necromancer a wall of purple.
    /// Which flame rides the aim line is <see cref="CastVolley"/>'s business, and it matters more now than
    /// it did: a two-flame fan centred the old way straddles her, so standing still would DODGE the
    /// pattern whose whole job is to be answered.</summary>
    private const int FlyFlames = 2;

    /// <summary>Radians between NEIGHBOURS, which is what the spread has to become once the count climbs a
    /// ladder. A fixed total width subdivided by a growing count collapses: 1.2 rad shared by six flames is
    /// 0.24 rad, i.e. 14px at 60px from him against the 12px an 8px body needs between two 4px hitboxes —
    /// a wall with two pixels of daylight in it. Holding the STEP instead means the fan grows in coverage
    /// first and in density only once it runs out of room (<see cref="FlyMaxSpread"/>).
    ///
    /// <para>0.5 rad (29°) puts world one's wing 30px off the aimed shot at 60px and 60px at 120px. That
    /// is the narrow end of readable-as-one-volley: closer and the pair is one thick flame, wider and at
    /// room range the two are half a screen apart and read as unrelated sparks. It also stays inside a
    /// sidestep — at her 144px/s she covers 30px in 0.21s while a 130px/s flame spends 0.46s crossing
    /// 60px — so the wing punishes a lazy answer instead of trading one flame for the other.</para></summary>
    private const float FlyStep = 0.5f;

    /// <summary>The fan's width ceiling — a quarter turn, past which a flame is flying PAST her through
    /// room she was never in, so further flames are better spent tightening the cone than widening it. It
    /// caps the WIDTH and not each wing: because an even fan leans (see <see cref="CastVolley"/>) its far
    /// flame reaches beyond half of it — 57° at four flames and 54° at six, against the 45° a symmetric odd
    /// fan gives either side. Steps up the ladder, from <see cref="FanStep"/>:
    /// 0.50 / 0.50 / 0.50 / 0.39 / 0.31 rad for 2..6 flames — 30 / 30 / 30 / 24 / 19px of daylight at 60px
    /// and double that at 120px. Even world five's is walkable (19px against the 12px clearance), which is
    /// deliberate: a fan you cannot answer at sword range is a fan that says "stay out", and that is the
    /// RING's pattern, not this one.</summary>
    private const float FlyMaxSpread = MathF.PI / 2f;

    /// <summary>The angle between neighbouring flames for a given count — <see cref="FlyStep"/> until the
    /// fan would spill past <see cref="FlyMaxSpread"/>, and the width divided evenly after. Derived rather
    /// than tabulated so a count the ladder reaches years from now still has an answer.</summary>
    private static float FanStep(int flames) =>
        flames > 1 ? MathF.Min(FlyStep, FlyMaxSpread / (flames - 1)) : 0f;

    /// <summary>Slower than her run (144px/s), so a fan can be outpaced sideways as well as slipped
    /// through, and slow enough to read on a 427px-wide view.</summary>
    private const float FlySpeed = 130f;

    /// <summary>Flight time — 312px, comfortably past the far edge of the view.</summary>
    private const float FlySeconds = 2.4f;

    /// <summary>How far off his chest a flame is born, so a volley does not light up inside his robe.</summary>
    private const float FlyMuzzle = 14f;

    // ── The cycle ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Quiet after a pattern's last flame goes out: her window to close in and swing. Three
    /// swings' worth at <c>SwordCooldown</c>, which is what keeps his regeneration beatable.</summary>
    private const float RestSeconds = 1.2f;

    /// <summary>A beat between the fight starting and his first cast, so walking into the room is not
    /// itself the mistake.</summary>
    private const float OpeningSeconds = 0.6f;

    private const int PatternOrbit = 0;
    private const int PatternFly = 1;

    /// <summary>In front of the player (0.7) and of him (0.68). A projectile that can hurt her must never
    /// be hidden behind the thing it is about to hit.</summary>
    private const float FlameDepth = 0.73f;

    private readonly World _world;
    private readonly PlayerTuning _t;
    private readonly Texture2D _pixel;
    private readonly Texture2D? _purpleSheet;
    private readonly Texture2D? _whiteSheet;
    private readonly BossState _boss;
    private readonly WorldProgress _progress;

    private readonly EntitySet _players;
    private readonly EntitySet _flames;
    private readonly TerrainProbe _probe;
    private readonly List<Entity> _doomed = [];
    private readonly List<IDisposable> _subscriptions = [];

    private bool _clearRequested;
    private bool _fighting;
    private int _volleysCast;

    public bool IsEnabled { get; set; } = true;

    public NecromancerAttackSystem(World world, PlayerTuning tuning, Texture2D pixel,
        Texture2D? purpleSheet, Texture2D? whiteSheet, BossState boss, WorldProgress progress)
    {
        _world = world;
        _t = tuning;
        _pixel = pixel;
        _purpleSheet = purpleSheet;
        _whiteSheet = whiteSheet;
        _boss = boss;
        _progress = progress;

        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<TransformComponent>()
            .AsSet();
        _flames = world.GetEntities()
            .With<BossFlameComponent>()
            .With<TransformComponent>()
            .AsSet();
        _probe = new TerrainProbe(world);

        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) => _clearRequested = true));
    }

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            // No sparks on a reset: the world these flames belonged to is being thrown away, and a puff of
            // embers over a regenerating level is a ghost of the last run.
            Clear(sparks: false);
            _fighting = false;
        }
        if (!IsEnabled) return;

        // ONE condition for "the fight is on", and it is the same one the lifebar and the battle music
        // read — patterns cannot outlive the thing casting them, and walking away puts the fires out.
        var fighting = _boss.InRange && _boss.Alive;
        if (!fighting)
        {
            if (_fighting)
            {
                Clear(sparks: true);
                _fighting = false;
            }
            return;
        }

        var brain = _boss.Boss.Get<NecromancerComponent>();
        var origin = _boss.Boss.Get<TransformComponent>().Position;

        if (!_fighting)
        {
            _fighting = true;
            // Seeded with the FLYING pattern so the flip below opens on the ring: the first thing she meets
            // should be the one that says "stay out", not a fan already in the air.
            brain.Pattern = PatternFly;
            brain.PatternTime = 0f;
            brain.NextPatternAt = OpeningSeconds;
            // …and its volleys marked as already spent, or the seed would fire one during the very opening
            // beat it exists to leave empty. The seeded pattern names what will NOT be cast next; it is not
            // a pattern that is running.
            _volleysCast = FlyVolleys;
        }

        brain.PatternTime += state.Time;

        if (brain.PatternTime >= brain.NextPatternAt)
        {
            brain.Pattern = brain.Pattern == PatternOrbit ? PatternFly : PatternOrbit;
            brain.PatternTime = 0f;
            brain.NextPatternAt = CycleSeconds(brain.Pattern);
            _volleysCast = 0;
            // His flames hurt exactly as much as touching him does — NecromancerSystem already scaled that
            // by the world's StrengthScale, and deriving it a second time here is how two numbers that are
            // supposed to be one drift apart.
            if (brain.Pattern == PatternOrbit) CastRing(origin, brain.ContactDamage);
        }

        // The volley pattern is several casts on a beat rather than one, so it is driven off PatternTime
        // instead of being spawned whole at the flip.
        if (brain.Pattern == PatternFly && _volleysCast < FlyVolleys
            && brain.PatternTime >= _volleysCast * FlyVolleyGap)
        {
            CastVolley(origin, brain.ContactDamage);
            _volleysCast++;
        }

        Advance(state.Time);
        Burn();
    }

    /// <summary>How long a pattern owns the fight: its last flame's whole life, plus the rest that
    /// follows it. Kept in one place so a tuning change to either pattern cannot leave the cycle
    /// overlapping itself.</summary>
    private static float CycleSeconds(int pattern) => pattern == PatternOrbit
        ? BossFireSprites.TelegraphSeconds + OrbitSeconds + RestSeconds
        : (FlyVolleys - 1) * FlyVolleyGap + BossFireSprites.TelegraphSeconds + FlySeconds + RestSeconds;

    // ── Casting ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>The ring. Its centre is captured HERE rather than followed, which is honest because he
    /// never moves — and it means the pattern keeps its shape even on the frames his entity is being
    /// taken apart.</summary>
    private void CastRing(Vector2 origin, float damage)
    {
        var flames = RingFlames;
        for (var i = 0; i < flames; i++)
        {
            var angle = i * MathF.Tau / flames;
            var flame = Spawn(origin + Direction(angle) * OrbitRadius, damage, OrbitSeconds);
            var f = flame.Get<BossFlameComponent>();
            f.Orbiting = true;
            f.Origin = origin;
            f.Radius = OrbitRadius;
            f.Angle = angle;
            f.AngularSpeed = OrbitSpeed;
        }
        Logger.Debug($"[boss] World {_progress.Number}: the ring — {flames} flames at r{OrbitRadius:0}.");
    }

    /// <summary>
    /// One aimed fan. Each flame is born already offset along its own heading, so the shape of the volley
    /// is legible while it is still white: the white flames ARE the arrows.
    ///
    /// <para><b>A flame always rides the aim line, at every count.</b> The offsets are indexed off an
    /// INTEGER centre rather than spread symmetrically about it: for odd counts that is the centred fan it
    /// always was, and for even ones it shifts the whole fan onto its nearest flame instead of straddling
    /// her. The ladder flips the parity every world, so the alternative is that worlds one, three and five
    /// are all answerable by STANDING STILL — a fan centred on the gap between its two inner flames aims
    /// its one certainty at nobody. World one is itself even now, which is what turns this from a detail
    /// about the ramp into the reason its two-flame volley is a threat at all.</para>
    ///
    /// <para>The leftover flame of an even fan therefore has to sit on one flank, and it swaps flanks every
    /// volley, so across the beat the pattern leans both ways rather than three times into the same
    /// sidestep. Mirroring an odd fan is a no-op (its offsets are symmetric), which is why this needs no
    /// branch on the count.</para>
    /// </summary>
    private void CastVolley(Vector2 origin, float damage)
    {
        var aim = AimAtPlayer(origin);
        var flames = FanFlames;
        var step = FanStep(flames);
        var lean = (_volleysCast & 1) == 0 ? 1f : -1f;
        for (var i = 0; i < flames; i++)
        {
            var direction = Direction(aim + (i - (flames - 1) / 2) * step * lean);
            var flame = Spawn(origin + direction * FlyMuzzle, damage, FlySeconds);
            flame.Get<BossFlameComponent>().Velocity = direction * FlySpeed;
        }
        Logger.Debug($"[boss] World {_progress.Number}: volley {_volleysCast + 1}/{FlyVolleys} — " +
                     $"{flames} flames {step:0.00} rad apart at {aim:0.00} rad.");
    }

    private float AimAtPlayer(Vector2 origin)
    {
        foreach (var player in _players.GetEntities())
        {
            var to = player.Get<TransformComponent>().Position - origin;
            // Standing exactly on him is the one input that has no direction; firing flat beats a NaN fan.
            return to.LengthSquared() > 1e-4f ? MathF.Atan2(to.Y, to.X) : 0f;
        }
        return 0f;
    }

    private static Vector2 Direction(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));

    /// <summary>Births a flame in its WHITE state. Everything about it that differs between the two
    /// patterns is set by the caller; everything about being a flame is here, once.</summary>
    private Entity Spawn(Vector2 position, float damage, float liveSeconds)
    {
        var flame = _world.CreateEntity();
        flame.Set(new EntityInfoComponent("BossFlame"));
        flame.Set(new TransformComponent(position));

        var lit = _whiteSheet != null;
        flame.Set(new SpriteInfoComponent
        {
            SpriteSheet = _whiteSheet ?? _pixel,
            AssetKey = lit ? BossFireSprites.WhiteKey : null,
            Source = lit ? BossFireSprites.CellRect(0) : new Rectangle(0, 0, 1, 1),
            // The 8px cell at 1:1. The camera's zoom is the only magnification in this game.
            Size = new Vector2(BossFireSprites.Cell),
            // Base-anchored either way, so the art's own ground line and the hitbox share one anchor.
            Origin = lit ? BossFireSprites.Origin : new Vector2(0.5f, 1f),
            Color = Color.White,
            Target = RenderTargetID.Main,
            LayerDepth = FlameDepth,
        });
        flame.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        if (lit)
            flame.Set(new SpriteAnimationComponent
            {
                Frames = BossFireSprites.White,
                // Desynchronise the flicker off the spawn point, the life fires' trick: no RNG in a
                // deterministic sim, so position is the salt. A ring pulsing in lockstep reads as one
                // object with four heads.
                Time = MathF.Abs(position.X * 0.013f + position.Y * 0.007f) % 1f,
            });

        flame.Set(new BossFlameComponent
        {
            Telegraph = BossFireSprites.TelegraphSeconds,
            // Life spans BOTH phases, so "how long is it on screen" is one number rather than two that can
            // disagree about when the pattern is over.
            Life = BossFireSprites.TelegraphSeconds + liveSeconds,
            Damage = damage,
        });
        return flame;
    }

    // ── Living and dying ─────────────────────────────────────────────────────────────────────────

    private void Advance(float dt)
    {
        foreach (var flame in _flames.GetEntities())
        {
            var f = flame.Get<BossFlameComponent>();
            var transform = flame.Get<TransformComponent>();
            var warning = !f.Live;

            f.Telegraph -= dt;
            f.Life -= dt;

            if (f.Orbiting)
            {
                f.Angle += f.AngularSpeed * dt;
                transform.Position = f.Origin + Direction(f.Angle) * f.Radius;
            }
            else if (f.Live)
            {
                transform.Position += f.Velocity * dt;
            }

            if (warning && f.Live) Ignite(flame);

            var hitRock = f.Live && !f.Orbiting
                && _probe.IsSolid(transform.Position + BossFireSprites.HitboxCentre);
            if (f.Life <= 0f || hitRock) _doomed.Add(flame);
        }
        Sweep(sparks: true);
    }

    /// <summary>
    /// The other half of the one-entity telegraph: the SAME flame turns purple where it stands.
    ///
    /// <para>The sheet is assigned here rather than left to <c>SpriteAnimationSystem</c>'s own resolver
    /// because the animator only re-reads a frame when the resolved INDEX changes — and both strips are
    /// 8px cells in a row, so the white flame's current index frequently resolves to the same number on
    /// the purple clip and <c>ApplyFrame</c> is skipped entirely. The flame would then keep drawing WHITE
    /// while already dealing damage, for up to a frame of the clip. Resetting <c>FrameIndex</c> to -1
    /// ("nothing applied yet") is what forces the animator to write frame 0 on its very next tick, and
    /// this system is registered ahead of it, so that tick is this frame.</para>
    ///
    /// <para>Ref-writing both components is safe here: nothing filters an entity SET on either of them
    /// (the render pass predicates on <c>DrawComponent.Target</c>, which this never touches).</para>
    /// </summary>
    private void Ignite(Entity flame)
    {
        var lit = _purpleSheet != null;
        ref var sprite = ref flame.Get<SpriteInfoComponent>();
        sprite.SpriteSheet = _purpleSheet ?? _pixel;
        sprite.AssetKey = lit ? BossFireSprites.PurpleKey : null;
        sprite.Source = lit ? BossFireSprites.CellRect(0) : new Rectangle(0, 0, 1, 1);
        // Art-less fallback: the quad has to change colour, since it has no strip to change to.
        sprite.Color = lit ? Color.White : Palette.BossFireSpark;

        if (!flame.Has<SpriteAnimationComponent>()) return;
        ref var anim = ref flame.Get<SpriteAnimationComponent>();
        anim.Frames = BossFireSprites.Purple;
        anim.Time = 0f;
        anim.FrameIndex = -1;
    }

    /// <summary>
    /// A live flame touching the player costs a heart, exactly as a body does.
    ///
    /// <para>One hit per frame and then out: the invulnerability window makes every further overlap a
    /// no-op anyway, and a ring the player is standing inside would otherwise run the whole sequence once
    /// per flame on it.</para>
    /// </summary>
    private void Burn()
    {
        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();
            if (s.InvulnTimer > 0f) return;

            var position = player.Get<TransformComponent>().Position;
            var body = new CollisionRect(position - _t.ColliderSize / 2f, _t.ColliderSize);

            foreach (var flame in _flames.GetEntities())
            {
                var f = flame.Get<BossFlameComponent>();
                if (!f.Live) continue;

                // The 4x4 box off the flame's BASE, not its 8x8 cell: the top half of the art is taper and
                // flicker, and being burned by a wisp reads as a bug.
                var centre = flame.Get<TransformComponent>().Position + BossFireSprites.HitboxCentre;
                if (!new CollisionRect(centre - BossFireSprites.Hitbox / 2f, BossFireSprites.Hitbox)
                        .Intersects(body)) continue;

                Hurt(player, s, position, centre, f.Damage);
                return;
            }
            return;
        }
    }

    /// <summary>The bestiary's contact-damage sequence, to the letter (<c>EnemyContactSystem</c>): cost,
    /// message, knockback, input lock, invulnerability, and the run ending on an emptied pool. The
    /// message is the load-bearing part — the hurt sound and the camera shake are both answers to
    /// <see cref="PlayerDamaged"/>, so publishing it is what makes a burn FEEL like every other hit
    /// rather than a silent subtraction.</summary>
    private void Hurt(Entity player, PlayerStateComponent s, Vector2 position, Vector2 from, float damage)
    {
        var health = player.Get<HealthComponent>();
        health.Current -= damage;
        _world.Publish(new PlayerDamaged(position, damage));
        Logger.Info($"Burned by the Necromancer (-{damage:0} hearts → {MathF.Max(0, health.Current):0} left).");

        var away = MathF.Sign(position.X - from.X);
        if (away == 0) away = 1; // dead centre in a flame: shove her somewhere rather than nowhere
        if (player.Has<VelocityComponent>())
            player.Get<VelocityComponent>().Current =
                new Vector2(away * _t.HurtKnockbackX, _t.HurtKnockbackY);

        s.InvulnTimer = _t.HurtInvulnSeconds;
        s.HurtLockTimer = _t.HurtLockSeconds;
        s.VarJumpTimer = 0;

        if (health.Current > 0) return;
        health.Current = 0;
        _world.Publish(new RunReset(RunResetReason.Death));
    }

    /// <summary>Every flame out at once — the fight ended, or the world did.</summary>
    private void Clear(bool sparks)
    {
        foreach (var flame in _flames.GetEntities()) _doomed.Add(flame);
        Sweep(sparks);
    }

    private void Sweep(bool sparks)
    {
        foreach (var flame in _doomed)
        {
            if (!flame.IsAlive) continue;
            if (sparks)
            {
                // The fire's own colour, thrown UP: embers rise, so the burst reads as this flame going
                // out rather than as something breaking and falling. Negative gravity is the heal's trick.
                var at = flame.Get<TransformComponent>().Position + BossFireSprites.HitboxCentre;
                _world.Publish(new ParticleBurst(at, Palette.BossFireSpark, Count: 8, Speed: 58f,
                    Seconds: 0.26f, Size: 2f, GravityScale: -0.2f, Drag: 3.5f));
            }
            flame.Dispose();
        }
        _doomed.Clear();
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _players.Dispose();
        _flames.Dispose();
        GC.SuppressFinalize(this);
    }
}
