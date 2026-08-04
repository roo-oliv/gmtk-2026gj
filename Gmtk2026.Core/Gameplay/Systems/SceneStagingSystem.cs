#nullable enable
using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Platform;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The named scenes <see cref="SceneStagingSystem"/> can put the game into. <see cref="None"/> is the
/// only value a shipped run can ever have, because the variable that selects the others is unset.
/// </summary>
public enum StageScene
{
    /// <summary>Not staging. The pipeline does not even contain the system — see <c>GameplayScreen</c>.</summary>
    None,

    /// <summary>Her, beside the Necromancer, with a spell build and a room full of hardened bodies.</summary>
    Boss,

    /// <summary>Her, beside a diamond chest, with a wallet that covers it.</summary>
    Chest,

    /// <summary>Every item in the game carried, inventory page open.</summary>
    Inventory,

    /// <summary>A generous build dropped into an otherwise normal run — for feeling item stacking out.</summary>
    Loaded,
}

/// <summary>
/// The scene-staging <b>switch</b>: reads <see cref="EnvironmentVariable"/> and names what it found.
///
/// <para>Kept apart from the system so <c>GameplayScreen</c> can ask "is staging on?" BEFORE deciding
/// whether to build the system at all. That is the whole safety property: with the variable unset the
/// harness is absent from the pipeline rather than registered-and-inert, so an unstaged run cannot be
/// changed by it — the same rule <c>ScreenshotCaptureSystem</c> is registered under.</para>
/// </summary>
public static class SceneStage
{
    /// <summary>Set this to one of <see cref="Names"/> to stage. Unset (the shipped case) is off.</summary>
    public const string EnvironmentVariable = "MONODREAMS_SCENE_STAGE";

    /// <summary>The accepted values, for the error message a typo earns.</summary>
    public const string Names = "boss, chest, inventory, loaded";

    /// <summary>
    /// Which scene the environment asks for. An unrecognised name is an ERROR and stages NOTHING — a
    /// silent fallback to normal play is the one behaviour that would waste an afternoon, because a
    /// mistyped scene looks exactly like a broken harness.
    /// </summary>
    public static StageScene Requested()
    {
        var raw = PlatformServices.Current.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(raw)) return StageScene.None;

        switch (raw.Trim().ToLowerInvariant())
        {
            case "0":
            case "off":
            case "none": return StageScene.None;
            case "boss": return StageScene.Boss;
            case "chest": return StageScene.Chest;
            case "inventory": return StageScene.Inventory;
            case "loaded": return StageScene.Loaded;
            default:
                Logger.Error($"{EnvironmentVariable}='{raw}' is not a staged scene — nothing was staged. " +
                             $"Valid scenes: {Names}.");
                return StageScene.None;
        }
    }

    /// <summary>One line for the log, so a capture's own log says which scene produced it.</summary>
    public static string Describe(StageScene scene) => scene switch
    {
        StageScene.Boss => "boss — spell build, hardened bodies, the Necromancer padded to survive filming",
        StageScene.Chest => "chest — a diamond chest within reach and the coins for it",
        StageScene.Inventory => "inventory — the whole item table carried, page open",
        StageScene.Loaded => "loaded — a generous build in otherwise normal play",
        _ => "none",
    };
}

