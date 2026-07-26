using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.Draw;
using MonoDreams.Extensions.Monogame;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The Hollow-Knight-style short sword: J / C / left click swings in the facing direction, up
/// while holding up, or straight down while airborne holding down.
///
/// <para><b>A swing is windup → crescent → trail, and EVERYTHING AFTER THE WINDUP DAMAGES.</b> The
/// windup is 3 frames of anticipation (a player attack's startup is a responsiveness budget, not a
/// telegraph — that is the enemy's job); the crescent and the trail both hit, with the box sized to the
/// UNION of what the two frames draw. The trail used to be non-damaging follow-through, which had it
/// exactly backwards: what reads as "I hit that and nothing happened" is a VISIBLE effect with no
/// hitbox, so the box now lives as long as anything is drawn. Each enemy is still damaged at most once
/// per swing, so the longer window adds reach in time, not damage.</para>
///
/// <para>The hitbox is a WORLD-SPACE SNAPSHOT taken when the damaging window opens, so the slash lands
/// where it was aimed rather than being dragged along by the player (a long-lived moving hitbox is the
/// loose-feeling version — you can walk your damage box into things). The direction locks at the press:
/// the detached effect sprite (<c>SlashFxComponent</c>, parented to the player so it follows without
/// lag) keeps the locked direction however the player turns or jumps mid-swing, and the body keeps its
/// locomotion animation throughout — the Hollow Knight / Dead Cells model. FORWARD and UP both run this
/// pipeline (on their own sheets and geometry); only the DOWN slash is still the instant flash quad,
/// until it gets its own art.</para>
///
/// <para>Every connecting swing RECOILS the player opposite the slash: side hits push back
/// horizontally (once per swing, briefly owning vx via <c>AttackRecoilTimer</c>), up hits push
/// down, and a down-slash POGOES (bounces the player, resetting the fall — high enough to
/// chain). Damage scales with the loadout's power multiplier (that's what carrying items buys).
/// Hits knock enemies back and stagger them.</para>
///
/// <para><b>What a hit PAYS is published, not built here.</b> Every connecting blow sends
/// <c>EnemyStruck</c> (coins shaken loose, so chipping at something tough pays as you go) and every
/// kill sends <c>EnemyDied</c>; <c>DebrisSystem</c> answers both. This system owns the swing, the
/// hitbox and the damage — not what a coin looks like or where a body lands.</para>
///
/// <para><b>Killing is healing.</b> A death sheds ONE blue fire — the same 8x8 flame the life meter
/// draws — nudged a few pixels the way the blow was travelling, for <c>LifeFireSystem</c> to float and
/// collect. That is the whole health economy: finish a fight and it pays for itself; walk away from a
/// wounded enemy and it pays nothing.</para>
/// </summary>
public sealed class AttackSystem : ISystem<GameState>
{
    // The hit spark (see SparkAt): a tilted streak at the point of contact.
    //
    // SIZED TO BE SEEN, which took two passes. The first was 13px long, 1px thick and gone in 0.14s — it
    // was genuinely there (the blue pixel count spikes on every hit) and still unnoticeable: at this camera
    // zoom a 1px speck is a 3px dot, and eight frames is under a sixth of a second. The streak is now
    // roughly twice as long, twice as thick and lasts half again as long, with the tilt scaled with the
    // length so the slant reads the same. The specks are also SLOWER: past a certain speed they disperse
    // before the eye resolves them as one streak, so the earlier fix for "too faint" cannot be more speed.
    private const int SparkCount = 12;
    private const float SparkLength = 30f;   // world px, end to end
    private const float SparkTilt = 8f;      // px the far (enemy) end drops over that length (~15 degrees)
    private const float SparkSize = 2f;      // world px per speck — 6 screen px at the game's zoom
    // SAW SPARKS, not sprinkling water. A hot fleck off a cut leaves fast, is arrested by air almost at
    // once, and is gone before gravity matters — so: high launch speed, heavy drag, and a trace of fall
    // rather than the full debris gravity that made the first version arc downward like droplets.
    private const float SparkSpeed = 190f;
    private const float SparkDrag = 11f;
    private const float SparkGravityScale = 0.08f;
    private const float SparkSeconds = 0.20f;

