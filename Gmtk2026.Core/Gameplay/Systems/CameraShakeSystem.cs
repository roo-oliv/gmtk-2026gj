using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// A brief jolt of the view when the player takes a hit. Listens for <see cref="PlayerDamaged"/> (both
/// damage sites publish it) and for <see cref="CameraShake"/> if anything else ever wants one.
///
/// <para><b>It offsets the camera ENTITY, between follow and sync.</b> That is the only seam that works
/// here: <c>CameraFollowSystem</c> writes the entity and <c>CameraSyncSystem</c> is the sole writer of the
/// live camera adapter, so a shake that wrote the adapter would either be overwritten or would violate that
/// invariant. Registering between them means the shake rides on top of whatever the follow decided.</para>
///
/// <para><b>Whole pixels only.</b> The offset is rounded before it is applied, because the game's whole
/// look rests on one art pixel being exactly <c>CameraZoom</c> screen pixels — a fractional camera is the
/// fake-pixel blur the zoom rule exists to prevent, and a shake is precisely the kind of thing that would
/// smear every pixel on screen for a third of a second. <c>CameraSyncSystem</c> also snaps, so this is
/// belt-and-braces, but it also means the shake reads as deliberate pixel steps rather than as mush.</para>
///
/// <para><b>No RNG</b>, like <c>ParticleBurstSystem</c>: the offset comes from the elapsed time through a
/// fixed alternating pattern, so a replayed run shakes identically.</para>
///
/// <para>Each frame it REMOVES the offset it applied last frame before applying the new one, so the shake
/// never accumulates into a permanent camera drift. The follow will have eased from a position that still
/// included the previous offset — at a few pixels for a fraction of a second that error is invisible, and
/// the alternative (a second system to un-apply before follow) is machinery for nothing.</para>
/// </summary>
public sealed class CameraShakeSystem : ISystem<GameState>
{
    /// <summary>What a hit is worth: a couple of world pixels, gone in a fifth of a second. "Subtle" is the
    /// brief: enough to feel the hit landed, not enough to lose track of where the player is.</summary>
    private const float DamageStrength = 2.5f;
    private const float DamageSeconds = 0.18f;

    /// <summary>Direction flips per second. Fast enough to read as a jolt rather than as a slide.</summary>
    private const float Frequency = 38f;

    private readonly EntitySet _cameras;
    private readonly List<IDisposable> _subscriptions = [];

    private float _remaining;
    private float _total;
    private float _strength;
    private Vector2 _applied;

    public bool IsEnabled { get; set; } = true;

    public CameraShakeSystem(World world)
    {
        _cameras = world.GetEntities().With<CameraComponent>().With<TransformComponent>().AsSet();
        _subscriptions.Add(world.Subscribe<PlayerDamaged>(
            (in PlayerDamaged _) => Begin(DamageStrength, DamageSeconds)));
        _subscriptions.Add(world.Subscribe<CameraShake>(
            (in CameraShake shake) => Begin(shake.Strength, shake.Seconds)));
        // A reset must not leave the view mid-jolt.
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) => { _remaining = 0f; }));
    }

    /// <summary>Starts a shake, or REPLACES a weaker one in progress. Taking the stronger of the two
    /// stops a flurry of hits from either stacking into a screen-wrecking shake or, worse, each restart
    /// resetting the decay so the shake never ends.</summary>
    private void Begin(float strength, float seconds)
    {
        if (_remaining > 0f && strength <= _strength) return;
        _strength = strength;
        _total = MathF.Max(0.01f, seconds);
        _remaining = _total;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        foreach (var camera in _cameras.GetEntities())
        {
            var transform = camera.Get<TransformComponent>();

            // Undo last frame's offset first, whatever happens next — otherwise a shake that ends leaves
            // the camera permanently displaced by its final step.
            if (_applied != Vector2.Zero)
            {
                transform.Position -= _applied;
                _applied = Vector2.Zero;
            }

            if (_remaining <= 0f) return;
            _remaining -= state.Time;
            if (_remaining <= 0f)
            {
                _remaining = 0f;
                return;
            }

            // Decay linearly to zero, and alternate the direction on a fixed clock. The y term runs at a
            // different multiple so the motion is a jitter rather than a diagonal slide.
            var falloff = _remaining / _total;
            var phase = (_total - _remaining) * Frequency;
            var amplitude = _strength * falloff;
            var offset = new Vector2(
                MathF.Round(amplitude * MathF.Sign(MathF.Sin(phase))),
                MathF.Round(amplitude * 0.6f * MathF.Sign(MathF.Sin(phase * 0.63f))));

            transform.Position += offset;
            _applied = offset;
            return;
        }
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _cameras.Dispose();
    }
}
