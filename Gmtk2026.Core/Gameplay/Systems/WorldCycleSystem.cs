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
/// <c>WorldClockSystem</c>) <b>a quarter of the enemies are sacrificed and the survivors harden by a
/// quarter</b>: their contact damage and their health (max AND current, so a wounded survivor comes
/// back whole) are multiplied by <see cref="PowerStep"/>, their tier steps, and the clock restarts.
///
/// <para>The chain ends when ONE enemy is left: the sacrifice is skipped, the clock is left resting at
/// zero, and the survivor stands at the run's peak power. Kill enemies yourself to reach that
/// state sooner and weaker — every kill is one fewer body to be hardened.</para>
///
/// <para>Also owns the top-right readout under the timer: the survivors' current multiplier. The live
/// enemy count used to share that line and now has its own row above it, with the skull
/// (<c>StatsHudSystem</c>) — it is the number a player watches, so it stopped being half of a label.</para>
/// </summary>
public sealed class WorldCycleSystem : ISystem<GameState>
{
    /// <summary>
    /// The sacrifice's share of the horde and the survivors' step — ONE promise rather than two dials.
    /// The Necromancer's countdown spell tells the player, in the intro and again on the Controls page
    /// (<c>Lore</c>), that a QUARTER of his army is sacrificed so the rest get a QUARTER stronger; moving
    /// either number alone makes the game lie on its own opening screen.
    ///
    /// <para>They live here and not in <c>PlayerTuning</c> because the cull share never had a field there,
    /// and a matched pair split across two files is a pair that drifts. <c>PlayerTuning.CyclePowerStep</c>
    /// held the old 2.2 step and is now retired, since nothing reads it.</para>
    /// </summary>
    private const float CullFraction = 0.25f;

    private const float PowerStep = 1.25f;

    /// <summary>The multiplier's line, in HUD pixels — under the countdown AND under the enemy-count row
    /// that now sits between them (<c>StatsHudSystem</c>).</summary>
    private const float ReadoutY = 116f;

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
        _readout.Set(new TransformComponent(new Vector2(1100, ReadoutY)));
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

    /// <summary>One cycle turn: sacrifice a quarter, harden the rest, restart the clock. With one enemy
    /// (or none) left there is nothing to take — the clock stays at zero and the run is at its peak.</summary>
    private void Advance()
    {
        if (_alive.Count <= 1)
        {
            AnnounceFinal();
            return;
        }

        // A quarter, FLOORED but never zero. The floor alone strands the entire tail: a quarter of three
        // is nobody, so from four bodies down the clock would go on cycling over a world that never thins
        // and the last-one-standing ending would never arrive. Taking at least one makes the count
        // strictly decrease at every rollover — the only thing that guarantees the chain terminates — and
        // costs nothing at the head of the run, where a quarter is already seventy-odd bodies. It can
        // never empty the world either: max(1, n/4) < n for every n > 1.
        var doomed = Math.Max(1, (int)(_alive.Count * CullFraction));
        // Deterministic-but-scattered pick: sort by a per-entity hash so the cull is not a
        // spatial slice of the arena (enumeration order tracks spawn order, hence position).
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

        var survivors = 0;
        var contact = 0f;
        for (var i = doomed; i < _alive.Count; i++)
        {
            var enemy = _alive[i];
            if (!enemy.IsAlive) continue;
            var brain = enemy.Get<EnemyComponent>();
            var health = enemy.Get<HealthComponent>();
            // Contact damage stays a WHOLE count of hearts through the whole chain (the life meter can
            // only draw whole hearts — PlayerTuning's class doc), so it is rounded OFF THE EXACT LADDER
            // instead of re-multiplied in place. At the old 2.2x step re-multiplying the rounded value was
            // harmless (1 → 2 → 4 → 9); at 1.25x it is fatal, because round(1 x 1.25) is 1 — a one-heart
            // touch would multiply into itself forever and "the army gets 25% stronger" would be a
            // permanent no-op on the one number the player actually feels. Anchoring on step^Tier lets the
            // fraction accumulate where it can (in the exponent) and rounds once, at the end:
            // 1 → 1 → 2 → 2 → 2 → 3 → 4 → 5 → 6 → 7 → 9 hearts over the first ten cycles.
            //
            // Dividing the ladder back out recovers the spawn value exactly rather than compounding a
            // second error: the stored damage is never more than half a heart off its ladder and the
            // ladder is >= 1, so the quotient can only round to the integer it was built from.
            var ladder = MathF.Pow(PowerStep, brain.Tier);
            var spawned = MathF.Max(1f, MathF.Round(brain.ContactDamage / ladder));
            brain.ContactDamage = MathF.Max(1f, MathF.Round(spawned * ladder * PowerStep));
            contact = brain.ContactDamage;
            brain.Tier++;
            health.Max *= PowerStep;
            health.Current = health.Max;   // a survivor comes back whole, not just tougher
            survivors++;
        }

        foreach (var clockEntity in _clocks.GetEntities())
        {
            var clock = clockEntity.Get<WorldClockComponent>();
            clock.Cycle++;
            clock.Multiplier *= PowerStep;
            clock.Remaining = _t.CycleSeconds;
            _status.Show($"CYCLE {clock.Cycle} — {survivors} SURVIVORS AT x{clock.Multiplier:0.0}");
            // Two decimals and the hardened touch: a quarter-step is small enough that the HUD's single
            // decimal cannot show every cycle moving, and the heart cost is the value the rounding above
            // is there to keep alive.
            Logger.Info($"Cycle {clock.Cycle}: sacrificed {doomed}, {survivors} survivors at " +
                        $"x{clock.Multiplier:0.00} ({contact:0} hearts a touch).");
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

        // Just the multiplier now, and without its label: the enemy COUNT moved to its own row under the
        // countdown, where it is a bare number beside an animated skull (StatsHudSystem), and the same rule
        // applies here — "x1.6" is already read as a multiplier, so the word POWER was a line of screen
        // spent saying what the x says.
        var text = $"x{multiplier:0.0}";
        ref var dynamic = ref _readout.Get<DynamicTextComponent>();
        dynamic.TextContent = text;
        dynamic.Color = _alive.Count <= 1 ? Palette.TimerUrgent : Palette.StatsText;

        // Right-aligned to the same margin the timer uses, below the enemy-count row.
        var width = _font.MeasureString(text).Width * dynamic.Scale;
        _readout.Get<TransformComponent>().Position = new Vector2(1280 - 36 - width, ReadoutY);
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