/// <summary>
/// The <b>scene-staging harness</b>: a dev tool that drops the running game into one of a few
/// hand-picked situations (<see cref="StageScene"/>) so a promo GIF, a screenshot or a feel test does
/// not begin with twenty minutes of play. Off by default and selected only by
/// <see cref="SceneStage.EnvironmentVariable"/>.
///
/// <para><b>Why it lives in the GAME and not in <c>MonoDreams/debug/</c>.</b> Every single thing it
/// touches is game content — the item table, the loadout, chest tiers, the Necromancer, the tutorial
/// gate. The engine is not allowed to know any of those types (CORE_TENETS: the engine must not
/// reference a game message, which is why <c>CountdownSpellSystem</c> exists as an adapter at all), so
/// an engine-level version of this could only be a pile of callbacks handed in from here. It is a
/// game system that happens to be for developers.</para>
///
/// <para><b>It stages ONCE, a few frames in, and never again.</b> Everything it needs must already
/// exist: the world is generated during <c>Load</c>, but the boss is published a frame later (see
/// <c>WorldGenSystem.PublishTutorialProps</c>), enemies are created on <c>EnemySpawnSystem</c>'s first
/// update, and chest tiers are dealt on <c>ChestSystem</c>'s. Staging before any of that either
/// crashes on a missing boss or is silently swept by the run reset those systems are waiting for.</para>
///
/// <para><b>Everything is granted through REAL items</b> (<see cref="Items"/>), never by writing
/// <c>HealthComponent.Max</c> or <c>PlayerLoadoutComponent.FlameCapacity</c> directly:
/// <c>PlayerStatsSystem</c> reconciles both pools from the loadout EVERY FRAME, so a poked maximum is
/// overwritten before it is ever drawn. The same rule makes the orbiting fires and the seekers appear
/// on their own — <c>SpellSystem</c> reconciles them from the item counts.</para>
///
/// <para><b>The traps this harness exists to remember</b>, each of which cost an afternoon before it
/// did:</para>
/// <list type="bullet">
///   <item><b>The countdown spell hijacks the camera.</b> Arming the tutorial gate is an EDGE
///   <c>CountdownSpellSystem</c> watches, and it answers by freezing the world and flying the camera
///   across it to the Necromancer. Anything staged is therefore filmed from the wrong end of the
///   level unless the ceremony is suppressed — which is what <c>suppressWhileStaged</c> is for.</item>
///   <item><b>The gate must be armed.</b> With <c>TutorialGate.Holding</c> true,
///   <c>EnemyBehaviorSystem</c> returns immediately (nothing moves) and <c>WorldClockSystem</c> draws
///   no clock. A staged fight would be a still life with no HUD.</item>
///   <item><b>Positions must be PROBED, not guessed.</b> The world is generated, so "beside the boss"
///   is not a coordinate — it is wherever his floor happens to keep going. <see cref="FlatSpan"/>
///   walks the tile grid outward from a reference column and only stands things on cells that are
///   genuinely standable, or the player is dropped down a shaft and the enemies hang in mid-air.</item>
///   <item><b>The player must stay inside <c>NecromancerSystem.RangeToSee</c></b> (260px). Cross it
///   and <c>BossState.InRange</c> goes false: his lifebar disappears, his flame patterns stop and the
///   battle music cuts. On camera that reads as a broken boss rather than as a distance check, so the
///   standoff is clamped well inside it.</item>
/// </list>
///
/// <para><b>A staged run is not a normal run</b>, and nothing pretends otherwise: press R and the
/// reset wipes the loadout back to a real start. Staging happens at boot, once.</para>
/// </summary>
public sealed class SceneStagingSystem : ISystem<GameState>
{
    // ── Timing ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Updates to wait before staging. Two would do (the boss lands on frame 1, enemies and
    /// chest tiers on frame 1's own updates); three is the cheapest possible margin on an ordering
    /// that is not this system's to guarantee.</summary>
    private const int SettleFrames = 3;

    // ── Geometry ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The terrain cell, matching <c>GameplayLayers.CreateTileGrid</c>'s 8px paint grid — the
    /// step <see cref="FlatSpan"/> walks in.</summary>
    private const float Cell = 8f;

    /// <summary>Cells of open air a standable column needs above its surface. Three (24px) clears the
    /// player's 18px body with room for the jump crouch, so a "runway" is somewhere she can actually
    /// stand rather than merely fit.</summary>
    private const int ClearCells = 3;

    /// <summary>How far either way <see cref="FlatSpan"/> will follow a floor. Past this the span is
    /// bigger than anything staging wants to spread across.</summary>
    private const float SpanReach = 360f;

    /// <summary>Where she is put relative to the Necromancer: far enough to see his patterns leave him,
    /// comfortably inside <c>NecromancerSystem.RangeToSee</c> (260px).</summary>
    private const float BossStandoff = 132f;

    /// <summary>The hard ceiling on that standoff after the floor has been clamped to. Still 60px
    /// inside the range check, because the camera leads her and she will walk while filming.</summary>
    private const float BossStandoffMax = 200f;

    /// <summary>Where she is put relative to a chest: inside <c>PlayerTuning.InteractRadius</c> (70px)
    /// with room for the balloon to sit over the chest rather than over her.</summary>
    private const float ChestStandoff = 30f;

    // ── Dials ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What the Necromancer's health is multiplied by so a spell build cannot delete him in
    /// six seconds. 60hp base against the staged build's ~10 dps is a five-second fight; x8 is about
    /// forty-five seconds, which is a take.</summary>
    private const float BossHealthMultiplier = 8f;

    /// <summary>Countdown cycles the staged bodies are pretended to have survived — the tier drives
    /// their tint too, so they READ as hardened as well as being it.</summary>
    private const int HardenedTier = 3;

    /// <summary>Per-cycle hardening. Mirrors <c>WorldCycleSystem.PowerStep</c>, which is private to it;
    /// duplicated rather than exposed because this is a dev harness and must not widen a gameplay
    /// system's surface. If that number moves, move this one.</summary>
    private const float EnemyPowerStep = 1.25f;

    /// <summary>Bodies brought onto the runway. Enough to look like a fight, few enough that they all
    /// fit on one floor.</summary>
    private const int StagedEnemies = 8;

    /// <summary>Blue flames laid on the ground, and the coins scattered with them.</summary>
    private const int StagedFlames = 5;
    private const int StagedCoins = 22;

    /// <summary>Flame slots deliberately left EMPTY on the staged row. Two red slots means the row shows
    /// off its extra width, healing is demonstrable on camera, and the flames on the floor can still be
    /// picked up (<c>LifeFireSystem</c> refuses at a full stock, and a floor of uncollectable pickups
    /// looks like a bug).</summary>
    private const int FlameSlotsLeftEmpty = 2;

