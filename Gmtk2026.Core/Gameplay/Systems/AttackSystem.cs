using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.Extensions.Monogame;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The Hollow-Knight-style short sword: J / C / left click swings in the facing direction, up
/// while holding up, or straight down while airborne holding down. Every connecting swing RECOILS
/// the player opposite the slash: side hits push back horizontally (briefly owning vx via
/// <c>AttackRecoilTimer</c>), up hits push down, and a down-slash POGOES (bounces the player,
/// resetting the fall — high enough to chain). Damage scales with the loadout's power multiplier
/// (that's what carrying items buys). Hits knock enemies back, stagger them, and shed LIFE BLOBS
/// that drift out along the attacker→enemy vector (<c>HealBlobSystem</c> floats and collects
/// them); kills pay the enemy's bounty into the wallet. A brief slash quad flashes over the hit
/// area.
/// </summary>
public sealed class AttackSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly EntitySet _players;
    private readonly EntitySet _enemies;
    private readonly EntitySet _flashes;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;
    private readonly Texture2D _pixel;
    private readonly List<Entity> _kills = [];

    private float _flashTimer;

    public bool IsEnabled { get; set; } = true;

    public AttackSystem(World world, GameInputs inputs, PlayerTuning tuning, Texture2D pixel)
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
        _flashes = world.GetEntities().With<SlashFlashComponent>().AsSet();
        _inputs = inputs;
        _t = tuning;
        _pixel = pixel;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        var dt = state.Time;
        if (_flashTimer > 0) _flashTimer -= dt;

        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();
            s.AttackCooldownTimer = Math.Max(0, s.AttackCooldownTimer - dt);

            if (_inputs.Attack.JustPressed() && s.AttackCooldownTimer <= 0)
                Swing(player, s, state);

            PoseFlash();
        }
    }

    private void Swing(Entity player, PlayerStateComponent s, GameState state)
    {
        s.AttackCooldownTimer = _t.SwordCooldown;

        var pos = player.Get<TransformComponent>().Position;
        var loadout = player.Get<PlayerLoadoutComponent>();
        var vel = player.Get<VelocityComponent>();

        // Slash direction: airborne down-slash > up-slash > facing.
        Vector2 dir;
        var down = _inputs.VerticalAxis(state) > 0 && !s.Grounded;
        var up = _inputs.VerticalAxis(state) < 0;
        if (down) dir = new Vector2(0, 1);
        else if (up) dir = new Vector2(0, -1);
        else dir = new Vector2(s.Facing, 0);

        var vertical = dir.X == 0;
        var size = vertical ? new Vector2(_t.SlashSize.Y, _t.SlashSize.X) : _t.SlashSize;
        var center = pos + dir * _t.SlashOffset;
        var hitbox = new CollisionRect(center - size / 2f, size);

        var damage = _t.SwordDamage * loadout.DamageMultiplier;
        var anyHit = false;

        foreach (var enemy in _enemies.GetEntities())
        {
            var rect = SATCollision.BoxWorldRect(
                enemy.Get<BoxColliderComponent>(), enemy.Get<TransformComponent>());
            if (!hitbox.Intersects(rect)) continue;

            anyHit = true;
            var health = enemy.Get<HealthComponent>();
            health.Current -= damage;
            SpawnHealBlobs(pos, enemy.Get<TransformComponent>().Position, dir);

            var brain = enemy.Get<EnemyComponent>();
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

        foreach (var kill in _kills)
        {
            var brain = kill.Get<EnemyComponent>();
            loadout.Coins += brain.Bounty;
            Logger.Info($"{brain.Kind} slain (+{brain.Bounty} coins — {loadout.Coins} total).");
            kill.Dispose();
        }
        _kills.Clear();

        // Recoil opposite the slash direction on any connect: down-slash pogoes, up-slash pushes
        // down, side slash pushes back (owning vx briefly so input can't instantly cancel it).
        if (anyHit)
        {
            if (down)
            {
                vel.Current.Y = _t.PogoSpeed;
                s.VarJumpTimer = 0;
            }
            else if (up)
            {
                vel.Current.Y = Math.Max(vel.Current.Y, _t.HitRecoilDown);
                s.VarJumpTimer = 0;
            }
            else
            {
                vel.Current.X = -dir.X * _t.HitRecoilX;
                s.AttackRecoilTimer = _t.HitRecoilLockSeconds;
            }
        }

        // Flash the slash quad.
        _flashTimer = _t.SlashFlashSeconds;
        foreach (var flash in _flashes.GetEntities())
        {
            flash.Get<TransformComponent>().Position = center;
            ref var sprite = ref flash.Get<SpriteInfoComponent>();
            sprite.Size = size;
            break;
        }
    }

    /// <summary>Sheds the hit enemy's life blobs: a small fan drifting on from the enemy along
    /// the attacker→enemy vector (falling back to the slash direction point-blank).</summary>
    private void SpawnHealBlobs(Vector2 attackOrigin, Vector2 enemyPos, Vector2 slashDir)
    {
        var along = enemyPos - attackOrigin;
        var dir = along.LengthSquared() > 1e-4f ? Vector2.Normalize(along) : slashDir;

        var count = _t.HealBlobsPerHit;
        for (var i = 0; i < count; i++)
        {
            var spread = (i - (count - 1) / 2f) * 0.32f; // ~18° fan steps
            var (sin, cos) = MathF.SinCos(spread);
            var drift = new Vector2(dir.X * cos - dir.Y * sin, dir.X * sin + dir.Y * cos) * _t.HealBlobSpeed;

            var blob = _world.CreateEntity();
            blob.Set(new EntityInfoComponent("HealBlob"));
            blob.Set(new TransformComponent(enemyPos));
            blob.Set(new SpriteInfoComponent
            {
                SpriteSheet = _pixel,
                Source = new Rectangle(0, 0, 1, 1),
                Size = new Vector2(10, 10),
                Origin = new Vector2(0.5f, 0.5f),
                Color = Palette.HealBlob,
                Target = RenderTargetID.Main,
                LayerDepth = 0.62f,
            });
            blob.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
            blob.Set(new HealBlobComponent(_t.HealBlobHeal, drift, i * 2.1f + enemyPos.X * 0.01f));
        }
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
        _players.Dispose();
        _enemies.Dispose();
        _flashes.Dispose();
    }
}
