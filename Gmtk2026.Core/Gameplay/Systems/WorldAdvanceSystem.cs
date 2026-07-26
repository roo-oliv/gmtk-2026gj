using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Message;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Beating the Necromancer ADVANCES the run a world; it does not end it. The ladder he stands on is
/// <see cref="WorldProgress"/> — the index goes up, every scaling dial with it, and the world is thrown away
/// and generated again from the same parameters one notch harder.
///
/// <para><b>The advance is one line of work and one line of ordering.</b> It is
/// <c>WorldProgress.Advance()</c> followed by a <c>RunReset</c>, because the reset is already the seam the
/// whole game re-derives across: <c>WorldGenSystem</c> bumps the seed and rebuilds on the next frame,
/// spawns/chests/flow re-deal against the new markers, and the tutorial props (the Necromancer included) are
/// handed out AFTER the rebuild's own reset. Nothing here has to know how a world is built, and no second
/// regeneration path exists to disagree with the first. What survives the reset — her items, and the pools
/// coming back full — is <c>RunFlowSystem</c>'s business, decided off the very index this raises.</para>
///
/// <para><b>A beat before it.</b> The world is not swapped on the frame of the killing blow: a screen that
/// replaces everything the instant a hit lands reads as a crash rather than as a victory. So
/// <see cref="SavourSeconds"/> of the world he was holding, with his fall on the status line, and then the
/// rebuild. The beat is Pausable with the rest of gameplay, so a menu or a chest ceremony holds it.</para>
///
/// <para><b>A run that ENDS during the beat cancels it.</b> His corpse still has a collider, so she can still
/// die standing on him; a death publishes its own reset and starts the ladder over, and letting the pending
/// advance fire afterwards would raise the index on a world that had already been thrown away.</para>
///
/// <para><b><see cref="WorldAdvanced"/> goes out a frame LATE, deliberately.</b> Its contract is "after the
/// regeneration", and the regeneration happens inside <c>WorldGenSystem.Update</c> — which the screen
/// registers AHEAD of this system, so the next tick is the first moment the world the message describes
/// actually exists.</para>
/// </summary>
public sealed class WorldAdvanceSystem : ISystem<GameState>
{
    /// <summary>How long the world he was holding stays up after he falls. In the same register as the exit
    /// celebration (<c>RunFlowSystem</c>) — long enough to read as a beat, short enough not to be a wait.</summary>
    private const float SavourSeconds = 1.8f;

    private readonly World _world;
    private readonly PlayerTuning _t;
    private readonly StatusLine _status;
    private readonly BossState _boss;
    private readonly WorldProgress _progress;
    private readonly List<IDisposable> _subscriptions = [];

    private bool _pending;
    private float _timer;
    private bool _announce;

    public bool IsEnabled { get; set; } = true;

    public WorldAdvanceSystem(World world, PlayerTuning tuning, StatusLine status,
        BossState boss, WorldProgress progress)
    {
        _world = world;
        _t = tuning;
        _status = status;
        _boss = boss;
        _progress = progress;
        _subscriptions.Add(world.Subscribe<NecromancerDefeated>(OnDefeated));
        // Any reset that arrives while the beat is running has already replaced the world we were about to
        // replace — see the class doc. Our OWN reset clears _pending before it publishes, so this cannot
        // cancel the advance it is part of.
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) => _pending = false));
    }

    private void OnDefeated(in NecromancerDefeated defeat)
    {
        if (_pending) return;
        _pending = true;
        _timer = SavourSeconds;
        _status.Show($"THE NECROMANCER OF WORLD {_progress.Number} FALLS", SavourSeconds + 1f);
        Logger.Info($"[world] Necromancer down at {defeat.Position} — world {_progress.Number} ends in " +
                    $"{SavourSeconds:0.0}s.");
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        if (_announce)
        {
            _announce = false;
            _world.Publish(new WorldAdvanced(_progress.Index));
        }

        if (!_pending) return;
        _timer -= state.Time;
        if (_timer > 0f) return;

        _pending = false;
        _progress.Advance();
        Logger.Info($"[world] Advancing to world {_progress.Number} — enemies x{_progress.CountScale:0.00} " +
                    $"count, x{_progress.StrengthScale:0.00} strength, x{_progress.HealthScale:0.00} health; " +
                    $"chests +{_progress.LootBonus:0.00} luck.");
        // The reset does everything else: the seed advances, the layout is rebuilt one frame from now, the
        // tutorial band comes back with her standing in it, and the Necromancer is re-placed with the props.
        // Deliberately NOT a bespoke reason — a world advance is a run reset that keeps her, and the systems
        // that sweep on a reset must sweep for exactly the same reasons they always do.
        _world.Publish(new RunReset(RunResetReason.Manual));
        _announce = true;
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        GC.SuppressFinalize(this);
    }
}
