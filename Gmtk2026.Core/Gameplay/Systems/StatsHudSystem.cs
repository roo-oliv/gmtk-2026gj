using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>Top-left HUD line: HP, coins, and the loadout's power/speed tradeoff at a glance.</summary>
public sealed class StatsHudSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly Entity _text;

    public bool IsEnabled { get; set; } = true;

    public StatsHudSystem(World world, BitmapFont font)
    {
        _players = world.GetEntities()
            .With<HealthComponent>()
            .With<PlayerLoadoutComponent>()
            .With<PlayerStateComponent>()
            .AsSet();

        _text = world.CreateEntity();
        _text.Set(new EntityInfoComponent("StatsHud"));
        _text.Set(new TransformComponent(new Vector2(28, 22)));
        _text.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = 0.95f,
            TextContent = "",
            Font = font,
            Color = Palette.StatsText,
            Scale = 0.3f,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        _text.Set<VisibleComponent>();
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        foreach (var player in _players.GetEntities())
        {
            var health = player.Get<HealthComponent>();
            var loadout = player.Get<PlayerLoadoutComponent>();
            ref var text = ref _text.Get<DynamicTextComponent>();
            text.TextContent =
                $"HP {health.Current:0}/{health.Max:0}  COINS {loadout.Coins}  " +
                $"PWR x{loadout.DamageMultiplier:0.0}  SPD {loadout.SpeedFactor:P0}";
            return;
        }
    }

    public void Dispose() => _players.Dispose();
}