    private const int ChestWalletMargin = 15;
    private const int StagedCoinsInWallet = 120;
    private const int InventoryCoinsInWallet = 275;

    // ── Recipes ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The boss build: hearts and flame slots (so both HUD rows are visibly wider than a real run's),
    /// the two attack spells stacked until they are the thing on screen, and enough sword to make the
    /// fight look winnable.
    /// </summary>
    private static readonly (string Name, int Copies)[] BossBuild =
    [
        ("Iron Resolve", 2),        // +1 max heart each
        ("Second Heart", 1),        // +2 max hearts        → 9 hearts
        ("Frayed Knot", 2),         // +1 flame slot each
        ("Tin Reliquary", 1),       // +2 flame slots
        ("Hollow Lantern", 1),      // +25% flame slots     → 12 slots
        ("Cinder Halo", 2),         // +1 orbiting fire each
        ("Wheel of Ash", 1),        // +2 orbiting fires    → a ring of 4
        ("Hunting Spark", 2),       // +1 seeker each
        ("Wisp Quiver", 1),         // +2 seekers           → volleys of 4
        ("Emberglass Focus", 2),    // spell damage, which is what those two scale on
        ("Gravemaker", 2),          // sword damage
        ("Storm Core", 1),          // attack speed
        ("Glass Eye", 2),           // crit chance
        ("Warden's Chain", 1),      // heal speed
    ];

    /// <summary>The feel-test build: broad rather than deep, so stacking can be felt on every stat at
    /// once instead of on the two the boss scene wants filmed.</summary>
    private static readonly (string Name, int Copies)[] LoadedBuild =
    [
        ("Rusty Syringe", 3),
        ("Old Buckle", 3),
        ("Pebble Charm", 2),
        ("Crowbar Shard", 3),
        ("Bent Spur", 2),
        ("Tallow Wick", 2),
        ("Witch's Thimble", 2),
        ("Iron Resolve", 2),
        ("Honed Talon", 2),
        ("Keen Shard", 2),
        ("Bristle Hook", 1),
        ("Traveler's Band", 1),
        ("Quickstep Boot", 1),
        ("Tin Reliquary", 1),
        ("Hunting Spark", 1),
        ("Glass Eye", 1),
        ("Gravemaker", 1),
        ("Storm Core", 1),
        ("Cinder Halo", 2),
        ("Riven Edge", 1),
        ("Coinpurse Rune", 1),
        ("Worldsplitter", 1),
        ("Sunfang", 1),
        ("Heart of the Deep", 1),
        ("Godsplitter", 1),
        ("Ashen Covenant", 1),
    ];

    // ── Wiring ───────────────────────────────────────────────────────────────────────────────────

    private readonly World _world;
    private readonly PlayerTuning _t;
    private readonly TutorialGate _gate;
    private readonly BossState _boss;
    private readonly PauseGate _pause;
    private readonly StatusLine _status;
    private readonly StageScene _scene;
    private readonly IReadOnlyList<ISystem<GameState>> _suppress;

    private readonly EntitySet _players;
    private readonly EntitySet _enemies;
    private readonly EntitySet _chestSpots;
    private readonly EntitySet _cameras;
    private readonly TerrainProbe _probe;

    private int _frames;
    private bool _staged;
    private bool _finished;

    /// <summary>Flame slots to leave empty once the row's width is known, or null when the scene is done
    /// with this system. See <see cref="FillPools"/> for why the pools cannot be filled on the frame the
    /// items arrive.</summary>
    private int? _flameSlotsToLeaveEmpty;

    /// <summary>Whether the inventory page is raised once the pools have settled — it cannot be raised
    /// before, because an open menu freezes the systems that settle them.</summary>
    private bool _openMenuAfterFill;

    public bool IsEnabled { get; set; } = true;

    /// <param name="suppressWhileStaged">Systems switched OFF the moment a scene is staged. In practice
    /// this is <c>CountdownSpellSystem</c>: arming the run is an edge it answers by freezing the world
    /// and flying the camera to the Necromancer, which is the single most disruptive thing that can
    /// happen to a take. Passed in rather than referenced so this harness owns no gameplay system.</param>
    public SceneStagingSystem(World world, PlayerTuning tuning, TutorialGate gate, BossState boss,
        PauseGate pause, StatusLine status, StageScene scene,
        IReadOnlyList<ISystem<GameState>>? suppressWhileStaged = null)
    {
        _world = world;
        _t = tuning;
        _gate = gate;
        _boss = boss;
        _pause = pause;
        _status = status;
        _scene = scene;
        _suppress = suppressWhileStaged ?? [];

        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<HealthComponent>()
            .With<TransformComponent>()
            .AsSet();
        _enemies = world.GetEntities().With<EnemyComponent>().With<TransformComponent>().AsSet();
        _chestSpots = world.GetEntities().With<ChestSpawnComponent>().With<TransformComponent>().AsSet();
        _cameras = world.GetEntities().With<CameraComponent>().With<TransformComponent>().AsSet();
        _probe = new TerrainProbe(world);

        Logger.Info($"[stage] scene staging ARMED: {SceneStage.Describe(scene)}. " +
                    $"This is a dev harness ({SceneStage.EnvironmentVariable}); a run without that " +
                    "variable never builds it.");
    }

