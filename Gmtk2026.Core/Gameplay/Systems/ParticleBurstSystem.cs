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
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Throwaway impact specks: a <see cref="ParticleBurst"/> becomes a dozen little squares of the
/// caller's colour, fanned out, falling, fading, gone in a third of a second.
///
/// <para><b>Deliberately the cheap kind of particle system.</b> Each speck is a plain sprite entity
/// over the shared 1x1 white pixel, so the whole burst batches into the draws SpriteBatch was already
/// making — no new draw call, no vertex buffer, no per-frame mesh rebuild, and no allocation beyond the
/// entities themselves. Their update is two multiply-adds and a compare. The alternative (one mesh
/// entity per burst) saves a handful of transforms and costs a vertex array rebuilt every frame; at a
/// dozen specks that trade is not worth making.</para>
///
/// <para><b>No collision and no gameplay.</b> A speck cannot be stood on, cannot be hit, and does not
/// probe the ground — it flies through the floor and dies. It is a flourish, and it is priced like one.
/// </para>
///
/// <para><b>Two shapes, one system.</b> By default a burst is a radial FAN (something came apart). Give it
/// <c>ParticleBurst.Along</c> and it becomes a LINE — specks spread along that vector and fly along it,
/// which is what the attack spark is: a short tilted streak at the point of contact rather than a puff.
/// Extending the message beat adding a second particle system, per the engine's rule against forking a
/// pipeline for a variant.</para>
///
/// <para><b>Two SPACES, too.</b> <c>ParticleBurst.Target</c> puts a burst on the HUD instead of in the
/// world — same specks, same update, but the position is screen space and the camera does not carry it.
/// The heal's rising green sparks use it, one burst per flame the finished heart consumed.</para>
///
/// <para><b>No RNG.</b> Directions come from the speck's index (an even fan, or its position along the
/// line) and the burst's own position (the salt that stops two fans looking identical), so a replay of the
/// same run looks the same twice.</para>
/// </summary>
public sealed class ParticleBurstSystem : ISystem<GameState>
{
    /// <summary>Base fall, scaled per burst by <c>ParticleBurst.GravityScale</c>. Well under the player's
    /// gravity even at full strength, because a speck only lives a third of a second.</summary>
    private const float Gravity = 420f;

    /// <summary>Hard ceiling on live specks. Smashing a row of bodies should not be able to turn into
    /// thousands of entities; past this a burst is simply skipped (nobody misses the tenth one).</summary>
    private const int MaxLive = 240;

    /// <summary>Fraction of a speck's life spent fading. Above this it draws at full strength — see the
    /// fade in Update for why a plain linear ramp made short bursts read as absent.</summary>
    private const float FadeTail = 0.45f;

    private readonly World _world;
    private readonly EntitySet _particles;
    private readonly Texture2D _pixel;
    private readonly List<Entity> _doomed = [];
    private readonly List<IDisposable> _subscriptions = [];
    private bool _clearRequested;

    public bool IsEnabled { get; set; } = true;

