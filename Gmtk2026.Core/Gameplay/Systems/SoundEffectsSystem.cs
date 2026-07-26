using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Audio;
using MonoDreams.Component.Draw;
using MonoDreams.Message;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Turns gameplay events into sounds. Every SFX in the game is published from here, translating the
/// messages the gameplay systems already send into <c>PlaySoundRequest</c>s with the volumes from
/// <see cref="GameSounds"/>.
///
/// <para><b>One system owns audio policy.</b> The alternative — each system publishing its own
/// <c>PlaySoundRequest</c> — scatters volume balance across ten files and makes "the swing is too loud" a
/// hunt. Here the whole mix is one screenful, and a gameplay system's only obligation is to say what
/// happened.</para>
///
/// <para><b>Pitch varies with the event index, not randomly.</b> Repeated identical samples fatigue fast
/// (a flurry of hits sounds like a machine), but RNG would break replay determinism the way the particle
/// system is careful not to. A rolling counter per sound gives variety that reproduces exactly.</para>
///
/// <para>Runs OUTSIDE the pause gate: it only reacts to messages, and the systems that publish them are
/// gated already — so a frozen world is silent without this needing to know about the freeze.</para>
/// </summary>
public sealed class SoundEffectsSystem : ISystem<GameState>
{
    /// <summary>How far the rolling pitch wobble reaches, in octaves (the API's unit). Small: this is
    /// variety, not a melody.</summary>
    private const float PitchSpread = 0.06f;

    private readonly World _world;
    private readonly List<IDisposable> _subscriptions = [];
    private int _hits;
    private int _swings;
    private int _coins;
    private int _deaths;
    private int _flames;

    /// <summary>The chest whose unlock animation we are waiting on, or <c>default</c> when none. Set by
    /// <c>ChestOpened</c> and cleared the moment its sound fires, so it is at most one chest deep — you
    /// cannot pay for a second chest while the first one's ceremony has the world frozen.</summary>
    private Entity _opening;

    /// <summary>Players, for the heal-burn loop: it follows a STATE (is she consuming?) rather than an
    /// event, so it cannot be driven by a subscription.</summary>
    private readonly EntitySet _players;

    /// <summary>The looping burn's source entity, created on demand.</summary>
    private Entity _burn;

    public bool IsEnabled { get; set; } = true;

    public SoundEffectsSystem(World world)
    {
        _world = world;
        _players = world.GetEntities().With<PlayerStateComponent>().AsSet();

        _subscriptions.Add(world.Subscribe<AttackSwung>((in AttackSwung _) =>
            Play(GameSounds.Swing, GameSounds.SwingVolume, ref _swings)));
        _subscriptions.Add(world.Subscribe<EnemyStruck>((in EnemyStruck _) =>
            Play(GameSounds.Hit, GameSounds.HitVolume, ref _hits)));
        _subscriptions.Add(world.Subscribe<EnemyDied>((in EnemyDied died) =>
        {
            // A countdown cull kills the whole world at once; playing 150 death sounds in one frame is a
            // wall of noise, so only a death that PAID (i.e. the player earned it) is heard.
            if (died.Rewards) Play(GameSounds.EnemyDeath, GameSounds.EnemyDeathVolume, ref _deaths);
        }));
        _subscriptions.Add(world.Subscribe<PlayerDamaged>((in PlayerDamaged _) =>
            _world.Publish(new PlaySoundRequest(GameSounds.Hurt, GameSounds.HurtVolume))));
        _subscriptions.Add(world.Subscribe<PlayerLanded>((in PlayerLanded _) =>
            _world.Publish(new PlaySoundRequest(GameSounds.Land, GameSounds.LandVolume))));
        _subscriptions.Add(world.Subscribe<CoinCollected>((in CoinCollected _) =>
            Play(GameSounds.Coin, GameSounds.CoinVolume, ref _coins)));
        // Touching a fire is heard at the touch, even though the flame is not credited until its specks
        // reach the HUD — the feedback belongs to the contact, the count belongs to the arrival.
        _subscriptions.Add(world.Subscribe<FlameCollected>((in FlameCollected _) =>
            Play(GameSounds.FlameCollect, GameSounds.FlameCollectVolume, ref _flames)));
        // One per flame actually SPENT — never for one that was mid-burn when the key came up.
        _subscriptions.Add(world.Subscribe<FlameConsumed>((in FlameConsumed _) =>
            _world.Publish(new PlaySoundRequest(GameSounds.FlameIgnite, GameSounds.FlameIgniteVolume))));
        // Only the NOT-ENOUGH-FLAMES refusal makes a sound. The full-hearts one already answers by
        // shaking every heart, and a beep for "you are perfectly healthy" would scold the player for
        // pressing a key that had nothing to do.
        _subscriptions.Add(world.Subscribe<HeartRestored>((in HeartRestored _) =>
            _world.Publish(new PlaySoundRequest(GameSounds.HealSuccess, GameSounds.HealSuccessVolume))));
        _subscriptions.Add(world.Subscribe<HealDenied>((in HealDenied denied) =>
        {
            if (denied.Reason != HealFeedback.NeedMoreFlames) return;
            _world.Publish(new PlaySoundRequest(GameSounds.HealDenied, GameSounds.HealDeniedVolume));
        }));
        _subscriptions.Add(world.Subscribe<ChestOpened>((in ChestOpened opened) =>
        {
            // The transaction is heard immediately — the coins leave the wallet on this very frame.
            _world.Publish(new PlaySoundRequest(GameSounds.ChestPay, GameSounds.ChestPayVolume));
            _world.Publish(new PlaySoundRequest(GameSounds.Chest, GameSounds.ChestVolume));
            // The OPENING is heard later, when the lid is actually moving. Held rather than played, and
            // released by Update below once the art gets there.
            _opening = opened.Chest;
        }));
    }

