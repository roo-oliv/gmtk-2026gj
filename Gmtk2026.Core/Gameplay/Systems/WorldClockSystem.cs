using System;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// THE countdown: ticks the cycle clock down and renders it as the big numeric timer in the HUD's
/// top-right corner (whole SECONDS — "100", "99", … — red when nearly out). Zero publishes
/// <see cref="CycleAdvance"/> ONCE, and <c>WorldCycleSystem</c> answers it by culling half the
/// enemies, hardening the survivors and restarting the clock; when only one enemy is left nothing
/// restarts it and the timer rests at zero. The clock holds while the inventory menu is open (the
/// strategic pause), during a celebration (<c>Frozen</c>), and under the T debug toggle. Runs
/// OUTSIDE the pause gate — the timer must keep rendering while the menu is up.
/// </summary>
public sealed class WorldClockSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly EntitySet _players;
    private readonly GameInputs _inputs;
    private readonly PauseGate _pause;
    private readonly TutorialGate _gate;
    private readonly PlayerTuning _t;
    private readonly BitmapFont _font;
    private readonly Entity _timerText;
    private bool _expiredAnnounced;

    public bool IsEnabled { get; set; } = true;

    public WorldClockSystem(World world, GameInputs inputs, PauseGate pause, PlayerTuning tuning,
        BitmapFont font, TutorialGate gate)
    {
        _gate = gate;
        _world = world;
        // A reset drops her back into the tutorial, so the run un-arms with it.
        world.Subscribe<Message.RunReset>((in Message.RunReset _) => _gate.Reset());
        _players = world.GetEntities().With<WorldClockComponent>().AsSet();
        _inputs = inputs;
        _pause = pause;
        _t = tuning;
        _font = font;

        _timerText = world.CreateEntity();
        _timerText.Set(new EntityInfoComponent("WorldClockHud"));
        _timerText.Set(new TransformComponent(new Vector2(1100, 28)));
        _timerText.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = 0.95f,
            TextContent = "",
            Font = font,
            Color = Palette.TimerCalm,
            Scale = GameplayLayers.HeadlineTextScale,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        _timerText.Set<VisibleComponent>();
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        foreach (var player in _players.GetEntities())
        {
            var clock = player.Get<WorldClockComponent>();

            if (_inputs.TimerToggle.JustPressed())
            {
                clock.DebugPaused = !clock.DebugPaused;
                Logger.Info($"World clock {(clock.DebugPaused ? "DEBUG-PAUSED" : "resumed")}.");
            }

            // The run is not on the clock until she has left the tutorial. Checked here rather than in a
            // system of its own because this is the system that both ticks the clock and draws it, so
            // "the run has not started" has exactly one place to be true.
            if (_gate.Holding && player.Has<TransformComponent>()
                && player.Get<TransformComponent>().Position.Y < _gate.ExitY - 4f)
            {
                _gate.Crossed = true;
                Logger.Info("[tutorial] player crossed the exit — the run is armed: clock running, " +
                            "enemies awake.");
            }

            if (!_gate.Holding && !_pause.MenuOpen && !clock.Frozen && !clock.DebugPaused && clock.Remaining > 0)
            {
                clock.Remaining -= state.Time;
                if (clock.Remaining <= 0)
                {
                    clock.Remaining = 0;
                    if (!_expiredAnnounced)
                    {
                        _expiredAnnounced = true;
                        _world.Publish(new CycleAdvance());
                    }
                }
            }
            if (clock.Remaining > 0) _expiredAnnounced = false;

            RenderTimer(clock);
            return; // one player
        }
    }

    private void RenderTimer(WorldClockComponent clock)
    {
        var total = Math.Max(0, clock.Remaining);
        // ONE DECIMAL, never minutes. Whole seconds are a number that holds still for 59 of every 60
        // frames — the tenths digit is what makes the biggest thing on screen visibly RUNNING, which is
        // the entire job of a countdown. Still CEILING, at tenth granularity now, for the reason the
        // whole-second version was: the display must not read 0.0 while the cycle has time left on it.
        // The separator is the current culture's, exactly like the multiplier readout beside it.
        var text = (MathF.Ceiling(total * 10f) / 10f).ToString("0.0");

        ref var dynamic = ref _timerText.Get<DynamicTextComponent>();
        if (_gate.Holding)
        {
            // No clock on screen inside the tutorial: a countdown she cannot act on yet is pressure with
            // nothing to spend it on.
            dynamic.Color = Color.Transparent;
            return;
        }
        dynamic.TextContent = text;
        var color = total <= _t.TimerUrgentBelow ? Palette.TimerUrgent : Palette.TimerCalm;
        if (_pause.MenuOpen || clock.DebugPaused) color *= 0.6f;
        dynamic.Color = color;

        var width = _font.MeasureString(text).Width * dynamic.Scale;
        _timerText.Get<TransformComponent>().Position = new Vector2(1280 - 36 - width, 22);
    }

    public void Dispose() => _players.Dispose();
}
