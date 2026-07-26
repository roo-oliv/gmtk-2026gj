using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Message;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The roguelike world loop: <b>everything resets each run</b>.
///
/// <para><b>There is no finish line any more.</b> A world used to end by touching a green slab, which banked
/// the remaining clock as a bonus on the next one. Beating the NECROMANCER is now the only way out, and he
/// stands on the very cell that slab occupied — so a run that reached the exit and a run that reached the
/// boss are the same run, and the clock is no longer a currency you carry between worlds.</para>
///
/// Consumes <see cref="RunReset"/> requests (out of time / death / manual R) for the hard resets.
/// The reset itself: player back at spawn with full HP, wallet and inventory cleared, clock
/// rebuilt — chests re-deal, enemies respawn, the boss gate closes, and dropped items evaporate in
/// their own systems (all subscribe to the same <see cref="RunReset"/>). Also renders the shared
/// fading status line. Runs OUTSIDE the pause gate (R must work anytime; closes the menu on reset).
///
/// <para><b>A reset is now two different events wearing one message.</b> A run that ENDED (death, the clock)
/// starts the ladder over and reproduces the tutorial's deliberately-damaged start; a run that ADVANCED a
/// world (<c>WorldAdvanceSystem</c>, after the Necromancer falls) keeps every item she is carrying and brings
/// both pools back FULL — the items are the whole reason to go one deeper. The two are told apart by
/// <c>WorldProgress.Index</c>, which is raised only by beating him and dropped back here by the run-enders,
/// so "which world is this" and "does she keep what she has" are one fact rather than two that can disagree.
/// A manual R is deliberately NOT a run-ender for that purpose: <c>WorldGenSystem</c> republishes its own
/// rebuild as a <c>Manual</c> reset, so treating Manual as the end of a run would wipe the ladder one frame
/// after every advance raised it.</para>
/// </summary>
public sealed class RunFlowSystem : ISystem<GameState>
{
    private const float StatusFadeSeconds = 0.7f;

    private readonly World _world;
    private readonly EntitySet _players;
    private readonly EntitySet _spawns;
    private readonly EntitySet _cameras;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;
    private readonly PauseGate _pause;
    private readonly StatusLine _status;
    private readonly WorldProgress _progress;
    private readonly Entity _statusText;
    private readonly BitmapFont _font;
    private readonly List<IDisposable> _subscriptions = [];

    private RunResetReason? _pendingReset;

    public bool IsEnabled { get; set; } = true;

    public RunFlowSystem(World world, GameInputs inputs, PlayerTuning tuning, PauseGate pause,
        StatusLine status, BitmapFont font, WorldProgress? progress = null)
    {
        _progress = progress ?? new WorldProgress();
        _world = world;
        _players = world.GetEntities().With<PlayerStateComponent>().AsSet();
        _spawns = world.GetEntities().With<PlayerSpawnComponent>().With<TransformComponent>().AsSet();
        _cameras = world.GetEntities().With<CameraComponent>().With<TransformComponent>().AsSet();
        _inputs = inputs;
        _t = tuning;
        _pause = pause;
        _status = status;
        _font = font;
        _subscriptions.Add(world.Subscribe<RunReset>(OnRunReset));
        _subscriptions.Add(world.Subscribe<CollisionMessage>(OnCollision));
        // The DEATH WARD listens to the blow, not to the reset — see TryWard for why the obvious place is
        // the wrong one.
        _subscriptions.Add(world.Subscribe<PlayerDamaged>(OnPlayerDamaged));

        _statusText = world.CreateEntity();
        _statusText.Set(new EntityInfoComponent("StatusText"));
        _statusText.Set(new TransformComponent(new Vector2(640, 600)));
        _statusText.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = 0.96f,
            TextContent = "",
            Font = font,
            Color = Color.Transparent,
            Scale = GameplayLayers.HudTextScale,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        _statusText.Set<VisibleComponent>();
    }

    private void OnRunReset(in RunReset message) => _pendingReset ??= message.Reason;

    private void OnCollision(in CollisionMessage message)
    {
    }

