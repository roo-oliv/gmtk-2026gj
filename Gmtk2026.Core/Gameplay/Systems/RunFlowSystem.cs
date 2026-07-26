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
/// The roguelike world loop: <b>everything resets each run</b>. Watches Goal-layer contacts —
/// reaching the exit banks the remaining clock, celebrates briefly (clock frozen), and starts the
/// next world with the banked bonus on top (single-world prototype: the same world, re-dealt).
/// Consumes <see cref="RunReset"/> requests (out of time / death / manual R) for the hard resets.
/// The reset itself: player back at spawn with full HP, wallet and inventory cleared, clock
/// rebuilt — chests re-deal, enemies respawn, the boss gate closes, and dropped items evaporate in
/// their own systems (all subscribe to the same <see cref="RunReset"/>). Also renders the shared
/// fading status line. Runs OUTSIDE the pause gate (R must work anytime; closes the menu on reset).
/// </summary>
public sealed class RunFlowSystem : ISystem<GameState>
{
    private const float ClearCelebrationSeconds = 1.6f;
    private const float StatusFadeSeconds = 0.7f;

    private readonly World _world;
    private readonly EntitySet _players;
    private readonly EntitySet _spawns;
    private readonly EntitySet _cameras;
    private readonly GameInputs _inputs;
    private readonly PlayerTuning _t;
    private readonly PauseGate _pause;
    private readonly StatusLine _status;
    private readonly Entity _statusText;
    private readonly BitmapFont _font;
    private readonly List<IDisposable> _subscriptions = [];

    private RunResetReason? _pendingReset;
    private bool _goalTouched;
    private bool _celebrating;
    private float _celebrationTimer;
    private float _bankedSeconds;

    public bool IsEnabled { get; set; } = true;

    public RunFlowSystem(World world, GameInputs inputs, PlayerTuning tuning, PauseGate pause,
        StatusLine status, BitmapFont font)
    {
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
        if (message.Layer == CollisionLayers.Goal) _goalTouched = true;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled)
        {
            _goalTouched = false;
            _pendingReset = null;
            return;
        }

        RenderStatus(state.Time);

        // Reaching the exit: bank the remaining clock, savor the moment, then the next world.
        if (_goalTouched && !_celebrating)
        {
            _celebrating = true;
            _celebrationTimer = ClearCelebrationSeconds;
            foreach (var player in _players.GetEntities())
            {
                var clock = player.Get<WorldClockComponent>();
                clock.Frozen = true;
                _bankedSeconds = clock.Remaining;
            }
            _status.Show($"WORLD CLEARED — {FormatClock(_bankedSeconds)} BANKED FOR THE NEXT WORLD", 3f);
            Logger.Info($"World cleared with {_bankedSeconds:0.0}s banked.");
        }
        _goalTouched = false;

        if (_celebrating)
        {
            _celebrationTimer -= state.Time;
            _pendingReset = null; // the celebration owns the transition
            if (_celebrationTimer <= 0)
            {
                _celebrating = false;
                _world.Publish(new RunReset(RunResetReason.Cleared)); // chest/enemy/drop systems re-deal
            }
            return;
        }

        if (_inputs.Reset.JustPressed()) _pendingReset ??= RunResetReason.Manual;

        if (_pendingReset is { } reason)
        {
            _pendingReset = null;
            var bonus = reason == RunResetReason.Cleared ? _bankedSeconds : 0f;
            DoReset(bonus, reason switch
            {
                RunResetReason.OutOfTime => "OUT OF TIME — NEW RUN",
                RunResetReason.Death => "YOU DIED — NEW RUN",
                RunResetReason.Manual => "RUN RESET",
                RunResetReason.Cleared => $"NEXT WORLD — +{FormatClock(bonus)} BONUS ON THE CLOCK",
                _ => "NEW RUN",
            });
        }
    }

    /// <summary>Everything resets each run (a Cleared reset carries the banked clock bonus).</summary>
    private void DoReset(float bonusSeconds, string statusLabel)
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
            health.Current = health.Max;

            var loadout = player.Get<PlayerLoadoutComponent>();
            loadout.Coins = 0;
            loadout.Carried.Clear();
            loadout.Recompute();

            var clock = player.Get<WorldClockComponent>();
            clock.Remaining = _t.CycleSeconds + bonusSeconds;
            clock.Cycle = 0;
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
        Logger.Info($"Run reset — player at {spawn}, clock {_t.CycleSeconds + bonusSeconds:0}s.");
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