    private readonly World _world;
    private readonly EntitySet _players;
    private readonly EntitySet _enemies;
    private readonly EntitySet _fxs;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;
    private readonly Texture2D _pixel;
    // Both slash-effect sheets: the forward pair on the 96x40 grid, the upward pair on its own 48x96 one.
    // The effect entity is a single sprite that swaps between them per swing kind.
    private readonly Texture2D _fxSheet;
    private readonly Texture2D _upFxSheet;
    private readonly Texture2D _downFxSheet;
    /// <summary>debug_colliders hook: blink a collider white when an ATTACK lands on it (floor and
    /// wall contacts deliberately don't, or the overlay would strobe constantly).</summary>
    private readonly Action<Entity> _flashCollider;
    private readonly EntitySet _boss;
    private readonly EntitySet _corpses;
    private readonly List<Entity> _kills = [];
    private readonly List<Entity> _smashed = [];

    // Debug hitbox outline (PlayerTuning.ShowAttackHitbox): one transient mesh entity per swing,
    // drawn over the EXACT rect the swing tested damage with, alive for the swing's visual length.
    private Entity _hitboxOutline;
    private float _hitboxTimer;

    public bool IsEnabled { get; set; } = true;

    /// <summary>Crit rolls. Seeded from MONODREAMS_SEED like the chest deal, so a pinned seed still gives a
    /// reproducible run — crit is the first gameplay randomness in combat and it must not break that.</summary>
    private readonly Random _rng = MakeRng();

    private static Random MakeRng()
    {
        var env = MonoDreams.Platform.PlatformServices.Current.GetEnvironmentVariable("MONODREAMS_SEED");
        // Offset the seed so crits do not walk in lockstep with the chest deal drawn from the same number.
        return int.TryParse(env, out var seed) ? new Random(seed * 31 + 7) : new Random();
    }

