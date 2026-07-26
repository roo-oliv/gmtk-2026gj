using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The coin counter, under the life meter: the NUMBER and the spinning coin, nothing else.
///
/// <para><b>The coin is the label.</b> This used to read "COINS 12  PWR x1.0" — a word for something the
/// icon says better, plus a stat that belongs on the inventory page, next to the items that cause it and
/// where the tradeoff is actually made. What is left is the one number a player checks mid-run to know
/// whether the next chest is affordable.</para>
///
/// <para>The coin rides the same spin clip as a coin lying in the world, so the thing in the counter and
/// the thing you walk into are visibly one object. It sits to the RIGHT of the number and is repositioned
/// whenever the digit count changes — measured off the font rather than guessed, so 5 and 1250 both look
/// deliberate.</para>
/// </summary>
public sealed class StatsHudSystem : ISystem<GameState>
{
    /// <summary>Gap between the number and the coin, in HUD pixels.</summary>
    private const int CoinGap = 10;

    private static readonly Vector2 Anchor = new(28, 58); // clears the fire row (16 + 32px icons)

    private readonly EntitySet _players;
    private readonly Entity _text;
    private readonly Entity _coin;
    private readonly BitmapFont _font;
    private readonly HudAnchors _anchors;
    private int _shownCoins = -1;

    public bool IsEnabled { get; set; } = true;

    public StatsHudSystem(World world, BitmapFont font, Texture2D coinSheet, HudAnchors anchors)
    {
        _font = font;
        _anchors = anchors;
        _players = world.GetEntities()
            .With<PlayerLoadoutComponent>()
            .With<PlayerStateComponent>()
            .AsSet();

        _text = world.CreateEntity();
        _text.Set(new EntityInfoComponent("CoinCount"));
        _text.Set(new TransformComponent(Anchor));
        _text.Set(new DynamicTextComponent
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
        _text.Set<VisibleComponent>();

        // The coin cell is 32x32 but the coin is only 6x6 of ink at its centre, so at HUD scale it draws
        // as an 18px coin with transparent margin — the margin costs nothing and the origin is just the
        // cell centre.
        _coin = world.CreateEntity();
        _coin.Set(new EntityInfoComponent("CoinCountIcon"));
        _coin.Set(new TransformComponent(Anchor));
        _coin.Set(new SpriteInfoComponent
        {
            AssetKey = CoinSprites.FallingKey,
            SpriteSheet = coinSheet,
            Source = CoinSprites.CellRect(0),
            Size = new Vector2(CoinSprites.Cell * GameplayLayers.HudPixelScale),
            Origin = new Vector2(CoinSprites.Cell / 2f),
            Color = Color.White,
            Target = RenderTargetID.HUD,
            LayerDepth = 0.95f,
        });
        _coin.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.HUD });
        _coin.Set(new SpriteAnimationComponent
        {
            Frames = CoinSprites.Falling,
            DefaultFrameDuration = CoinSprites.FallingFrameSeconds,
            Loop = true,
        });
        _coin.Set<VisibleComponent>();
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        foreach (var player in _players.GetEntities())
        {
            var coins = player.Get<PlayerLoadoutComponent>().Coins;
            if (coins == _shownCoins) return;
            _shownCoins = coins;

            var label = coins.ToString();
            ref var text = ref _text.Get<DynamicTextComponent>();
            text.TextContent = label;

            // Re-place the coin only when the digits change: measuring every frame would be work for a
            // string that is usually the one it was last frame.
            //
            // The coin's ORIGIN is the cell centre, so the offset has to carry half the coin's ink as
            // well as the gap — placing the centre at "text width + gap" put the coin's left edge flush
            // against the last digit and ate the gap entirely.
            var width = _font.MeasureString(label).Width * GameplayLayers.HudTextScale;
            var lineHeight = _font.LineHeight * GameplayLayers.HudTextScale;
            var coinHalf = CoinSprites.InkSize * GameplayLayers.HudPixelScale / 2f;
            ref var transform = ref _coin.Get<TransformComponent>();
            transform.Position = Anchor + new Vector2(width + CoinGap + coinHalf, lineHeight / 2f);
            // Publish where the icon ended up: a collected coin flies to it, and it moves whenever the
            // number gains a digit (see HudAnchors).
            _anchors.CoinIcon = transform.Position;
            return;
        }
    }

    public void Dispose() => _players.Dispose();
}
