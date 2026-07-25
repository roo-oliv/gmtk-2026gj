using System;
using System.Text;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The pause menu (inventory; the map joins it later): Tab/I toggles it and FREEZES the world —
/// clock included — so the loadout can be assessed calmly. Shows coins, the power/speed tradeoff,
/// and the carried items; pressing 1–9 DROPS that item on the ground (it can be picked back up
/// after a short delay — see <c>DroppedItemSystem</c>), instantly restoring speed.
///
/// <para>Runs OUTSIDE the pause gate (it IS the pause). Number keys are read directly with local
/// edge tracking — menu-only input, deliberately not part of the replayable action surface.</para>
/// </summary>
public sealed class InventoryMenuSystem : ISystem<GameState>
{
    private readonly World _world;
    private readonly EntitySet _players;
    private readonly GameInputs _inputs;
    private readonly PauseGate _pause;
    private readonly PlayerTuning _t;
    private readonly StatusLine _status;
    private readonly Entity _menuText;
    private KeyboardState _previousKeyboard;

    public bool IsEnabled { get; set; } = true;

    public InventoryMenuSystem(World world, GameInputs inputs, PauseGate pause, PlayerTuning tuning,
        StatusLine status, BitmapFont font)
    {
        _world = world;
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .AsSet();
        _inputs = inputs;
        _pause = pause;
        _t = tuning;
        _status = status;

        _menuText = world.CreateEntity();
        _menuText.Set(new EntityInfoComponent("InventoryMenu"));
        _menuText.Set(new TransformComponent(new Vector2(120, 120)));
        _menuText.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = 0.97f,
            TextContent = "",
            Font = font,
            Color = Color.Transparent,
            Scale = 0.34f,
            LineSpacing = 1.25f,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        _menuText.Set<VisibleComponent>();
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        if (_inputs.Inventory.JustPressed())
        {
            _pause.MenuOpen = !_pause.MenuOpen;
            Logger.Info(_pause.MenuOpen ? "Inventory opened — time frozen." : "Inventory closed — time resumes.");
        }

        ref var text = ref _menuText.Get<DynamicTextComponent>();
        if (!_pause.MenuOpen)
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
        sb.Append("== INVENTORY — TIME FROZEN ==  (TAB RESUMES)\n\n");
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