    public void Update(GameState state)
    {
        if (!IsEnabled || _finished) return;
        if (_scene == StageScene.None) { _finished = true; return; }

        if (!_staged)
        {
            if (++_frames < SettleFrames) return;
            _staged = true;
            try
            {
                Stage();
            }
            catch (Exception ex)
            {
                // A harness must never take the game down: a staged scene that failed leaves a normal
                // run, and the log says what broke.
                Logger.Error($"[stage] staging '{_scene}' failed: {ex}");
                _finished = true;
            }
            return;   // the pools are filled NEXT frame — see FillPools
        }

        try
        {
            FillPools();
        }
        catch (Exception ex)
        {
            Logger.Error($"[stage] filling the staged pools failed: {ex}");
        }
        _finished = true;
    }

    /// <summary>
    /// Fills the hearts and the flame row, ONE FRAME after the items that widened them landed.
    ///
    /// <para><b>This cannot be done in <see cref="Stage"/>, and getting it wrong is invisible until you
    /// look at the HUD.</b> Both pools are DERIVED: <c>HealthComponent.Max</c> and
    /// <c>PlayerLoadoutComponent.FlameCapacity</c> are reconciled from the loadout by
    /// <c>PlayerStatsSystem</c>, which runs at the TOP of the gameplay group while this system runs after
    /// it — so on the frame the items are granted both still hold a run's opening values. Filling then
    /// gives 5 hearts of a pool that is about to become 9, and 3 flames of a row that is about to become
    /// 12: the build is correct, the meters look like a fresh run, and nothing anywhere is wrong enough
    /// to log. Waiting a frame costs nothing and the numbers are simply right.</para>
    /// </summary>
    private void FillPools()
    {
        if (_flameSlotsToLeaveEmpty is not { } leaveEmpty) return;
        if (FindPlayer() is not { } player) return;

        var health = player.Get<HealthComponent>();
        var loadout = player.Get<PlayerLoadoutComponent>();
        health.Current = health.Max;
        loadout.Flames = Math.Max(0, loadout.FlameCapacity - leaveEmpty);

        Logger.Info($"[stage] pools filled against the DERIVED maxima: {health.Current:0}/{health.Max:0} " +
                    $"hearts, {loadout.Flames}/{loadout.FlameCapacity} flames " +
                    $"({leaveEmpty} slot(s) left empty on purpose).");

        if (!_openMenuAfterFill) return;
        _pause.Tab = MenuTab.Inventory;
        _pause.MenuOpen = true;
        Logger.Info("[stage] inventory page raised. Esc closes it and the staged run plays on.");
    }

    private void Stage()
    {
        if (FindPlayer() is not { } player)
        {
            Logger.Error("[stage] no player entity — nothing staged.");
            return;
        }

        switch (_scene)
        {
            case StageScene.Boss: StageBoss(player); break;
            case StageScene.Chest: StageChest(player); break;
            case StageScene.Inventory: StageInventory(player); break;
            case StageScene.Loaded: StageLoaded(player); break;
        }
    }

    // ── The scenes ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Her beside the Necromancer with a spell build, a padded boss, hardened bodies around her, and
    /// coins and loose flames on the floor.
    /// </summary>
    private void StageBoss(Entity player)
    {
        if (!_boss.Boss.IsAlive || !_boss.Boss.Has<NecromancerComponent>())
        {
            Logger.Error("[stage] the world has no living Necromancer — 'boss' cannot be staged. " +
                         "(An authored scene via MONODREAMS_SCENE has none; use a generated world.)");
            return;
        }

        var bossPosition = _boss.Boss.Get<TransformComponent>().Position;
        // His transform is his collider CENTRE, so his floor is half a collider below it — the same
        // arithmetic WorldGenSystem used to place him on the marker's surface.
        var surfaceY = bossPosition.Y + NecromancerSprites.ColliderHalfHeight;

        FlatSpan(bossPosition.X, surfaceY, out var left, out var right);
        var standX = PickStandoff(bossPosition.X, left, right, BossStandoff, BossStandoffMax);
        var standing = Standing(standX, surfaceY);

        Teleport(player, standing);
        SnapCamera(standing);

        var loadout = player.Get<PlayerLoadoutComponent>();
        GrantBuild(loadout, BossBuild);
        loadout.Coins = StagedCoinsInWallet;
        _flameSlotsToLeaveEmpty = FlameSlotsLeftEmpty;   // filled next frame — see FillPools

        PadBoss();
        var moved = HardenAndGather(standing, surfaceY, left, right);
        Scatter(standing, surfaceY, left, right);

        Arm("boss");
        // A moment of grace so the take does not open on a contact hit from a body placed a few dozen
        // pixels away.
        player.Get<PlayerStateComponent>().InvulnTimer = MathF.Max(1.2f, _t.ResetInvulnSeconds);

        _status.Show("STAGED: BOSS");
        Logger.Info($"[stage] boss staged — she is at {standing} ({Vector2.Distance(standing, bossPosition):0}px " +
                    $"from him, RangeToSee is {NecromancerSystem.RangeToSee:0}), floor spans " +
                    $"{left:0}..{right:0}, {moved} bodies hardened to tier {HardenedTier}, " +
                    $"{loadout.Carried.Count} items (+{loadout.BonusHearts} hearts x{loadout.HeartMultiplier:0.00}, " +
                    $"+{loadout.BonusFlames} flame slots x{loadout.FlameMultiplier:0.00}, " +
                    $"{loadout.OrbitFires} orbiting fires, {loadout.Seekers} seekers).");
    }

