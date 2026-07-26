using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Message;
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

    public bool IsEnabled { get; set; } = true;

    public SoundEffectsSystem(World world)
    {
        _world = world;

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
        _subscriptions.Add(world.Subscribe<ChestOpened>((in ChestOpened _) =>
            _world.Publish(new PlaySoundRequest(GameSounds.Chest, GameSounds.ChestVolume))));
    }

    private void Play(string key, float volume, ref int counter)
    {
        var step = counter++ % 3 - 1;   // -1, 0, +1, repeating
        _world.Publish(new PlaySoundRequest(key, volume, step * PitchSpread));
    }

    public void Update(GameState state) { }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
    }
}
