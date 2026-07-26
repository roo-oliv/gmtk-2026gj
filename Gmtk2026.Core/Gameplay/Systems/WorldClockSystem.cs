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
    private readonly PlayerTuning _t;
    private readonly BitmapFont _font;
    private readonly Entity _timerText;
    private bool _expiredAnnounced;

    public bool IsEnabled { get; set; } = true;

    public WorldClockSystem(World world, GameInputs inputs, PauseGate pause, PlayerTuning tuning, BitmapFont font)
    {
        _world = world;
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

            if (!_pause.MenuOpen && !clock.Frozen && !clock.DebugPaused && clock.Remaining > 0)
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
        var text = ((int)MathF.Ceiling(total)).ToString(); // whole seconds, never minutes

        ref var dynamic = ref _timerText.Get<DynamicTextComponent>();
        dynamic.TextContent = text;
        var color = total <= _t.TimerUrgentBelow ? Palette.TimerUrgent : Palette.TimerCalm;
        if (_pause.MenuOpen || clock.DebugPaused) color *= 0.6f;
        dynamic.Color = color;

        var width = _font.MeasureString(text).Width * dynamic.Scale;
        _timerText.Get<TransformComponent>().Position = new Vector2(1280 - 36 - width, 22);
    }

    public void Dispose() => _players.Dispose();
}