    /// <summary>
    /// The DEATH WARD (<c>ItemStat.DeathWard</c>): a fatal blow refused, paid for in blue flames.
    ///
    /// <para><b>It hangs off the damage, not off the reset, and that is the whole trick.</b> The obvious
    /// implementation — swallow <c>RunResetReason.Death</c> where this system consumes it — reads correctly
    /// and is wrong: <c>RunReset</c> is published SYNCHRONOUSLY and half the game is subscribed to it, so by
    /// the time it arrives here the coins, the corpses, the floating fires, the dropped items and the boss's
    /// flames have already been swept. Swallowing it then does not save the run, it wipes the world and
    /// leaves her standing in it. All three damage sites (<c>EnemyContactSystem</c>,
    /// <c>HazardResponseSystem</c>, the Necromancer's flames) instead publish <see cref="PlayerDamaged"/>
    /// AFTER subtracting and BEFORE testing for death, and each then re-reads <c>HealthComponent.Current</c>
    /// — which is a class, so putting a heart back inside this handler means the blow is simply not fatal
    /// and no reset is ever published at all. One interception, three sites, nothing to swallow.</para>
    ///
    /// <para>The price is one heart's worth of flames — <c>PlayerTuning.FlamesPerHeart</c>, the same four
    /// <c>FlameHealSystem</c> charges — because that is exactly what the ward IS: the heal she did not have
    /// time to cast, cast for her at the last possible instant. Reusing the number keeps the two from
    /// drifting into "healing costs four but dying costs six" with nothing to explain the difference.</para>
    ///
    /// <para>One save per WORLD, not per run: <c>DeathWardsSpent</c> is cleared in <see cref="DoReset"/>, so
    /// going one deeper recharges it and a single Legendary cannot make the ladder unlosable.</para>
    /// </summary>
    private void OnPlayerDamaged(in PlayerDamaged blow)
    {
        foreach (var player in _players.GetEntities())
        {
            if (!player.Has<HealthComponent>() || !player.Has<PlayerLoadoutComponent>()) return;
            var health = player.Get<HealthComponent>();
            if (health.Current > 0f) return;

            var loadout = player.Get<PlayerLoadoutComponent>();
            if (loadout.DeathWardsLeft <= 0 || loadout.Flames < _t.FlamesPerHeart) return;

            loadout.Flames -= _t.FlamesPerHeart;
            loadout.DeathWardsSpent++;
            health.Current = 1f;

            // The knockback and the hurt lock the blow applied are LEFT ALONE — she was hit, and the ward
            // buys the heart back, not the impact. Only the invulnerability window is widened to the full
            // hurt window, so the ward can never be spent twice on the same crowd in the same second.
            var s = player.Get<PlayerStateComponent>();
            s.InvulnTimer = MathF.Max(s.InvulnTimer, _t.HurtInvulnSeconds);

            _status.Show($"DEATH WARD — {_t.FlamesPerHeart} FLAMES BURNED");
            // Rising embers in the flames' own colour: the burst has to say WHERE the price came from, or
            // surviving a fatal hit reads as the game being generous rather than as something being spent.
            _world.Publish(new ParticleBurst(blow.Position, Palette.LifeFire, Count: 18, Speed: 92f,
                Seconds: 0.5f, Size: 2f, GravityScale: -0.35f, Drag: 2.4f));
            // The heart-bought-back shimmer, which is precisely what happened.
            _world.Publish(new PlaySoundRequest(GameSounds.HealSuccess, GameSounds.HealSuccessVolume));
            Logger.Info($"Death ward spent ({loadout.DeathWardsLeft} left this world) — " +
                        $"{_t.FlamesPerHeart} flames burned, {loadout.Flames} in stock.");
            return;
        }
    }

    public void Update(GameState state)
    {
        if (!IsEnabled)
        {
            _pendingReset = null;
            return;
        }

        RenderStatus(state.Time);

        // R no longer resets directly: ConfirmDialogSystem asks first and publishes RunReset on a yes.
        // Reset requests still arrive here as MESSAGES (death, out of time, the dialog's confirm), so this
        // system's job is unchanged — it just no longer reads the key.

        if (_pendingReset is { } reason)
        {
            _pendingReset = null;
            // The run is over, so the ladder goes back to its first rung — BEFORE the index is read below,
            // because the index is what decides whether she keeps what she is carrying.
            if (reason is RunResetReason.Death or RunResetReason.OutOfTime) _progress.Reset();
            var advancing = _progress.Index > 0;
            DoReset(advancing ? $"WORLD {_progress.Number} — THE COUNT BEGINS AGAIN" : reason switch
            {
                RunResetReason.OutOfTime => "OUT OF TIME — NEW RUN",
                RunResetReason.Death => "YOU DIED — NEW RUN",
                RunResetReason.Manual => "RUN RESET",
                _ => "NEW RUN",
            }, advancing);
        }
    }

