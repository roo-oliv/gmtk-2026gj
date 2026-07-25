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
/// <para><b>No RNG.</b> Directions come from the speck's index (an even fan) and the burst's own
/// position (the salt that stops two bursts looking identical), so a replay of the same run looks the
/// same twice.</para>
/// </summary>
public sealed class ParticleBurstSystem : ISystem<GameState>
{
    /// <summary>Specks fall a little so a burst reads as debris rather than a firework — well under the
    /// player's gravity, because they only live for a third of a second.</summary>
    private const float Gravity = 420f;

    /// <summary>Hard ceiling on live specks. Smashing a row of bodies should not be able to turn into
    /// thousands of entities; past this a burst is simply skipped (nobody misses the tenth one).</summary>
    private const int MaxLive = 240;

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
        for (var i = 0; i < burst.Count; i++)
        {
            var angle = salt + i * MathF.Tau / burst.Count;
            var speed = burst.Speed * (i % 3 == 0 ? 1f : i % 3 == 1 ? 0.7f : 0.45f);
            var velocity = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed;

            var speck = _world.CreateEntity();
            speck.Set(new EntityInfoComponent("Particle"));
            speck.Set(new TransformComponent(burst.Position));
            speck.Set(new SpriteInfoComponent
            {
                SpriteSheet = _pixel,
                Source = new Rectangle(0, 0, 1, 1),
                Size = new Vector2(burst.Size),
                Origin = new Vector2(0.5f, 0.5f),
                Color = burst.Color,
                Target = RenderTargetID.Main,
                LayerDepth = 0.72f, // over the actors: it is the topmost thing in the moment it exists
            });
            speck.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
            speck.Set(new ParticleComponent(velocity, burst.Seconds, burst.Color));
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

            particle.Velocity.Y += Gravity * dt;
            var transform = speck.Get<TransformComponent>();
            transform.Position += particle.Velocity * dt;

            // Fade out over the fuse, so a burst dissolves instead of blinking off. Scaling the whole
            // colour (not just its alpha) is the premultiplied-alpha-correct fade the slash flash uses.
            ref var sprite = ref speck.Get<SpriteInfoComponent>();
            sprite.Color = particle.Tint * (particle.Remaining / particle.Total);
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