    public AttackSystem(World world, GameInputs inputs, PlayerTuning tuning, Texture2D pixel,
        Action<Entity> flashCollider = null, Texture2D fxSheet = null, Texture2D upFxSheet = null,
        Texture2D downFxSheet = null)
    {
        _fxSheet = fxSheet;
        _upFxSheet = upFxSheet;
        _downFxSheet = downFxSheet;
        _world = world;
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .With<VelocityComponent>()
            .AsSet();
        _enemies = world.GetEntities()
            .With<EnemyComponent>()
            .With<HealthComponent>()
            .With<TransformComponent>()
            .With<BoxColliderComponent>()
            .AsSet();
        // The Necromancer is hit by the same swing but is NOT in _enemies: he carries no EnemyComponent,
        // precisely so nothing that loops over the bestiary has to special-case him.
        _boss = world.GetEntities()
            .With<NecromancerComponent>()
            .With<TransformComponent>()
            .With<BoxColliderComponent>()
            .AsSet();
        _corpses = world.GetEntities().With<CorpseComponent>().With<TransformComponent>().AsSet();
        _fxs = world.GetEntities().With<SlashFxComponent>().With<SpriteInfoComponent>().AsSet();
        _inputs = inputs;
        _t = tuning;
        _pixel = pixel;
        _flashCollider = flashCollider;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        var dt = state.Time;
        if (_hitboxTimer > 0)
        {
            _hitboxTimer -= dt;
            if (_hitboxTimer <= 0 && _hitboxOutline.IsAlive) _hitboxOutline.Dispose();
        }

        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();
            s.AttackCooldownTimer = Math.Max(0, s.AttackCooldownTimer - dt);

            // Healing owns the body: no swinging out of a heal. H takes precedence (PlayerControlSystem
            // blocks running and jumping for the same reason).
            if (_inputs.Attack.JustPressed() && s.AttackCooldownTimer <= 0
                && s.HealFeedback != HealFeedback.Consuming)
                BeginSwing(player, s, state);

            UpdateSwing(player, s, dt);
        }
    }

    private void BeginSwing(Entity player, PlayerStateComponent s, GameState state)
    {
        // Attack-speed items divide the cooldown (PlayerLoadoutComponent.AttackSpeedMultiplier).
        s.AttackCooldownTimer = _t.SwordCooldown
            / MathF.Max(0.05f, player.Get<PlayerLoadoutComponent>().AttackSpeedMultiplier);
        // The whiff is its own sound: hearing only hits makes a miss feel like the game dropped the input.
        _world.Publish(new AttackSwung(player.Get<TransformComponent>().Position));

        // Slash direction: airborne down-slash > up-slash > facing. All three are the same timed swing
        // now that all three have art — the instant flash-quad path is gone.
        var down = _inputs.VerticalAxis(state) > 0 && !s.Grounded;
        var up = _inputs.VerticalAxis(state) < 0;

        s.SwingKind = down ? SwingKind.Down : up ? SwingKind.Up : SwingKind.Forward;
        s.SwingTimer = _t.AttackWindupSeconds + _t.AttackCrescentSeconds + _t.AttackTrailSeconds;
        s.SwingDir = s.Facing;
        s.SwingRecoiled = false;
        s.SwingAnchored = false;
        s.SwingHits.Clear();
    }

    // InstantVerticalSlash lived here: an immediate hitbox plus a white quad, the placeholder for the
    // vertical swings "until they get their own art". They have it, so every attack now runs one timed
    // pipeline with a drawn effect, and the quad (SlashFlashComponent, PlayerTuning.SlashSize/SlashOffset/
    // SlashFlashSeconds) went with it rather than lingering as a second, invisible way to attack.

    /// <summary>Advances an open forward-swing window: steps the effect crescent → trail (hidden
    /// through the windup), keeps the hitbox live with each enemy hit once, and fires the
    /// once-per-swing connect recoil. The effect sprite is parented to the player, so only its
    /// frame/facing is written here; the hitbox follows the player in the locked direction.</summary>
    private void UpdateSwing(Entity player, PlayerStateComponent s, float dt)
    {
        if (s.SwingTimer <= 0) return;

        var total = _t.AttackWindupSeconds + _t.AttackCrescentSeconds + _t.AttackTrailSeconds;
        s.SwingTimer = Math.Max(0, s.SwingTimer - dt);
        var elapsed = total - s.SwingTimer;
        var ended = s.SwingTimer <= 0;
        var inWindup = elapsed < _t.AttackWindupSeconds;
        var left = s.SwingDir < 0;

        foreach (var fx in _fxs.GetEntities())
        {
            ref var sprite = ref fx.Get<SpriteInfoComponent>();
            var crescent = elapsed < _t.AttackWindupSeconds + _t.AttackCrescentSeconds;
            if (s.SwingKind == SwingKind.Forward)
            {
                sprite.AssetKey = WitchSprites.FxKey;
                sprite.SpriteSheet = _fxSheet ?? sprite.SpriteSheet;
                sprite.Source = WitchSprites.CellRect(
                    crescent ? WitchSprites.FxCrescentColumn : WitchSprites.FxTrailColumn, left);
                sprite.Size = new Vector2(WitchSprites.CellWidth, WitchSprites.CellHeight);
                sprite.Origin = left ? WitchSprites.OriginLeft : WitchSprites.OriginRight;
            }
            else
            {
                // A vertical effect lives on its own sheet with its own cell size, so the SHEET, the size
                // and the origin all move together with the source rect. Changing only the rect would
                // sample 96x40 crops out of a 48x96 image.
                var isUp = s.SwingKind == SwingKind.Up;
                sprite.AssetKey = isUp ? WitchSprites.UpAttackFxKey : WitchSprites.DownAttackFxKey;
                sprite.SpriteSheet = (isUp ? _upFxSheet : _downFxSheet) ?? sprite.SpriteSheet;
                sprite.Source = WitchSprites.VertCellRect(
                    crescent ? WitchSprites.VertSwingColumn : WitchSprites.VertRecoverColumn, left);
                sprite.Size = new Vector2(WitchSprites.VertCellWidth, WitchSprites.VertCellHeight);
                sprite.Origin = isUp
                    ? (left ? WitchSprites.UpOriginLeft : WitchSprites.UpOriginRight)
                    : (left ? WitchSprites.DownOriginLeft : WitchSprites.DownOriginRight);
            }
            sprite.Color = inWindup || ended ? Color.Transparent : Color.White;
            break;
        }

        if (ended)
        {
            if (_hitboxOutline.IsAlive) _hitboxOutline.Dispose();
            _hitboxTimer = 0;
            return;
        }
        if (inWindup) return;

        // THE WHOLE POST-WINDUP SWING DAMAGES — crescent AND trail.
        //
        // The trail used to draw without hitting, on the theory that a hitbox should not outlive its
        // visual. The theory was right and the conclusion was backwards: what actually reads as "I hit
        // that and nothing happened" is a VISUAL without a hitbox, which is exactly what a non-damaging
        // trail is. Now the box lives as long as anything is drawn, and it is sized to the union of both
        // frames' reach (see PlayerTuning), so every pixel of effect the player can see can also connect.
        //
        // Each enemy is still hit at most once per swing (s.SwingHits), so the longer window does not
        // multiply damage — it only means an enemy that walks into the arc late still gets clipped.

        // The hitbox is a WORLD-SPACE SNAPSHOT taken where the swing started, not a box dragged along
        // behind the player. Over a 6-frame window the difference is a few pixels of reach — but it is
        // the difference between "the slash landed where I aimed it" and being able to walk a live
        // damage box through enemies, which is the loose, broken-feeling version.
        // Geometry per kind: forward reaches out along the facing, up reaches OVER her head and is
        // centred on her (an upward swing is not aimed left or right).
        var size = s.SwingKind switch
        {
            SwingKind.Up => _t.UpSlashSize,
            SwingKind.Down => _t.DownSlashSize,
            _ => _t.ForwardSlashSize,
        };
        if (!s.SwingAnchored)
        {
            var pos = player.Get<TransformComponent>().Position;
            s.SwingOrigin = pos;
            s.SwingAnchor = s.SwingKind switch
            {
                // The verticals are centred on her, not offset to a facing: an up or down swing is not
                // aimed left or right.
                SwingKind.Up => pos + new Vector2(0, _t.UpSlashCenterY),
                SwingKind.Down => pos + new Vector2(0, _t.DownSlashCenterY),
                _ => pos + new Vector2(s.SwingDir * _t.ForwardSlashCenter.X, _t.ForwardSlashCenter.Y),
            };
            s.SwingAnchored = true;

            // Pin the EFFECT to the same spot, in world space. From here the crescent and the trail hang
            // where they were cast for the rest of the swing, whatever the player does — so what is drawn
            // and what damages are one object, and running past an enemy mid-swing cannot drag the visual
            // off the box.
            foreach (var fx in _fxs.GetEntities())
            {
                ref var transform = ref fx.Get<TransformComponent>();
                transform.Position = s.SwingOrigin;
                break;
            }
        }
        var center = s.SwingAnchor;
        var hitbox = new CollisionRect(center - size / 2f, size);

        var blowDir = s.SwingKind switch
        {
            SwingKind.Up => new Vector2(0, -1),
            SwingKind.Down => new Vector2(0, 1),
            _ => new Vector2(s.SwingDir, 0),
        };
        var connected = DamageEnemiesIn(player, hitbox, blowDir, s.SwingHits);
        if (connected && !s.SwingRecoiled)
        {
            var vel = player.Get<VelocityComponent>();
            switch (s.SwingKind)
            {
                case SwingKind.Down:
                    // The POGO: connecting below her bounces her up and resets the fall, high enough to
                    // chain off a row of enemies. This is the traversal move, not just a damage reaction.
                    vel.Current.Y = _t.PogoSpeed;
                    s.VarJumpTimer = 0;
                    break;
                case SwingKind.Up:
                    // Its counterpart: hitting something above you shoves you off it.
                    vel.Current.Y = Math.Max(vel.Current.Y, _t.HitRecoilDown);
                    s.VarJumpTimer = 0;
                    break;
                default:
                    vel.Current.X = -s.SwingDir * _t.HitRecoilX;
                    s.AttackRecoilTimer = _t.HitRecoilLockSeconds;
                    break;
            }
            s.SwingRecoiled = true;
        }

        if (_t.ShowAttackHitbox) ShowHitbox(center, size, _t.AttackCrescentSeconds + _t.AttackTrailSeconds);
    }

    /// <summary>
    /// Damages every enemy intersecting <paramref name="hitbox"/> (skipping — and filling —
    /// <paramref name="alreadyHit"/> when a swing window passes it): health, stagger, knockback, and
    /// the DROPS, which it publishes rather than builds (<c>EnemyStruck</c> per connecting hit,
    /// <c>EnemyDied</c> per kill — <c>DebrisSystem</c> owns coins, bodies and the shed life fire).
    /// Returns whether anything NEW was hit.
    /// </summary>
    private bool DamageEnemiesIn(Entity player, CollisionRect hitbox, Vector2 dir, ISet<Entity> alreadyHit)
    {
        var pos = player.Get<TransformComponent>().Position;
        var loadout = player.Get<PlayerLoadoutComponent>();
        var damage = _t.SwordDamage * loadout.DamageMultiplier;

        // CRIT is rolled ONCE PER SWING, not per enemy: a swing that clips three things should crit on all
        // three or none, or a wide slash would quietly become a per-target lottery worth more than its
        // chance says. The roll happens where the damage is computed so the spark and the number agree.
        var crit = loadout.CritChance > 0f && _rng.NextDouble() < loadout.CritChance;
        if (crit) damage *= loadout.CritDamage;
        var anyHit = false;

        foreach (var enemy in _enemies.GetEntities())
        {
            if (alreadyHit != null && alreadyHit.Contains(enemy)) continue;
            var rect = SATCollision.BoxWorldRect(
                enemy.Get<BoxColliderComponent>(), enemy.Get<TransformComponent>());
            if (!hitbox.Intersects(rect)) continue;

            anyHit = true;
            alreadyHit?.Add(enemy);
            _flashCollider?.Invoke(enemy);
            var health = enemy.Get<HealthComponent>();
            health.Current -= damage;

            var brain = enemy.Get<EnemyComponent>();
            // EVERY connecting blow shakes coins loose, kill or not.
            _world.Publish(new EnemyStruck(enemy.Get<TransformComponent>().Position, dir, brain.CoinsPerHit, crit));
            SparkAt(hitbox, rect, dir);
            brain.State = EnemyState.Hurt;
            brain.StateTimer = 0.22f;
            if (enemy.Has<VelocityComponent>())
            {
                var evel = enemy.Get<VelocityComponent>();
                evel.Current.X = dir.X != 0 ? dir.X * _t.SlashKnockback : evel.Current.X;
                evel.Current.Y = dir.Y > 0 ? 120f : dir.Y < 0 ? -160f : -80f;
            }

            if (health.Current <= 0) _kills.Add(enemy);
        }

        DamageBossIn(hitbox, dir, damage, alreadyHit, ref anyHit);
        SmashCorpsesIn(hitbox);

        foreach (var kill in _kills)
        {
            var brain = kill.Get<EnemyComponent>();
            // A kill leaves a body and sheds one blue fire; the coins already dropped with the hit.
            _world.Publish(new EnemyDied(brain.Kind, kill.Get<TransformComponent>().Position, dir,
                Rewards: true));
            Logger.Info($"{brain.Kind} slain.");
            kill.Dispose();
        }
        _kills.Clear();

        return anyHit;
    }

    /// <summary>
    /// The white spark a connecting blow throws off: a SHORT, near-horizontal streak at the contact point,
    /// tilted so the end nearer the player rides higher and the end nearer the enemy dips lower.
    ///
    /// <para>The contact point is the centre of where the hitbox and the body actually OVERLAP, not either
    /// one's centre — a slash that clips an enemy's edge should spark at that edge, which is the whole
    /// reason to intersect here rather than reuse the position <c>EnemyStruck</c> already carries.</para>
    ///
    /// <para>The streak runs along the swing's horizontal direction (falling back to rightward for a purely
    /// vertical slash) and drops <see cref="SparkTilt"/> pixels across its length, which is what puts the
    /// player's end high and the enemy's end low. Very brief — a flash, not a puff.</para>
    /// </summary>
    private void SparkAt(CollisionRect hitbox, CollisionRect body, Vector2 dir)
    {
        var left = MathF.Max(hitbox.Left, body.Left);
        var right = MathF.Min(hitbox.Right, body.Right);
        var top = MathF.Max(hitbox.Top, body.Top);
        var bottom = MathF.Min(hitbox.Bottom, body.Bottom);
        var contact = new Vector2((left + right) * 0.5f, (top + bottom) * 0.5f);

        // +1 draws the streak rightward, so its LEFT end is the player's side and the tilt reads correctly.
        var toward = dir.X != 0 ? MathF.Sign(dir.X) : 1f;
        var along = new Vector2(toward * SparkLength, SparkTilt);

        _world.Publish(new ParticleBurst(contact, Palette.HitSpark, Count: SparkCount,
            Speed: SparkSpeed, Seconds: SparkSeconds, Size: SparkSize, Along: along,
            GravityScale: SparkGravityScale, Drag: SparkDrag));
    }

    /// <summary>
    /// Breaks any BODY the swing passes through, into a puff of bone-coloured specks. Purely a toy: it
    /// costs nothing, deals nothing, and is not counted as a hit — so smashing bones cannot trigger the
    /// player's recoil or stand in for connecting with something alive.
    /// </summary>
    /// <summary>
    /// The same swing, landing on the Necromancer.
    ///
    /// <para>Separate from the bestiary loop because what a hit on him DOES is different: he pays no coins
    /// per blow and leaves no body, he is never knocked back (he holds his ground for the whole fight, which
    /// is what makes his flame patterns readable), and the thing a hit really buys is resetting the
    /// regeneration clock. So he gets the spark and the collider flash — the feedback that says "that
    /// connected" — and a message, and nothing else.</para>
    ///
    /// <para>He respects <paramref name="alreadyHit"/> for the same reason enemies do: one hit per swing,
    /// or the trail's damaging window would tick him several times on its way past.</para>
    /// </summary>
    private void DamageBossIn(CollisionRect hitbox, Vector2 dir, float damage, ISet<Entity> alreadyHit,
        ref bool anyHit)
    {
        foreach (var boss in _boss.GetEntities())
        {
            if (boss.Get<NecromancerComponent>().Defeated) continue;
            if (alreadyHit != null && alreadyHit.Contains(boss)) continue;
            var rect = SATCollision.BoxWorldRect(
                boss.Get<BoxColliderComponent>(), boss.Get<TransformComponent>());
            if (!hitbox.Intersects(rect)) continue;

            anyHit = true;
            alreadyHit?.Add(boss);
            _flashCollider?.Invoke(boss);
            SparkAt(hitbox, rect, dir);
            _world.Publish(new NecromancerStruck(boss.Get<TransformComponent>().Position, damage));
        }
    }

    private void SmashCorpsesIn(CollisionRect hitbox)
    {
        foreach (var corpse in _corpses.GetEntities())
        {
            // Only bodies that have SETTLED can be smashed. A corpse is still arcing away when the next
            // swing comes round (they land in ~0.3s and the cooldown is 0.32s), and having every kill's
            // remains evaporate in the follow-through defeats the point of leaving remains.
            if (corpse.Has<DebrisComponent>() && !corpse.Get<DebrisComponent>().Landed) continue;
            // Corpses carry no collider (DebrisSystem: they are decoration the moment they land), so
            // the box comes from the art contract, raised off the bottom-centre transform onto the body.
            var position = corpse.Get<TransformComponent>().Position
                           - new Vector2(0, EnemySprites.CorpseHitboxRise);
            var rect = new CollisionRect(position - EnemySprites.CorpseHitbox / 2f, EnemySprites.CorpseHitbox);
            if (!hitbox.Intersects(rect)) continue;
            _world.Publish(new ParticleBurst(position, EnemySprites.BoneColor));
            _smashed.Add(corpse);
        }
        if (_smashed.Count > 0) Logger.Debug($"Smashed {_smashed.Count} body/bodies.");
        foreach (var corpse in _smashed) corpse.Dispose();
        _smashed.Clear();
    }

    /// <summary>Debug: outline the swing's hitbox (the damage-test rect, not the drawn effect) as
    /// a transient world-space line mesh — the <c>ColliderDebugSystem</c> recipe, one box.</summary>
    private void ShowHitbox(Vector2 center, Vector2 size, float seconds)
    {
        if (_hitboxOutline.IsAlive) _hitboxOutline.Dispose();
        _hitboxTimer = seconds;

        var half = size / 2f;
        var corners = new[]
        {
            center + new Vector2(-half.X, -half.Y),
            center + new Vector2(half.X, -half.Y),
            center + new Vector2(half.X, half.Y),
            center + new Vector2(-half.X, half.Y),
        };
        var vertices = new List<VertexPositionColor>();
        var indices = new List<int>();
        var indexOffset = 0;
        for (var i = 0; i < 4; i++)
            LineMeshGenerator.AddLine(vertices, indices, corners[i], corners[(i + 1) % 4], 1f, Color.Red, ref indexOffset);

        _hitboxOutline = _world.CreateEntity();
        _hitboxOutline.Set(new DrawComponent
        {
            Type = DrawElementType.Mesh,
            Vertices = vertices.ToArray(),
            Indices = indices.ToArray(),
            PrimitiveType = PrimitiveType.TriangleList,
            Target = RenderTargetID.Main,
            LayerDepth = 1f,
        });
        _hitboxOutline.Set<VisibleComponent>();
    }


    public void Dispose()
    {
        if (_hitboxOutline.IsAlive) _hitboxOutline.Dispose();
        _players.Dispose();
        _enemies.Dispose();
        _fxs.Dispose();
    }
}