    public ParticleBurstSystem(World world, Texture2D pixel)
    {
        _world = world;
        _pixel = pixel;
        _particles = world.GetEntities().With<ParticleComponent>().With<TransformComponent>().AsSet();
        _subscriptions.Add(world.Subscribe<ParticleBurst>(OnBurst));
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) => _clearRequested = true));
    }

    private void OnBurst(in ParticleBurst burst)
    {
        var live = 0;
        foreach (var _ in _particles.GetEntities()) live++;
        if (live + burst.Count > MaxLive) return;

        // An even fan, rotated by a per-position salt, with the speed alternating so the cloud is not a
        // perfect ring. Enough variety to read as scattering; no randomness to have to reproduce.
        var salt = MathF.Abs(burst.Position.X * 0.017f + burst.Position.Y * 0.011f) % MathF.Tau;
        var line = burst.Along != Vector2.Zero;
        var alongUnit = line ? Vector2.Normalize(burst.Along) : Vector2.Zero;
        // The line's perpendicular, for the small sideways scatter that keeps a streak from being a
        // single-pixel-thick row.
        var across = new Vector2(-alongUnit.Y, alongUnit.X);

        for (var i = 0; i < burst.Count; i++)
        {
            Vector2 origin, velocity;
            if (line)
            {
                // Spread along the streak: position walks the segment end to end, velocity follows it,
                // sign-alternating so specks throw both ways off the impact rather than all one way.
                var t = burst.Count > 1 ? i / (float)(burst.Count - 1) - 0.5f : 0f;
                origin = burst.Position + burst.Along * t;
                var direction = i % 2 == 0 ? 1f : -1f;
                var speed = burst.Speed * (0.45f + 0.55f * MathF.Abs(t) * 2f);
                velocity = alongUnit * direction * speed
                           + across * ((i % 3) - 1) * burst.Speed * 0.18f;
            }
            else
            {
                var angle = salt + i * MathF.Tau / burst.Count;
                var speed = burst.Speed * (i % 3 == 0 ? 1f : i % 3 == 1 ? 0.7f : 0.45f);
                origin = burst.Position;
                velocity = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed;
            }

            var speck = _world.CreateEntity();
            speck.Set(new EntityInfoComponent("Particle"));
            speck.Set(new TransformComponent(origin));
            speck.Set(new SpriteInfoComponent
            {
                SpriteSheet = _pixel,
                Source = new Rectangle(0, 0, 1, 1),
                Size = new Vector2(burst.Size),
                Origin = new Vector2(0.5f, 0.5f),
                Color = burst.Color,
                Target = burst.Target,
                // Over the actors in the world; over the meter (0.95) but under the menu (0.97) on the HUD.
                LayerDepth = burst.Target == RenderTargetID.HUD ? 0.96f : 0.72f,
            });
            speck.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = burst.Target });
            if (burst.Target == RenderTargetID.HUD)
            {
                // A screen-space speck has to declare its own visibility: CullingSystem derives that from
                // WORLD bounds and would strip a sprite whose transform is in HUD pixels.
                speck.Set<VisibleComponent>();
                speck.Set<CullingExemptComponent>();
            }
            speck.Set(new ParticleComponent(velocity, burst.Seconds, burst.Color,
                burst.GravityScale, burst.Drag));
        }
    }

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            foreach (var speck in _particles.GetEntities()) _doomed.Add(speck);
            Sweep();
        }
        if (!IsEnabled) return;

        var dt = state.Time;
        foreach (var speck in _particles.GetEntities())
        {
            var particle = speck.Get<ParticleComponent>();
            particle.Remaining -= dt;
            if (particle.Remaining <= 0)
            {
                _doomed.Add(speck);
                continue;
            }

            // Drag first, then gravity, both per-burst: debris coasts and falls, a spark shoots out,
            // arrests, and barely droops. One integrator, two characters.
            if (particle.Drag > 0f) particle.Velocity /= 1f + particle.Drag * dt;
            particle.Velocity.Y += Gravity * particle.GravityScale * dt;
            var transform = speck.Get<TransformComponent>();
            transform.Position += particle.Velocity * dt;

            // HOLD, then fade. A straight Remaining/Total ramp spends the whole life dimming, which on a
            // 0.2s burst means the specks are past half brightness almost immediately — measurably the
            // reason the hit spark read as "not there": it was drawn, faintly, for most of its existence.
            // Full strength for the first stretch and a fade only over the last FadeTail of the fuse keeps
            // a burst solid enough to register, and it still dissolves rather than blinking off.
            // Scaling the whole colour (not just alpha) is the premultiplied-correct fade the slash uses.
            var life = particle.Remaining / particle.Total;
            ref var sprite = ref speck.Get<SpriteInfoComponent>();
            sprite.Color = particle.Tint * MathF.Min(1f, life / FadeTail);
        }
        Sweep();
    }

    private void Sweep()
    {
        foreach (var speck in _doomed)
            if (speck.IsAlive) speck.Dispose();
        _doomed.Clear();
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _particles.Dispose();
    }
}
