using System;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using Gmtk2026.Gameplay.Message;
using Microsoft.Xna.Framework;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// HOLD TO HEAL: burns blue flames into hearts while the heal key is down.
///
/// <para>One flame every <c>PlayerTuning.FlameConsumeSeconds</c>, and
/// <c>PlayerTuning.FlamesPerHeart</c> of them buy one heart back. The cost is deliberately most of a
/// full stock and the pace deliberately slow — a heart is over a second of standing still, which is a
/// real decision to make in a room that still has something in it.</para>
///
/// <para><b>A flame is spent at the END of its window, not the start.</b> That single choice is what
/// makes the interaction fair: the flame being burned blinks for its whole 0.3s and is only taken when
/// the timer completes, so letting go mid-burn keeps it. What you DO lose on release is everything
/// already fully burned toward the unfinished heart — an abandoned heal costs what it ate.</para>
///
/// <para><b>Every refusal is still an answer.</b> Holding the key at full hearts, or with less than a
/// heart's worth of flames, consumes nothing and instead sets a <see cref="HealFeedback"/> the meter
/// blinks. The "not enough flames" case matters most: without it, holding the key with three flames
/// would silently eat all three for nothing.</para>
///
/// <para><b>Healing is a COMMITMENT, and three rules make it one.</b> She must be standing on ground (the
/// sparkle effect is drawn rising off the floor, so the rule and the art agree); she cannot run, jump or
/// swing while flames are going in (<c>PlayerControlSystem</c> and <c>AttackSystem</c> read
/// <see cref="HealFeedback.Consuming"/> — H takes precedence); and a hit cancels it outright. Without those
/// the 1.2s price was free: you could heal while walking away from the thing that hurt you.</para>
///
/// <para><b>The cancel LATCHES until the key comes up.</b> A player who never releases would otherwise
/// resume the moment she lands, which is not what "the hit cancelled it" means.</para>
///
/// <para>Runs FIRST in the gameplay group, ahead of <c>control</c>: the movement lock reads the feedback
/// this system writes, and reading it a frame late would leak one frame of running into every heal.</para>
///
/// <para>Pause-gated with the rest of gameplay, so a frozen world does not heal.</para>
/// </summary>
public sealed class FlameHealSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly EntitySet _fxs;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;
    private readonly World _world;
    private readonly IDisposable _damageSubscription;
    private bool _hitTaken;

    public bool IsEnabled { get; set; } = true;

    public FlameHealSystem(World world, GameInputs inputs, PlayerTuning tuning)
    {
        _world = world;
        _inputs = inputs;
        _t = tuning;
        _players = world.GetEntities()
            .With<HealthComponent>()
            .With<PlayerLoadoutComponent>()
            .With<PlayerStateComponent>()
            .AsSet();
        _fxs = world.GetEntities().With<HealFxComponent>().With<TransformComponent>().AsSet();
        // Flagged rather than handled inline: the message can arrive at any point in the frame, and the
        // cancel belongs at the top of the next Update where every other decision is made.
        _damageSubscription = world.Subscribe<PlayerDamaged>((in PlayerDamaged _) => _hitTaken = true);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        foreach (var player in _players.GetEntities())
        {
            var health = player.Get<HealthComponent>();
            var loadout = player.Get<PlayerLoadoutComponent>();
            var s = player.Get<PlayerStateComponent>();

            if (s.HeartWonFlash > 0f)
            {
                s.HeartWonFlash -= state.Time;
                if (s.HeartWonFlash <= 0f) s.HeartWonIndex = -1;
            }

            var held = _inputs.Heal.Pressed(state);

            // A hit cancels outright, and the latch holds until she lets go of the key.
            if (_hitTaken && s.HealFeedback == HealFeedback.Consuming)
            {
                Logger.Debug($"Heal cancelled by a hit — {s.FlamesBurned} flame(s) lost.");
                s.HealLockedOut = true;
            }
            _hitTaken = false;
            if (!held) s.HealLockedOut = false;

            // Standing on ground only. Airborne is silent rather than a refusal: a beep on every jump with
            // the key down would be noise, and the sparkles are drawn rising off a floor she is not on.
            if (!held || s.HealLockedOut || !s.Grounded)
            {
                Abandon(s, loadout);
                ShowFx(player, false);
                return;
            }

            s.HealBlinkClock += state.Time;

            // Full hearts wins over everything: the answer is "there is nothing to heal", whatever the
            // flame stock looks like.
            if (health.Current >= health.Max)
            {
                Deny(s, HealFeedback.HeartsFull);
                Settle(s, loadout);
                ShowFx(player, false);
                return;
            }

            // Not enough for a whole heart — show how many more are needed and touch nothing.
            //
            // The flames ALREADY BURNED toward this heart count: they are spent, but they are spent on
            // THIS heart, so a heal in progress is not short of anything. Testing the stock alone aborted
            // every heal at its third flame (five in stock, two burnt, three left, "three is less than
            // four") — it refunded nothing and simply ate two flames for no heart, forever.
            if (loadout.Flames + s.FlamesBurned < _t.FlamesPerHeart)
            {
                Deny(s, HealFeedback.NeedMoreFlames);
                Settle(s, loadout);
                ShowFx(player, false);
                return;
            }

            s.HealFeedback = HealFeedback.Consuming;
            ShowFx(player, true);
            s.FlameBurnTimer += state.Time;
            // Heal-speed items SHORTEN the per-flame window, so a stacked build heals in a fraction of the
            // 1.2s the base cost implies.
            var window = _t.FlameConsumeSeconds / MathF.Max(0.05f, loadout.HealSpeedMultiplier);
            if (s.FlameBurnTimer < window) return;

            // The window closed: NOW the flame is paid.
            s.FlameBurnTimer -= window;
            loadout.Flames = Math.Max(0, loadout.Flames - 1);
            s.FlamesBurned++;
            _world.Publish(new FlameConsumed(loadout.Flames));

            if (s.FlamesBurned < _t.FlamesPerHeart) return;

            // A heart. Announce the escrow BEFORE clearing it — the slots that were green are only
            // knowable from this count, and the next line destroys it.
            _world.Publish(new FlamesSettled(loadout.Flames, s.FlamesBurned, Fulfilled: true));

            // It flashes at the index it landed on, which is the one that just filled.
            s.FlamesBurned = 0;
            s.FlameBurnTimer = 0f;
            var wonIndex = (int)MathF.Round(health.Current);
            health.Current = MathF.Min(health.Max, health.Current + 1f);
            s.HeartWonIndex = wonIndex;
            s.HeartWonFlash = _t.HealFlashSeconds;
            _world.Publish(new HeartRestored(wonIndex));
            Logger.Info($"Heart restored ({health.Current:0}/{health.Max:0}); flames left {loadout.Flames}.");
            return;
        }
    }

    /// <summary>
    /// Enters a refusal, announcing it only on the FRAME IT BEGINS. The state itself is true for every
    /// frame of the hold, so publishing unconditionally would fire the message (and its sound) sixty times
    /// a second — the edge is what makes "you cannot" a single event.
    ///
    /// <para><b>A refusal riding the tail of a SUCCESS is swallowed.</b> Spend your last four flames, win
    /// the heart, keep holding: the stock is now empty, so the very next frame is a legitimate "not enough
    /// flames" — and announcing it stacks an error tone on top of the heart you just earned. Worse, it
    /// punishes holding: release a moment earlier and there is no complaint at all. While the won-heart
    /// flash is still running the success owns the moment; hearing the refusal takes a fresh press.</para>
    /// </summary>
    private void Deny(PlayerStateComponent s, HealFeedback reason)
    {
        var swallow = reason == HealFeedback.NeedMoreFlames && s.HeartWonFlash > 0f;
        // The state still advances either way, so the edge is consumed and the rest of this hold stays
        // quiet rather than beeping the instant the flash ends.
        if (s.HealFeedback != reason && !swallow) _world.Publish(new HealDenied(reason));
        s.HealFeedback = reason;
    }

    /// <summary>Key released (or nothing to do): drop the part-burned heart. The flame mid-burn is NOT
    /// taken — its window never completed.</summary>
    /// <summary>Drops any escrow without touching the feedback — a refusal keeps its own state but must
    /// still turn its green flames red.</summary>
    private void Settle(PlayerStateComponent s, PlayerLoadoutComponent loadout)
    {
        if (s.FlamesBurned > 0)
            _world.Publish(new FlamesSettled(loadout.Flames, s.FlamesBurned, Fulfilled: false));
        s.FlameBurnTimer = 0f;
        s.FlamesBurned = 0;
    }

    private void Abandon(PlayerStateComponent s, PlayerLoadoutComponent loadout)
    {
        // Same announcement, Fulfilled: false — the greens go red without ceremony, because nothing was
        // bought with them.
        if (s.FlamesBurned > 0)
            _world.Publish(new FlamesSettled(loadout.Flames, s.FlamesBurned, Fulfilled: false));
        s.FlameBurnTimer = 0f;
        s.FlamesBurned = 0;
        s.HealFeedback = HealFeedback.None;
        s.HealBlinkClock = 0f;
    }

    /// <summary>Parks the sparkle effect on the player's centre and shows or hides it.
    ///
    /// <para>Centred on her transform, which IS her body centre — and because the artist drew the ink in the
    /// bottom rows of a 32px cell, that lands the sparkles at her boots rather than across her chest.
    /// Colour rather than a flag carries visibility, the same way the slash effect does: one long-lived
    /// entity, transparent between uses.</para></summary>
    private void ShowFx(Entity player, bool visible)
    {
        var position = player.Get<TransformComponent>().Position;
        foreach (var fx in _fxs.GetEntities())
        {
            ref var transform = ref fx.Get<TransformComponent>();
            transform.Position = position;
            ref var sprite = ref fx.Get<SpriteInfoComponent>();
            sprite.Color = visible ? Color.White : Color.Transparent;
            ref var anim = ref fx.Get<SpriteAnimationComponent>();
            anim.Playing = visible;
            if (!visible) { anim.Time = 0f; anim.FrameIndex = -1; }
            break;
        }
    }

    public void Dispose()
    {
        _damageSubscription.Dispose();
        _players.Dispose();
        _fxs.Dispose();
    }
}