    /// <summary>Everything resets each run — except what she carried down from the world above, when
    /// <paramref name="advancing"/>.</summary>
    private void DoReset(string statusLabel, bool advancing)
    {
        var spawn = FindSpawn();
        _pause.MenuOpen = false;

        foreach (var player in _players.GetEntities())
        {
            PlayerOps.Teleport(player, spawn);

            var s = player.Get<PlayerStateComponent>();
            s.Facing = 1;
            s.Grounded = false;
            s.WallLeft = false;
            s.WallRight = false;
            s.LastGroundedTime = float.MinValue;
            s.LastWallTime = float.MinValue;
            s.JumpPressedTime = float.MinValue;
            s.VarJumpTimer = 0;
            s.WallJumpLockTimer = 0;
            s.HurtLockTimer = 0;
            s.AttackCooldownTimer = 0;
            s.LastSafePosition = spawn;
            s.InvulnTimer = _t.ResetInvulnSeconds;

            var health = player.Get<HealthComponent>();
            var loadout = player.Get<PlayerLoadoutComponent>();
            loadout.Coins = 0;               // the wallet is one world's economy — see the branch below
            loadout.FlamesInFlight = 0;      // FlameFlightSystem wipes the specks; this reopens the gate
            // The death ward recharges per WORLD, and this is the only place that says so. It is cleared on
            // both branches deliberately: on a run-ender the loadout is wiped below anyway, and on an
            // ADVANCE the recharge is the reward — she paid for the save with flames she no longer has.
            loadout.DeathWardsSpent = 0;

            if (advancing)
            {
                // What she EARNED comes with her: the loadout is untouched, so the multipliers it derives are
                // exactly what they were when he fell, and both pools come back FULL — she is starting a
                // harder world, not repeating a lesson. Flames are set after the recompute because their cap
                // is a derived field, and a heal-speed or flame-slot item makes the two disagree otherwise.
                // The wallet does NOT travel: carrying a hoard down would buy out the next world's chests
                // before its first enemy, and the coins are what make its enemies worth killing.
                loadout.Recompute();
                loadout.Flames = loadout.FlameCapacity;
                health.Current = health.Max;
            }
            else
            {
                // A reset re-runs the TUTORIAL START, not a full heal: the room it drops her back into still
                // has its four flames, and arriving there already whole would make them litter.
                health.Current = MathF.Max(1f, health.Max - _t.StartingHeartsMissing);
                loadout.Flames = _t.StartWithEmptyFlames ? 0 : loadout.FlameCapacity;
                loadout.Carried.Clear();
                loadout.Recompute();
            }

            var clock = player.Get<WorldClockComponent>();
            clock.Remaining = _t.CycleSeconds;
            clock.Cycle = 0;
            // The cycle multiplier resets even on an advance, and that is the HANDOFF between the two ways
            // enemies harden: the world's dials are baked into what EnemySpawnSystem creates, and the cycle
            // then multiplies from there. Carrying the old world's multiplier across would compound one
            // world's countdown into the next one's opening minute.
            clock.Multiplier = 1f;
            clock.Frozen = false;
        }

        foreach (var cam in _cameras.GetEntities())
        {
            var transform = cam.Get<TransformComponent>();
            transform.Position = spawn;
            transform.CommitPosition();
        }

        _status.Show(statusLabel);
        Logger.Info($"Run reset — world {_progress.Number}, player at {spawn}, " +
                    $"clock {_t.CycleSeconds:0}s" +
                    (advancing ? ", carrying her loadout down whole." : "."));
    }

    private Vector2 FindSpawn()
    {
        foreach (var spawn in _spawns.GetEntities())
            return spawn.Get<TransformComponent>().Position;
        return new Vector2(120, -100);
    }

    private static string FormatClock(float seconds) =>
        $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";

    // ─── Status line ──────────────────────────────────────────────────────────

    private void RenderStatus(float dt)
    {
        ref var text = ref _statusText.Get<DynamicTextComponent>();
        if (_status.Timer <= 0)
        {
            text.Color = Color.Transparent;
            return;
        }

        _status.Timer -= dt;
        if (text.TextContent != _status.Text)
        {
            text.TextContent = _status.Text;
            var width = _font.MeasureString(_status.Text).Width * text.Scale;
            // Lower-center, clear of the inventory menu (which pickups now auto-open) and the hint bar.
            _statusText.Get<TransformComponent>().Position = new Vector2(640 - width / 2f, 600);
        }
        var alpha = MathHelper.Clamp(_status.Timer / StatusFadeSeconds, 0f, 1f);
        text.Color = Palette.StatusText * alpha;
    }

    public void Dispose()
    {
        foreach (var sub in _subscriptions) sub.Dispose();
        _players.Dispose();
        _spawns.Dispose();
        _cameras.Dispose();
    }
}