    /// <summary>Her next to a diamond chest with the coins for it.</summary>
    private void StageChest(Entity player)
    {
        var position = player.Get<TransformComponent>().Position;
        var chest = FindChest(position, 'H');
        if (!chest.IsAlive)
        {
            Logger.Error("[stage] no unopened chest in the world — 'chest' cannot be staged.");
            return;
        }

        var data = chest.Get<ChestComponent>();
        var chestPosition = chest.Get<TransformComponent>().Position;
        // A chest marker's transform sits ChestSprites.BaseOffset above the surface it stands on.
        var surfaceY = chestPosition.Y + ChestSprites.BaseOffset;

        FlatSpan(chestPosition.X, surfaceY, out var left, out var right);
        var standX = PickStandoff(chestPosition.X, left, right, ChestStandoff, _t.InteractRadius - 8f);
        var standing = Standing(standX, surfaceY);

        Teleport(player, standing);
        SnapCamera(standing);

        var loadout = player.Get<PlayerLoadoutComponent>();
        loadout.Coins = data.Cost + ChestWalletMargin;
        _flameSlotsToLeaveEmpty = FlameSlotsLeftEmpty;

        Arm("chest");

        _status.Show("STAGED: CHEST — PRESS E");
        Logger.Info($"[stage] chest staged — tier {data.Tier} costing {data.Cost} at {chestPosition}; " +
                    $"she is at {standing} ({Vector2.Distance(standing, chestPosition + new Vector2(0, ChestSprites.BaseOffset)):0}px " +
                    $"from its base, InteractRadius is {_t.InteractRadius:0}) with {loadout.Coins} coins.");
    }

    /// <summary>Every item in the game carried, with the page already open over it.</summary>
    private void StageInventory(Entity player)
    {
        var loadout = player.Get<PlayerLoadoutComponent>();
        loadout.Carried.Clear();

        // The whole table, plus a second copy of every third item so the grid shows stacks as well as
        // variety — a page of x1s does not exercise the thing that makes the grid worth having.
        //
        // POOL items are never duplicated, and that is not tidiness. Hearts and flame slots stack
        // multiplicatively at the top of the table (Crown of Embers x1.6 over Heart of the Deep x1.3),
        // so one extra copy of each took the row to 48 HEARTS — a strip 1728px wide across a 1280px
        // screen. One copy of everything is already 17 hearts and 16 flame slots, which is as wide as
        // both rows can be drawn.
        var all = Items.All;
        var stacked = 0;
        for (var i = 0; i < all.Count; i++)
        {
            loadout.Carried.Add(all[i]);
            if (i % 3 != 0 || IsPoolStat(all[i].Stat)) continue;
            loadout.Carried.Add(all[i]);
            stacked++;
        }
        loadout.Recompute();
        loadout.Coins = InventoryCoinsInWallet;
        _flameSlotsToLeaveEmpty = 0;

        Arm("inventory");
        // The panel goes up AFTER the pools are filled, not now. An open menu freezes the whole
        // "logic.game" group — <c>PlayerStatsSystem</c> included — so opening it here would stop the very
        // reconciliation the next frame is waiting for and the page would report a fresh run's pools
        // beside a full item table.
        _openMenuAfterFill = true;

        Logger.Info($"[stage] inventory staged — {loadout.Carried.Count} items over {all.Count} distinct " +
                    $"({stacked} stacked). The page opens once the pools settle; Esc closes it.");
    }

    /// <summary>A generous build and nothing else: normal play, stacked.</summary>
    private void StageLoaded(Entity player)
    {
        var loadout = player.Get<PlayerLoadoutComponent>();
        GrantBuild(loadout, LoadedBuild);
        loadout.Coins = StagedCoinsInWallet;
        _flameSlotsToLeaveEmpty = 0;

        // Deliberately NOT armed and NOT suppressed: this scene is "normal play with a build", so she
        // still walks out of the tutorial herself and the countdown spell still gets its cut.
        _status.Show("STAGED: LOADED");
        Logger.Info($"[stage] loaded staged — {loadout.Carried.Count} items, " +
                    $"dmg x{loadout.DamageMultiplier:0.00}, atk x{loadout.AttackSpeedMultiplier:0.00}, " +
                    $"move x{loadout.MoveSpeedMultiplier:0.00}, +{loadout.BonusHearts} hearts " +
                    $"x{loadout.HeartMultiplier:0.00}, +{loadout.BonusFlames} flame slots, " +
                    $"{loadout.OrbitFires} orbiting fires, {loadout.Seekers} seekers. " +
                    "The tutorial is NOT skipped — walk out as usual.");
    }

