using System;
using System.Text;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The menu's INVENTORY page: coins, the power/speed tradeoff, and the carried items, with 1–9
/// dropping an item on the ground (pickable again after a short delay — see
/// <c>DroppedItemSystem</c>), instantly restoring speed.
///
/// <para><b>It no longer owns the pause or the toggle</b> — <c>MenuOverlaySystem</c> does, and this
/// draws only while <see cref="MenuTab.Inventory"/> is the active page. Still runs OUTSIDE the pause
/// gate, because the page has to keep drawing during the freeze it lives inside.</para>
///
/// <para>The presentation is deliberately unchanged from the pre-menu version: reworking the inventory
/// is its own job, and doing it here would have hidden a design change inside a plumbing change.</para>
///
/// <para>Number keys are read directly with local edge tracking — menu-only input, deliberately not
/// part of the replayable action surface.</para>
/// </summary>
public sealed class InventoryMenuSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly EntitySet _players;
    private readonly PauseGate _pause;
    private readonly PlayerTuning _t;
    private readonly StatusLine _status;
    private readonly Entity _menuText;
    private KeyboardState _previousKeyboard;

    public bool IsEnabled { get; set; } = true;

    public InventoryMenuSystem(World world, PauseGate pause, PlayerTuning tuning,
        StatusLine status, BitmapFont font)
    {
        _world = world;
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .AsSet();
        _pause = pause;
        _t = tuning;
        _status = status;

        _menuText = world.CreateEntity();
        _menuText.Set(new EntityInfoComponent("InventoryMenu"));
        // Positioned off the SHELL's body box, so the page cannot drift out of the panel when the
        // panel moves. Same reason it draws at the shared page depth: above the panel, under the tabs.
        _menuText.Set(new TransformComponent(
            new Vector2(MenuOverlaySystem.BodyLeft, MenuOverlaySystem.BodyTop)));
        _menuText.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = MenuOverlaySystem.PageDepth,
            TextContent = "",
            Font = font,
            Color = Color.Transparent,
            Scale = MenuOverlaySystem.BodyTextScale,   // one body size across every page
            LineSpacing = 1.25f,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        _menuText.Set<VisibleComponent>();
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        ref var text = ref _menuText.Get<DynamicTextComponent>();
        if (!_pause.MenuOpen || _pause.Tab != MenuTab.Inventory)
        {
            text.Color = Color.Transparent;
            _previousKeyboard = Keyboard.GetState();
            return;
        }

        foreach (var player in _players.GetEntities())
        {
            HandleDropKeys(player, state);
            text.TextContent = BuildMenuText(player);
            text.Color = Palette.MenuText;
            return;
        }
    }

    private void HandleDropKeys(Entity player, GameState state)
    {
        var keyboard = Keyboard.GetState();
        var loadout = player.Get<PlayerLoadoutComponent>();

        for (var i = 0; i < 9 && i < loadout.Carried.Count; i++)
        {
            var key = Keys.D1 + i;
            if (!keyboard.IsKeyDown(key) || _previousKeyboard.IsKeyDown(key)) continue;

            var item = loadout.Carried[i];
            loadout.Carried.RemoveAt(i);
            loadout.Recompute();
            SpawnDroppedItem(player, item, state);
            _status.Show($"DROPPED {item.Name} — POWER x{loadout.DamageMultiplier:0.00}");
            Logger.Info($"Dropped {item.Name} [{item.Tier}] — power x{loadout.DamageMultiplier:0.00}.");
            break;
        }

        _previousKeyboard = keyboard;
    }

    private void SpawnDroppedItem(Entity player, ItemDef item, GameState state)
    {
        var pos = player.Get<TransformComponent>().Position;
        var drop = _world.CreateEntity();
        drop.Set(new EntityInfoComponent("DroppedItem", item.Name));
        drop.Set(new TransformComponent(pos + new Vector2(0, 6)));
        drop.Set(new SpriteInfoComponent
        {
            SpriteSheet = player.Get<SpriteInfoComponent>().SpriteSheet, // the shared white pixel
            Source = new Rectangle(0, 0, 1, 1),
            Size = new Vector2(16, 16),
            Origin = new Vector2(0.5f, 0.5f),
            Color = Items.TierColor(item.Tier),
            Target = RenderTargetID.Main,
            LayerDepth = 0.55f,
        });
        drop.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        drop.Set(new DroppedItemComponent(item, state.TotalTime + _t.ItemDropPickupDelay));
    }

    private string BuildMenuText(Entity player)
    {
        var loadout = player.Get<PlayerLoadoutComponent>();
        var health = player.Get<HealthComponent>();

        // Life reads in FIRES here too (the meter's own unit), so the frozen-time screen and the
        // top-left row never disagree.
        var perFire = MathF.Max(1f, _t.LifePointsPerFire);
        var fires = (int)MathF.Round(health.Current / perFire);
        var maxFires = (int)MathF.Round(health.Max / perFire);

        var sb = new StringBuilder();
        sb.Append("TIME IS FROZEN WHILE THIS IS OPEN  —  ESC RESUMES\n\n");
        sb.Append($"LIFE {fires}/{maxFires} FIRES    COINS {loadout.Coins}\n");
        sb.Append($"POWER x{loadout.DamageMultiplier:0.00}\n\n");

        if (loadout.Carried.Count == 0)
        {
            sb.Append("CARRYING NOTHING — FULL SPEED.");
        }
        else
        {
            sb.Append("CARRIED (PRESS 1-9 TO DROP):\n");
            for (var i = 0; i < loadout.Carried.Count; i++)
            {
                var item = loadout.Carried[i];
                sb.Append($" {i + 1}) {item.Name} [{item.Tier}]  +{item.Power:0.00} POWER\n");
            }
        }
        return sb.ToString();
    }

    public void Dispose() => _players.Dispose();
}
