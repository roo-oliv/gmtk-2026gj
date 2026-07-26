using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// THE CYCLE — the game's whole loop. The world spawns full of tier-0 ("low level") enemies and a
/// 100-second countdown. Every time the countdown hits zero (<see cref="CycleAdvance"/> from
/// <c>WorldClockSystem</c>) <b>half the enemies die and the survivors harden</b>: their contact
/// damage and their health (max AND current, so a wounded survivor comes back whole) are
/// multiplied by <c>PlayerTuning.CyclePowerStep</c>, their tier steps, and the clock restarts.
///
/// <para>The chain ends when ONE enemy is left: the cull is skipped, the clock is left resting at
/// zero, and the survivor stands at the run's peak power. Kill enemies yourself to reach that
/// state sooner and weaker — every kill is one fewer body to be doubled.</para>
///
/// <para>Also owns the top-right readout under the timer: the live enemy count and the current
/// multiplier.</para>
/// </summary>
public sealed class WorldCycleSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly EntitySet _enemies;
    private readonly EntitySet _clocks;
    private readonly PlayerTuning _t;
    private readonly StatusLine _status;
    private readonly BitmapFont _font;
    private readonly Entity _readout;
    private readonly List<Entity> _alive = [];
    private readonly List<IDisposable> _subscriptions = [];
    private bool _pendingAdvance;
    private bool _finalAnnounced;

    public bool IsEnabled { get; set; } = true;

    public WorldCycleSystem(World world, PlayerTuning tuning, StatusLine status, BitmapFont font)
    {
        _world = world;
        _enemies = world.GetEntities().With<EnemyComponent>().With<HealthComponent>().AsSet();
        _clocks = world.GetEntities().With<WorldClockComponent>().AsSet();
        _t = tuning;
        _status = status;
        _font = font;
        _subscriptions.Add(world.Subscribe<CycleAdvance>((in CycleAdvance _) => _pendingAdvance = true));
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) =>
        {
            _pendingAdvance = false;
            _finalAnnounced = false;
        }));

        _readout = world.CreateEntity();
        _readout.Set(new EntityInfoComponent("CycleHud"));
        _readout.Set(new TransformComponent(new Vector2(1100, 74)));
        _readout.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = 0.95f,
            TextContent = "",
            Font = font,
            Color = Palette.StatsText,
            Scale = GameplayLayers.HudTextScale,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        _readout.Set<VisibleComponent>();
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        _alive.Clear();
        foreach (var enemy in _enemies.GetEntities()) _alive.Add(enemy);

        if (_pendingAdvance)
        {
            _pendingAdvance = false;
            Advance();
        }

        RenderReadout();
    }

    /// <summary>One cycle turn: cull half, harden the rest, restart the clock. With one enemy (or
    /// none) left there is nothing to halve — the clock stays at zero and the run is at its peak.</summary>
    private void Advance()
    {
        if (_alive.Count <= 1)
        {
            AnnounceFinal();
            return;
        }

        // Deterministic-but-scattered pick: sort by a per-entity hash so the cull is not a
        // spatial slice of the arena (enumeration order tracks spawn order, hence position).
        var doomed = _alive.Count / 2;                 // survivors = ceil(n/2), so the chain lands on 1
        _alive.Sort((a, b) => Hash(a).CompareTo(Hash(b)));
        for (var i = 0; i < doomed; i++)
        {
            if (!_alive[i].IsAlive) continue;
            // The cull leaves bodies like any other death — but it is not the player's kill, so no life
            // and no coins come out of it (EnemyDied.Rewards). The floor fills up with what the clock
            // took; killing things yourself is the only thing that pays.
            var brain = _alive[i].Get<EnemyComponent>();
            _world.Publish(new EnemyDied(brain.Kind, _alive[i].Get<TransformComponent>().Position,
                Vector2.Zero, Rewards: false));
            _alive[i].Dispose();
        }

        var step = MathF.Max(1f, _t.CyclePowerStep);
        var survivors = 0;
        for (var i = doomed; i < _alive.Count; i++)
        {
            var enemy = _alive[i];
            if (!enemy.IsAlive) continue;
            var brain = enemy.Get<EnemyComponent>();
            var health = enemy.Get<HealthComponent>();
            // Contact damage stays a WHOLE count of red fires through the whole chain (the life
            // meter can only draw whole fires — PlayerTuning's class doc), so the scale is rounded,
            // never accumulated fractionally: 1 → 2 → 4 → 9 points at the default 2.2x step.
            brain.ContactDamage = MathF.Max(1f, MathF.Round(brain.ContactDamage * step));
            brain.Tier++;
            health.Max *= step;
            health.Current = health.Max;   // a survivor comes back whole, not just tougher
            survivors++;
        }

        foreach (var clockEntity in _clocks.GetEntities())
        {
            var clock = clockEntity.Get<WorldClockComponent>();
            clock.Cycle++;
            clock.Multiplier *= step;
            clock.Remaining = _t.CycleSeconds;
            _status.Show($"CYCLE {clock.Cycle} — {survivors} SURVIVORS AT x{clock.Multiplier:0.0}");
            Logger.Info($"Cycle {clock.Cycle}: culled {doomed}, {survivors} survivors at x{clock.Multiplier:0.0}.");
            break;
        }
    }

    private void AnnounceFinal()
    {
        if (_finalAnnounced) return;
        _finalAnnounced = true;
        _status.Show(_alive.Count == 1 ? "LAST ONE STANDING" : "THE WORLD IS EMPTY", 4f);
        Logger.Info($"Cycle chain complete — {_alive.Count} enemy left; the clock rests at zero.");
    }

    /// <summary>Top-right, under the timer: the live enemy count and the survivors' multiplier.</summary>
    private void RenderReadout()
    {
        var multiplier = 1f;
        foreach (var clockEntity in _clocks.GetEntities())
        {
            multiplier = clockEntity.Get<WorldClockComponent>().Multiplier;
            break;
        }

        var text = $"ENEMIES {_alive.Count}   POWER x{multiplier:0.0}";
        ref var dynamic = ref _readout.Get<DynamicTextComponent>();
        dynamic.TextContent = text;
        dynamic.Color = _alive.Count <= 1 ? Palette.TimerUrgent : Palette.StatsText;

        // Right-aligned to the same margin the timer uses, on the line below it.
        var width = _font.MeasureString(text).Width * dynamic.Scale;
        _readout.Get<TransformComponent>().Position = new Vector2(1280 - 36 - width, 78);
    }

    private static int Hash(Entity e)
    {
        var h = e.GetHashCode() * 2654435761u;
        return (int)(h ^ (h >> 16));
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _enemies.Dispose();
        _clocks.Dispose();
    }
}