    // ── Arming ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Starts the run without walking out of the tutorial, and stops the ceremony that answers it.
    ///
    /// <para>Both halves are load-bearing. Without the gate, <c>EnemyBehaviorSystem</c> returns on
    /// <c>TutorialGate.Holding</c> and the clock draws nothing — a staged fight would be a still life
    /// with no HUD. With the gate but without the suppression, <c>CountdownSpellSystem</c> sees the
    /// crossing edge on its very next update and freezes the world to fly the camera to the
    /// Necromancer, so the take opens somewhere else entirely.</para>
    /// </summary>
    private void Arm(string scene)
    {
        _gate.Crossed = true;

        var suppressed = 0;
        foreach (var system in _suppress)
        {
            if (system == null) continue;
            system.IsEnabled = false;
            suppressed++;
        }
        Logger.Info($"[stage] {scene}: run armed (tutorial gate crossed — clock running, enemies awake) " +
                    $"and {suppressed} ceremony system(s) suppressed so the camera stays on her.");
    }

    // ── Items ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Adds a recipe's items to the loadout and recomputes once.
    ///
    /// <para><c>PlayerStatsSystem</c> then GRANTS the max-heart gain and widens the flame row on its
    /// next update, which is exactly why nothing here touches <c>HealthComponent.Max</c>: it is
    /// reconciled from the loadout every frame, so a direct write is overwritten before it is drawn.</para>
    /// </summary>
    private static void GrantBuild(PlayerLoadoutComponent loadout, (string Name, int Copies)[] recipe)
    {
        loadout.Carried.Clear();
        foreach (var (name, copies) in recipe)
        {
            var found = false;
            foreach (var item in Items.All)
            {
                if (item.Name != name) continue;
                for (var i = 0; i < copies; i++) loadout.Carried.Add(item);
                found = true;
                break;
            }
            if (!found)
                Logger.Error($"[stage] the recipe names '{name}', which is not in the item table — " +
                             "an item was renamed and this recipe was not. Skipped.");
        }
        loadout.Recompute();
    }

    /// <summary>Whether a stat widens one of the two ICON ROWS. Those are the only stats a staging recipe
    /// has to be careful with: every other one is a number in a tooltip, and no amount of it can overflow
    /// the screen.</summary>
    private static bool IsPoolStat(ItemStat stat) => stat
        is ItemStat.MaxHearts or ItemStat.HeartsMult or ItemStat.MaxFlames or ItemStat.FlamesMult;

    // ── The Necromancer ──────────────────────────────────────────────────────────────────────────

    /// <summary>Pads his pool so a stacked spell build cannot end the fight before the capture has
    /// warmed up. Both numbers move together, or the lifebar opens part-full.</summary>
    private void PadBoss()
    {
        var brain = _boss.Boss.Get<NecromancerComponent>();
        brain.MaxHealth *= BossHealthMultiplier;
        brain.Health = brain.MaxHealth;
        Logger.Info($"[stage] Necromancer padded to {brain.MaxHealth:0} hp (x{BossHealthMultiplier:0} of " +
                    $"the {NecromancerSystem.BaseHealth:0} base) so the fight outlives the take.");
    }

    // ── Enemies ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Brings the nearest bodies onto the staged floor and hardens them the way the countdown would.
    ///
    /// <para>Relocation matters as much as hardening: enemies past
    /// <c>PlayerTuning.EnemyActivationRadius</c> are asleep with their colliders disabled, so a staged
    /// fight assembled out of whatever happened to be nearby is usually a fight with nothing in it.
    /// <c>Home</c> moves with the body, or a skeleton immediately walks back to a patrol post three
    /// rooms away.</para>
    /// </summary>
    private int HardenAndGather(Vector2 standing, float surfaceY, float left, float right)
    {
        var ladder = MathF.Pow(EnemyPowerStep, HardenedTier);
        var nearest = Nearest(standing, StagedEnemies);

        var moved = 0;
        for (var i = 0; i < nearest.Count; i++)
        {
            var enemy = nearest[i];
            var brain = enemy.Get<EnemyComponent>();
            var health = enemy.Get<HealthComponent>();

            // Alternate sides, stepping outward: ±96, ±136, ±176, … so a crowd reads as a crowd rather
            // than as a column, and the pair nearest her is not on the same side. Deliberately outside a
            // skull's homing pounce, so a take opens on a fight starting rather than on a hit landing.
            var side = i % 2 == 0 ? 1f : -1f;
            var offset = 96f + i / 2 * 40f;
            var x = MathHelper.Clamp(standing.X + side * offset, left + Cell, right - Cell);

            // Walkers stand their body box on the surface; fliers hang in the air above it, exactly as
            // WorldGenSystem places the two kinds off a marker.
            var y = brain.Kind == EnemyKind.Skull
                ? surfaceY - 44f
                : surfaceY - EnemySprites.Collider.Y / 2f;

            var position = new Vector2(x, y);
            var transform = enemy.Get<TransformComponent>();
            transform.Position = position;
            transform.CommitPosition();   // or the next swept test sweeps the whole teleport line
            brain.Home = position;
            brain.Dir = side > 0 ? -1 : 1; // facing her
            brain.State = EnemyState.Idle;
            brain.StateTimer = 0f;

            // Hardened the way a survivor of HardenedTier countdowns is: the tint comes free, since
            // EnemyBehaviorSystem paints Palette.EnemyTier(Tier) every frame.
            brain.Tier = HardenedTier;
            brain.ContactDamage = MathF.Max(1f, MathF.Round(brain.ContactDamage * ladder));
            health.Max *= ladder;
            health.Current = health.Max;
            moved++;
        }
        return moved;
    }

