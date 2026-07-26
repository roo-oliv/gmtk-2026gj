using System;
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
/// The price tag over a chest you are standing at: a white box with a black outline holding a spinning
/// coin and the cost. The number is BLACK when the wallet covers it and RED when it does not, so the
/// answer to "can I open this?" is a colour rather than a subtraction.
///
/// <para><b>World space, not HUD.</b> The balloon belongs to a chest, so it is drawn on the Main target
/// in world coordinates and the camera carries it — which also means it is drawn at scale 1 against an
/// 8px font and a 6px coin, and the camera's zoom makes those the same size as every other pixel on
/// screen. A HUD balloon would have needed the world→screen projection recomputed every frame and would
/// have drifted a pixel behind the chest whenever the camera moved.</para>
///
/// <para><b>Built from the shared white pixel.</b> Two tinted quads (a black one a pixel larger behind a
/// white one) are the whole frame — no nine-patch, no balloon art to keep in sync with a palette. The
/// outline is a SEPARATE entity rather than a border on one sprite because the sprite path has no stroke;
/// this is the same trick the debug overlays use.</para>
///
/// <para>Only ever ONE balloon exists: it follows the nearest unopened chest in reach and goes
/// transparent when there is none, so walking a row of chests moves one balloon instead of spawning and
/// destroying entities per step.</para>
/// </summary>
public sealed class ChestBalloonSystem : ISystem<GameState>
{
    /// <summary>Inner padding around the coin+number, and the outline's thickness, in world pixels.</summary>
    private const int Padding = 3;
    private const int Outline = 1;

    /// <summary>Gap between the coin and the number.</summary>
    private const int CoinGap = 3;

    /// <summary>How far the balloon's BOTTOM sits above the chest's transform. The chest art reaches about
    /// 9px above its transform when open, so this clears the lid rather than the anchor.</summary>
    private const int RiseAboveChest = 14;

    /// <summary>Draw depths: over the chest (0.55) and over the terrain, under the HUD.</summary>
    private const float OutlineDepth = 0.60f;
    private const float BodyDepth = 0.61f;
    private const float ContentDepth = 0.62f;

    private readonly EntitySet _chests;
    private readonly EntitySet _players;
    private readonly PlayerTuning _t;
    private readonly BitmapFont _font;

    private readonly Entity _outline;
    private readonly Entity _body;
    private readonly Entity _coin;
    private readonly Entity _cost;

    private int _shownCost = -1;

    public bool IsEnabled { get; set; } = true;

    public ChestBalloonSystem(World world, PlayerTuning tuning, BitmapFont font, Texture2D pixel,
        Texture2D coinSheet)
    {
        _t = tuning;
        _font = font;
        _chests = world.GetEntities().With<ChestComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .AsSet();

        _outline = Quad(world, "ChestBalloonOutline", pixel, Palette.BalloonOutline, OutlineDepth);
        _body = Quad(world, "ChestBalloonBody", pixel, Palette.BalloonBody, BodyDepth);

        _coin = world.CreateEntity();
        _coin.Set(new EntityInfoComponent("ChestBalloonCoin"));
        _coin.Set(new TransformComponent(Vector2.Zero));
        _coin.Set(new SpriteInfoComponent
        {
            AssetKey = CoinSprites.FallingKey,
            SpriteSheet = coinSheet,
            Source = CoinSprites.CellRect(0),
            Size = new Vector2(CoinSprites.Cell),
            Origin = new Vector2(CoinSprites.Cell / 2f),
            Color = Color.Transparent,
            Target = RenderTargetID.Main,
            LayerDepth = ContentDepth,
        });
        _coin.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        _coin.Set(new SpriteAnimationComponent
        {
            Frames = CoinSprites.Falling,
            DefaultFrameDuration = CoinSprites.FallingFrameSeconds,
            Loop = true,
        });

        _cost = world.CreateEntity();
        _cost.Set(new EntityInfoComponent("ChestBalloonCost"));
        _cost.Set(new TransformComponent(Vector2.Zero));
        _cost.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.Main,
            LayerDepth = ContentDepth,
            TextContent = "",
            Font = font,
            Color = Color.Transparent,
            // Scale 1 on the Main target: the camera's zoom is the only magnification, so an 8px glyph
            // here is exactly as big as an 8px terrain pixel.
            Scale = 1f,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        // REQUIRED on the Main target. MasterRenderSystem's world pass filters on VisibleComponent, and
        // nothing grants it to a text entity — CullingSystem derives bounds from SpriteInfoComponent, which
        // text does not have. So the balloon's quads were culled IN (they are sprites) while its number was
        // silently dropped: the box rendered, empty, and nothing anywhere reported a problem. Setting it
        // here opts this one entity out of culling, which is what every other text entity in the game does.
        _cost.Set<VisibleComponent>();
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        if (!TryFindTarget(out var chestPosition, out var cost, out var affordable))
        {
            Hide();
            return;
        }

        var label = cost.ToString();
        var textSize = _font.MeasureString(label);
        var coinInk = CoinSprites.InkSize;
        var contentWidth = coinInk + CoinGap + textSize.Width;
        var contentHeight = MathF.Max(coinInk, _font.LineHeight);
        var boxWidth = contentWidth + Padding * 2;
        var boxHeight = contentHeight + Padding * 2;

        // The balloon is centred on the chest horizontally and floats above it.
        var centre = chestPosition + new Vector2(0, -RiseAboveChest - boxHeight / 2f);

        Place(_outline, centre, new Vector2(boxWidth + Outline * 2, boxHeight + Outline * 2),
            Palette.BalloonOutline);
        Place(_body, centre, new Vector2(boxWidth, boxHeight), Palette.BalloonBody);

        // Lay the coin and the number out from the content's left edge.
        var contentLeft = centre.X - contentWidth / 2f;
        ref var coinTransform = ref _coin.Get<TransformComponent>();
        coinTransform.Position = new Vector2(contentLeft + coinInk / 2f, centre.Y);
        ref var coinSprite = ref _coin.Get<SpriteInfoComponent>();
        coinSprite.Color = Color.White;

        ref var costTransform = ref _cost.Get<TransformComponent>();
        costTransform.Position = new Vector2(contentLeft + coinInk + CoinGap,
            centre.Y - _font.LineHeight / 2f);
        ref var costText = ref _cost.Get<DynamicTextComponent>();
        if (cost != _shownCost)
        {
            costText.TextContent = label;
            _shownCost = cost;
        }
        costText.Color = affordable ? Palette.BalloonCostAffordable : Palette.BalloonCostShort;
    }