    private void Play(string key, float volume, ref int counter)
    {
        var step = counter++ % 3 - 1;   // -1, 0, +1, repeating
        _world.Publish(new PlaySoundRequest(key, volume, step * PitchSpread));
    }

    /// <summary>The two sounds that are not answers to a message: the chest-opening sound (an event that
    /// has to WAIT for the art) and the heal burn (a STATE, held for as long as flames are going in).
    /// (Ambient music moved to <c>AmbientMusicSystem</c> when the tracks became streamed Songs — a
    /// different backend, and four of them rather than one.)</summary>
    public void Update(GameState state)
    {
        ReleaseChestOpenSound();
        UpdateHealBurn();
    }

    /// <summary>
    /// Runs the looping burn for exactly as long as flames are actually being consumed.
    ///
    /// <para>Gated on <c>HealFeedback.Consuming</c> and nothing else, which is what makes it honest: the
    /// two REFUSALS (full hearts, not enough flames) hold the key down without burning anything, and a fire
    /// roaring through them would tell the player the heal was working.</para>
    ///
    /// <para>It is the only looping SFX in the game, hence the only one on an entity: a fire-and-forget
    /// <c>PlaySoundRequest</c> has no handle to stop when the key comes up.</para>
    /// </summary>
    private void UpdateHealBurn()
    {
        var consuming = false;
        foreach (var player in _players.GetEntities())
        {
            consuming = player.Get<PlayerStateComponent>().HealFeedback == HealFeedback.Consuming;
            break;
        }

        var live = _burn != default && _burn.IsAlive;
        if (consuming)
        {
            if (!live)
            {
                _burn = _world.CreateEntity();
                _burn.Set(new EntityInfoComponent("HealBurnLoop"));
                _burn.Set(new AudioSourceComponent(
                    GameSounds.FlameBurn, loop: true, volume: GameSounds.FlameBurnVolume));
                return;
            }
            // AudioSourceComponent is a CLASS and AudioSystem reconciles the whole set every update, so
            // writing the field is the whole API.
            var source = _burn.Get<AudioSourceComponent>();
            if (source.State == AudioPlaybackState.Stopped) source.State = AudioPlaybackState.Playing;
        }
        else if (live)
        {
            _burn.Get<AudioSourceComponent>().State = AudioPlaybackState.Stopped;
        }
    }

    /// <summary>
    /// Releases the chest-opening sound when the chest's own sprite reaches
    /// <see cref="ChestSprites.OpenSoundFrame"/>.
    ///
    /// <para>Reading the animator's <c>FrameIndex</c> rather than counting
    /// <c>OpenSoundFrame * FrameSeconds</c> off a timer is the point: there is one clock for the lid and
    /// the sound it makes, so retiming the strip cannot leave them disagreeing. It costs a one-frame
    /// (~16ms) lag, because <c>logic.sfx</c> is registered ahead of <c>spriteAnim</c> and therefore sees
    /// last frame's index — immaterial against an 85ms frame, and the alternative (moving this system
    /// after the animator) would put audio policy in the middle of the draw-prep run.</para>
    ///
    /// <para>The test is <c>&gt;=</c>, not <c>==</c>: the index only ever climbs, so a dropped frame at a
    /// bad moment still fires the sound instead of swallowing it. The world is frozen for the ceremony,
    /// which is why this can run at all — the system sits outside the pause gate.</para>
    /// </summary>
    private void ReleaseChestOpenSound()
    {
        if (_opening == default) return;
        // A run reset (or anything else that takes the chest with it) leaves nothing to wait for.
        if (!_opening.IsAlive || !_opening.Has<SpriteAnimationComponent>())
        {
            _opening = default;
            return;
        }
        if (_opening.Get<SpriteAnimationComponent>().FrameIndex < ChestSprites.OpenSoundFrame) return;
        _world.Publish(new PlaySoundRequest(GameSounds.ChestOpen, GameSounds.ChestOpenVolume));
        _opening = default;
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _players.Dispose();
    }
}