    /// <summary>The <paramref name="count"/> live enemies closest to <paramref name="to"/>. A plain
    /// insertion pass: the world holds a few hundred bodies and this runs once.</summary>
    private List<Entity> Nearest(Vector2 to, int count)
    {
        var picked = new List<Entity>(count);
        var distances = new List<float>(count);

        foreach (var enemy in _enemies.GetEntities())
        {
            var d = Vector2.DistanceSquared(to, enemy.Get<TransformComponent>().Position);
            var at = distances.Count;
            for (var i = 0; i < distances.Count; i++)
                if (d < distances[i]) { at = i; break; }
            if (at >= count) continue;
            picked.Insert(at, enemy);
            distances.Insert(at, d);
            if (picked.Count <= count) continue;
            picked.RemoveAt(count);
            distances.RemoveAt(count);
        }
        return picked;
    }

    // ── Litter ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Coins and loose blue flames across the staged floor.
    ///
    /// <para>Both go through the messages the GAME uses, so they are the real things rather than
    /// look-alikes: <c>EnemyStruck</c> is how a connecting blow shakes coins loose (and applies the
    /// loadout's coin multiplier and the arc), and <c>TutorialFlameRequest</c> is how the tutorial room
    /// lays out a flame that has not been shed by anything. Two consequences worth knowing: the coin
    /// publishes each sound one hit through <c>SoundEffectsSystem</c>, and the flames are placed clear of
    /// her because <c>LifeFireSystem</c> collects anything inside
    /// <c>PlayerTuning.LifeFirePickupRadius</c> on the frame it appears.</para>
    /// </summary>
    private void Scatter(Vector2 standing, float surfaceY, float left, float right)
    {
        var span = MathF.Max(Cell * 2f, right - left);
        var reach = MathF.Min(span / 2f - Cell, 150f);

        // Coins in two handfuls thrown opposite ways, so they arc apart and land as two piles.
        for (var i = 0; i < 2; i++)
        {
            var direction = i == 0 ? Vector2.UnitX : -Vector2.UnitX;
            var x = MathHelper.Clamp(standing.X + direction.X * reach * 0.5f, left + Cell, right - Cell);
            _world.Publish(new EnemyStruck(new Vector2(x, surfaceY - 24f), direction, StagedCoins / 2));
        }

        // Flames well clear of her pickup radius, alternating sides.
        for (var i = 0; i < StagedFlames; i++)
        {
            var side = i % 2 == 0 ? 1f : -1f;
            var offset = _t.LifeFirePickupRadius + 24f + i / 2 * 34f;
            var x = MathHelper.Clamp(standing.X + side * offset, left + Cell, right - Cell);
            _world.Publish(new TutorialFlameRequest(new Vector2(x, surfaceY - 10f)));
        }

        Logger.Info($"[stage] litter: {StagedCoins} coins and {StagedFlames} flames across " +
                    $"{left:0}..{right:0} at surface {surfaceY:0}.");
    }

    // ── Probing ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// How far a floor at <paramref name="surfaceY"/> keeps going either side of
    /// <paramref name="centreX"/>, walked one cell at a time through the tile grid.
    ///
    /// <para>This is the answer to "a naive position drops the player off a ledge". A generated world
    /// has no authored coordinates to aim at, so the only honest way to place something is to ask the
    /// grid where the floor actually is — and to stop at the first column that is not standable, so the
    /// span is one continuous surface rather than the union of a floor and the next room's.</para>
    ///
    /// <para>With no paint grid at all (an authored scene) the span degenerates to the reference
    /// column, which the callers clamp into and which leaves everything stacked where the reference
    /// already was — wrong-looking, but never inside rock.</para>
    /// </summary>
    private void FlatSpan(float centreX, float surfaceY, out float left, out float right)
    {
        left = right = centreX;
        if (!_probe.HasGrid)
        {
            Logger.Warning("[stage] the world has no tile grid to probe (an authored scene?) — " +
                           "everything is stacked on the reference column.");
            return;
        }

        for (var d = Cell; d <= SpanReach; d += Cell)
        {
            if (!Standable(centreX - d, surfaceY)) break;
            left = centreX - d;
        }
        for (var d = Cell; d <= SpanReach; d += Cell)
        {
            if (!Standable(centreX + d, surfaceY)) break;
            right = centreX + d;
        }

        if (right - left >= Cell * 3f) return;
        Logger.Warning($"[stage] the floor at y {surfaceY:0} is only {right - left:0}px wide around " +
                       $"x {centreX:0} — staged things will be crowded onto it.");
    }

