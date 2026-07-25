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
/// <para><b>A forward swing is windup → crescent → trail, and only the CRESCENT damages.</b> The
/// windup is 3 frames of anticipation (a player attack's startup is a responsiveness budget, not a
/// telegraph — that is the enemy's job), the crescent is the ~6-frame damaging window, and the trail
/// is follow-through that draws but cannot hit: a visual outliving its hitbox is exactly what reads
/// as "I hit that and nothing happened". The hitbox is a WORLD-SPACE SNAPSHOT taken when the crescent
/// starts, so the slash lands where it was aimed rather than being dragged along by the player (a
/// long-lived moving hitbox is the loose-feeling version — you can walk your damage box into things).
/// Each enemy is damaged once per swing. The direction locks at the press: the detached effect sprite
/// (<c>SlashFxComponent</c>, parented to the player so it follows without lag) keeps the locked
/// direction however the player turns or jumps mid-swing, and the body keeps its locomotion animation
/// throughout — the Hollow Knight / Dead Cells model. Vertical swings stay instant with the flash quad
/// until they get their own art.</para>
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
    private readonly World _world;
    private readonly EntitySet _players;
    private readonly EntitySet _enemies;
    private readonly EntitySet _flashes;
    private readonly EntitySet _fxs;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;
    private readonly Texture2D _pixel;
    /// <summary>debug_colliders hook: blink a collider white when an ATTACK lands on it (floor and
    /// wall contacts deliberately don't, or the overlay would strobe constantly).</summary>
    private readonly Action<Entity> _flashCollider;
    private readonly EntitySet _corpses;
    private readonly List<Entity> _kills = [];
    private readonly List<Entity> _smashed = [];

    private float _flashTimer;

    // Debug hitbox outline (PlayerTuning.ShowAttackHitbox): one transient mesh entity per swing,
    // drawn over the EXACT rect the swing tested damage with, alive for the swing's visual length.
    private Entity _hitboxOutline;
    private float _hitboxTimer;

    public bool IsEnabled { get; set; } = true;

    public AttackSystem(World world, GameInputs inputs, PlayerTuning tuning, Texture2D pixel,
        Action<Entity> flashCollider = null)
    {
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
        _corpses = world.GetEntities().With<CorpseComponent>().With<TransformComponent>().AsSet();
        _flashes = world.GetEntities().With<SlashFlashComponent>().AsSet();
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
        if (_flashTimer > 0) _flashTimer -= dt;
        if (_hitboxTimer > 0)
        {
            _hitboxTimer -= dt;
            if (_hitboxTimer <= 0 && _hitboxOutline.IsAlive) _hitboxOutline.Dispose();
        }

        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();
            s.AttackCooldownTimer = Math.Max(0, s.AttackCooldownTimer - dt);

            if (_inputs.Attack.JustPressed() && s.AttackCooldownTimer <= 0)
                BeginSwing(player, s, state);

            UpdateForwardSwing(player, s, dt);
            PoseFlash();
        }
    }

    private void BeginSwing(Entity player, PlayerStateComponent s, GameState state)
    {
        s.AttackCooldownTimer = _t.SwordCooldown;

        // Slash direction: airborne down-slash > up-slash > facing.
        var down = _inputs.VerticalAxis(state) > 0 && !s.Grounded;
        var up = _inputs.VerticalAxis(state) < 0;
        if (down || up)
        {
            InstantVerticalSlash(player, s, new Vector2(0, down ? 1 : -1));
            return;
        }

        // Forward: open the timed swing window with the direction locked to the current facing;
        // damage and the effect play out in UpdateForwardSwing.
        s.SwingTimer = _t.AttackWindupSeconds + _t.AttackCrescentSeconds + _t.AttackTrailSeconds;
        s.SwingDir = s.Facing;
        s.SwingRecoiled = false;
        s.SwingAnchored = false;
        s.SwingHits.Clear();
    }

    /// <summary>Up/down slashes: instant hit + the flash quad (no drawn effect yet). A connecting
    /// down-slash pogoes; a connecting up-slash pushes the player down.</summary>
    private void InstantVerticalSlash(Entity player, PlayerStateComponent s, Vector2 dir)
    {
        var pos = player.Get<TransformComponent>().Position;
        var size = new Vector2(_t.SlashSize.Y, _t.SlashSize.X);
        var center = pos + dir * _t.SlashOffset;
        var hitbox = new CollisionRect(center - size / 2f, size);

        if (DamageEnemiesIn(player, hitbox, dir, alreadyHit: null))
        {
            var vel = player.Get<VelocityComponent>();
            if (dir.Y > 0) vel.Current.Y = _t.PogoSpeed;
            else vel.Current.Y = Math.Max(vel.Current.Y, _t.HitRecoilDown);
            s.VarJumpTimer = 0;
        }

        _flashTimer = _t.SlashFlashSeconds;
        foreach (var flash in _flashes.GetEntities())
        {
            flash.Get<TransformComponent>().Position = center;
            ref var sprite = ref flash.Get<SpriteInfoComponent>();
            sprite.Size = size;
            break;
        }
        if (_t.ShowAttackHitbox) ShowHitbox(center, size, _t.SlashFlashSeconds);
    }

    /// <summary>Advances an open forward-swing window: steps the effect crescent → trail (hidden
    /// through the windup), keeps the hitbox live with each enemy hit once, and fires the
    /// once-per-swing connect recoil. The effect sprite is parented to the player, so only its
    /// frame/facing is written here; the hitbox follows the player in the locked direction.</summary>
    private void UpdateForwardSwing(Entity player, PlayerStateComponent s, float dt)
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
            sprite.Source = WitchSprites.CellRect(
                crescent ? WitchSprites.FxCrescentColumn : WitchSprites.FxTrailColumn, left);
            sprite.Origin = left ? WitchSprites.OriginLeft : WitchSprites.OriginRight;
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

        // The DAMAGING window is the crescent only. Past it the trail is follow-through: it still
        // draws, it no longer hits. A visual that outlives its hitbox is what reads as "I hit that and
        // nothing happened".
        var damaging = elapsed <= _t.AttackWindupSeconds + _t.AttackCrescentSeconds;
        if (!damaging) return;

        // The hitbox is a WORLD-SPACE SNAPSHOT taken where the swing started, not a box dragged along
        // behind the player. Over a 6-frame window the difference is a few pixels of reach — but it is
        // the difference between "the slash landed where I aimed it" and being able to walk a live
        // damage box through enemies, which is the loose, broken-feeling version.
        if (!s.SwingAnchored)
        {
            var pos = player.Get<TransformComponent>().Position;
            s.SwingAnchor = pos + new Vector2(s.SwingDir * _t.ForwardSlashCenter.X, _t.ForwardSlashCenter.Y);
            s.SwingAnchored = true;
        }
        var center = s.SwingAnchor;
        var hitbox = new CollisionRect(center - _t.ForwardSlashSize / 2f, _t.ForwardSlashSize);

        if (DamageEnemiesIn(player, hitbox, new Vector2(s.SwingDir, 0), s.SwingHits) && !s.SwingRecoiled)
        {
            var vel = player.Get<VelocityComponent>();
            vel.Current.X = -s.SwingDir * _t.HitRecoilX;
            s.AttackRecoilTimer = _t.HitRecoilLockSeconds;
            s.SwingRecoiled = true;
        }

        if (_t.ShowAttackHitbox) ShowHitbox(center, _t.ForwardSlashSize, _t.AttackCrescentSeconds);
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
            _world.Publish(new EnemyStruck(enemy.Get<TransformComponent>().Position, dir, brain.CoinsPerHit));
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
    /// Breaks any BODY the swing passes through, into a puff of bone-coloured specks. Purely a toy: it
    /// costs nothing, deals nothing, and is not counted as a hit — so smashing bones cannot trigger the
    /// player's recoil or stand in for connecting with something alive.
    /// </summary>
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

    private void PoseFlash()
    {
        foreach (var flash in _flashes.GetEntities())
        {
            ref var sprite = ref flash.Get<SpriteInfoComponent>();
            sprite.Color = _flashTimer > 0
                ? Palette.Slash * (_flashTimer / _t.SlashFlashSeconds)
                : Color.Transparent;
            return;
        }
    }

    public void Dispose()
    {
        if (_hitboxOutline.IsAlive) _hitboxOutline.Dispose();
        _players.Dispose();
        _enemies.Dispose();
        _flashes.Dispose();
        _fxs.Dispose();
    }
}