    /// <summary>The nearest UNOPENED chest within interact reach, matching what pressing E would open —
    /// the balloon has to promise the same chest the key acts on, so both use the same rule.</summary>
    private bool TryFindTarget(out Vector2 position, out int cost, out bool affordable)
    {
        position = Vector2.Zero;
        cost = 0;
        affordable = false;

        foreach (var player in _players.GetEntities())
        {
            var playerPosition = player.Get<TransformComponent>().Position;
            var coins = player.Get<PlayerLoadoutComponent>().Coins;
            var bestDistance = _t.InteractRadius;
            var found = false;

            foreach (var chest in _chests.GetEntities())
            {
                var component = chest.Get<ChestComponent>();
                if (component.Opened) continue;
                var chestPosition = chest.Get<TransformComponent>().Position;
                // Measured from the chest's BASE, exactly as ChestSystem does — the balloon has to
                // promise the chest the key will actually open.
                var distance = Vector2.Distance(playerPosition,
                    chestPosition + new Vector2(0, ChestSprites.BaseOffset));
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                position = chestPosition;
                cost = component.Cost;
                affordable = coins >= component.Cost;
                found = true;
            }
            return found;
        }
        return false;
    }

    private void Hide()
    {
        Tint(_outline, Color.Transparent);
        Tint(_body, Color.Transparent);
        Tint(_coin, Color.Transparent);
        ref var text = ref _cost.Get<DynamicTextComponent>();
        text.Color = Color.Transparent;
    }

    private static Entity Quad(World world, string name, Texture2D pixel, Color color, float depth)
    {
        var entity = world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        entity.Set(new TransformComponent(Vector2.Zero));
        entity.Set(new SpriteInfoComponent
        {
            SpriteSheet = pixel,
            Source = new Rectangle(0, 0, 1, 1),
            Size = Vector2.One,
            Origin = new Vector2(0.5f, 0.5f),
            Color = Color.Transparent,
            Target = RenderTargetID.Main,
            LayerDepth = depth,
        });
        entity.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        return entity;
    }

    private static void Place(Entity entity, Vector2 centre, Vector2 size, Color color)
    {
        ref var transform = ref entity.Get<TransformComponent>();
        transform.Position = centre;
        ref var sprite = ref entity.Get<SpriteInfoComponent>();
        sprite.Size = size;
        sprite.Color = color;
    }

    private static void Tint(Entity entity, Color color)
    {
        ref var sprite = ref entity.Get<SpriteInfoComponent>();
        sprite.Color = color;
    }

    public void Dispose()
    {
        _chests.Dispose();
        _players.Dispose();
    }
}