    /// <summary>Whether a body can stand in this column on this surface: solid immediately below the
    /// line, and <see cref="ClearCells"/> cells of air above it. Sampling the centre alone happily
    /// reports a spot whose head is inside the ceiling.</summary>
    private bool Standable(float x, float surfaceY)
    {
        if (!_probe.IsSolid(new Vector2(x, surfaceY + Cell / 2f))) return false;
        for (var i = 1; i <= ClearCells; i++)
            if (_probe.IsSolid(new Vector2(x, surfaceY - (i - 0.5f) * Cell))) return false;
        return true;
    }

    /// <summary>
    /// Where to stand relative to <paramref name="subjectX"/>: the preferred standoff on whichever side
    /// of the subject the floor has more room, clamped into the span and never further than
    /// <paramref name="maxDistance"/> — which is what keeps the boss scene inside
    /// <c>NecromancerSystem.RangeToSee</c> however the floor happens to run.
    /// </summary>
    private static float PickStandoff(float subjectX, float left, float right, float preferred,
        float maxDistance)
    {
        var toLeft = subjectX - left;
        var toRight = right - subjectX;
        var side = toRight >= toLeft ? 1f : -1f;

        var x = MathHelper.Clamp(subjectX + side * preferred, left + Cell / 2f, right - Cell / 2f);
        // The clamp can leave her ON him when the floor is narrow; push back out to at least a body's
        // width, and never past the range the scene depends on.
        var distance = MathF.Abs(x - subjectX);
        if (distance < Cell * 2f) x = subjectX + side * Cell * 2f;
        if (MathF.Abs(x - subjectX) > maxDistance) x = subjectX + side * maxDistance;
        return x;
    }

    /// <summary>The player's transform for standing on <paramref name="surfaceY"/> — her collider's
    /// centre is half a body above the line her feet rest on.</summary>
    private Vector2 Standing(float x, float surfaceY) =>
        new(MathF.Round(x), MathF.Round(surfaceY - _t.ColliderSize.Y / 2f));

    // ── Player / camera ──────────────────────────────────────────────────────────────────────────

    private Entity? FindPlayer()
    {
        foreach (var player in _players.GetEntities()) return player;
        return null;
    }

    private static void Teleport(Entity player, Vector2 position)
    {
        PlayerOps.Teleport(player, position);
        var s = player.Get<PlayerStateComponent>();
        s.LastSafePosition = position;
        s.Grounded = false;
    }

    /// <summary>Puts the camera entity on her immediately. Without this the bounded, leashed follow
    /// crawls across the whole world at its damping rate and the first several seconds of a capture are
    /// of somewhere else.</summary>
    private void SnapCamera(Vector2 position)
    {
        foreach (var camera in _cameras.GetEntities())
        {
            var transform = camera.Get<TransformComponent>();
            transform.Position = position;
            transform.CommitPosition();
            return;
        }
    }

    // ── Chests ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>The nearest unopened chest of <paramref name="tier"/>, or the nearest unopened chest of
    /// any tier when that tier was not dealt within reach. Chest tiers are ROLLED per run
    /// (<c>ChestSystem.Deal</c>), so which spot holds the diamond is a property of the seed — pin
    /// <c>MONODREAMS_SEED</c> to film the same one twice.</summary>
    private Entity FindChest(Vector2 from, char tier)
    {
        var best = default(Entity);
        var bestDistance = float.MaxValue;
        var fallback = default(Entity);
        var fallbackDistance = float.MaxValue;

        foreach (var spot in _chestSpots.GetEntities())
        {
            if (!spot.Has<ChestComponent>()) continue;
            var chest = spot.Get<ChestComponent>();
            if (chest.Opened) continue;

            var distance = Vector2.DistanceSquared(from, spot.Get<TransformComponent>().Position);
            if (chest.Tier == tier && distance < bestDistance) { bestDistance = distance; best = spot; }
            if (distance < fallbackDistance) { fallbackDistance = distance; fallback = spot; }
        }

        if (best.IsAlive) return best;
        if (fallback.IsAlive)
            Logger.Warning($"[stage] no unopened tier-'{tier}' chest in this world — staging the nearest " +
                           "chest of any tier instead. Pin MONODREAMS_SEED to a world that has one.");
        return fallback;
    }

    public void Dispose()
    {
        _players.Dispose();
        _enemies.Dispose();
        _chestSpots.Dispose();
        _cameras.Dispose();
        _probe.Dispose();
    }
}
