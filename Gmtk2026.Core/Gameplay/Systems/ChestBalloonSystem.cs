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
/// <para><b>The E key cap sits on top of it.</b> The price answered "can I afford this?" and nothing
/// answered "how do I open it?" — so the interaction key rides the same balloon, drawn as a KEY (grey
/// border, white face, black glyph) in exactly the visual language <c>TutorialSignSystem</c> uses on the
/// wall, because a key must look like the same kind of object wherever the game shows one. Only the SIZE
/// differs: the wall signs are read from across a room at 20px a cap, while this one annotates a 16px-tall
/// balloon in a 427x240 view, so it is 13px — see <see cref="CapSize"/>.</para>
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

    /// <summary>The key the cap pictures, and the INK it actually paints: a 5x7 block set 1px in from the
    /// text origin (PixelOperator8's capitals, measured off the .fnt). Declared rather than measured because
    /// <c>MeasureString</c> answers a different question — it returns the LINE BOX, which is 8 tall against a
    /// 7px capital (the spare row is descender space) and counts the glyph's left bearing into its width
    /// while the ink is drawn inset BY that bearing. Centring the measured box therefore lands the letter a
    /// pixel high and a pixel right; the tutorial's 20px caps absorb that, a 13px cap shows it, and both were
    /// visible in the first screenshot of this.</summary>
    private const string KeyGlyph = "E";
    private const int GlyphInkWidth = 5;
    private const int GlyphInkHeight = 7;
    private const int GlyphBearing = 1;

    /// <summary>The cap, in world pixels, and the border inside it. 13 is chosen against the BALLOON, not
    /// against the tutorial's 20px wall signs: the balloon's own box is 16px tall including its outline, so
    /// a 13px cap reads as a companion to the price rather than as a second billboard over the chest, and at
    /// the 3x camera zoom it is a 39px keycap on screen — unmistakably a key. The border drops to 1px to
    /// hold the tutorial's border-to-cap fraction at the smaller size; what falls out is an 11px face, and
    /// 13 is ODD against the 5x7 capital so both margins come out whole — 3px of air beside the letter, 2px
    /// above and below it. Nothing in the cap has to round, so nothing in it can land on a half pixel.</summary>
    private const int CapSize = 13;
    private const int CapBorder = 1;

    /// <summary>Air between the balloon's outline and the cap's bottom edge: enough that they read as a key
    /// ON a price tag rather than one box with a lump, tight enough that they read as one thing.</summary>
    private const int CapRise = 2;

    /// <summary>Draw depths: over the chest (0.55) and over the terrain, under the HUD. The cap reuses the
    /// balloon's OWN three depths rather than claiming a band of its own — it is part of the same object, and
    /// sharing the band is what guarantees the chest art or a tile can never come between them.</summary>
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
    private readonly Entity _capBorder;
    private readonly Entity _capFace;
    private readonly Entity _capGlyph;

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

        _outline = Quad(world, "ChestBalloonOutline", pixel, Palette.BalloonOutline, OutlineDepth,
            CentreOrigin);
        _body = Quad(world, "ChestBalloonBody", pixel, Palette.BalloonBody, BodyDepth, CentreOrigin);

        // The cap's quads are anchored TOP-LEFT while the balloon's are centred, and that is deliberate: a
        // cap is a box inside a box inside a box, and with a centred origin an odd size puts every edge on a
        // half pixel — three nested quads then round independently and the border comes out 1px on one side
        // and 2px on the other. Off a whole-pixel top-left every inset is plain integer arithmetic.
        _capBorder = Quad(world, "ChestBalloonKeyBorder", pixel, Palette.TutorialKeyBorder, OutlineDepth,
            Vector2.Zero);
        _capFace = Quad(world, "ChestBalloonKeyFace", pixel, Palette.TutorialKeyFace, BodyDepth,
            Vector2.Zero);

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

        _cost = Text(world, "ChestBalloonCost", font, "");

        // The glyph never changes, so it is written once and only ever repositioned and re-tinted.
        _capGlyph = Text(world, "ChestBalloonKeyGlyph", font, KeyGlyph);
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

        PlaceCap(centre, boxHeight);
    }

    /// <summary>
    /// The E cap, stacked on the balloon's top edge. It hangs off the BALLOON rather than off the chest so
    /// the two are one object by construction — the balloon is already anchored on the chest's base
    /// (<see cref="ChestSprites.BaseOffset"/>, the rule <c>ChestSystem</c>'s reach uses), and deriving the
    /// cap from it means a change to that anchor can never leave the key floating away from the price.
    /// </summary>
    private void PlaceCap(Vector2 centre, float boxHeight)
    {
        // ROUNDED ONCE, then everything inside is an integer offset from it. The balloon's box height varies
        // with the font and can be odd, which puts its edges — and anything measured off them — on halves;
        // half a world pixel is a third of a screen pixel at the 3x zoom, i.e. exactly the smeared-edge
        // rendering the whole one-pixel-size rule exists to prevent.
        var capLeft = MathF.Round(centre.X - CapSize / 2f);
        var capTop = MathF.Round(centre.Y - boxHeight / 2f - Outline - CapRise - CapSize);

        Place(_capBorder, new Vector2(capLeft, capTop), new Vector2(CapSize), Palette.TutorialKeyBorder);
        Place(_capFace, new Vector2(capLeft + CapBorder, capTop + CapBorder),
            new Vector2(CapSize - CapBorder * 2), Palette.TutorialKeyFace);

        // The letter is centred on its INK and then pulled back by the bearing, since that is the offset the
        // text path will re-apply. Both halves divide evenly on a 13px cap — 4px of air beside the 5px
        // letter, 3 above the 7px one — so nothing here rounds and the ink cannot drift off the face.
        ref var glyphTransform = ref _capGlyph.Get<TransformComponent>();
        glyphTransform.Position = new Vector2(
            capLeft + (CapSize - GlyphInkWidth) / 2 - GlyphBearing,
            capTop + (CapSize - GlyphInkHeight) / 2);
        ref var glyphText = ref _capGlyph.Get<DynamicTextComponent>();
        glyphText.Color = Palette.TutorialKeyGlyph;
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
        Tint(_capBorder, Color.Transparent);
        Tint(_capFace, Color.Transparent);
        ref var text = ref _cost.Get<DynamicTextComponent>();
        text.Color = Color.Transparent;
        ref var glyph = ref _capGlyph.Get<DynamicTextComponent>();
        glyph.Color = Color.Transparent;
    }

    /// <summary>Half a source pixel: the balloon's boxes are placed by their centre.</summary>
    private static readonly Vector2 CentreOrigin = new(0.5f, 0.5f);

    private static Entity Quad(World world, string name, Texture2D pixel, Color color, float depth,
        Vector2 origin)
    {
        var entity = world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        entity.Set(new TransformComponent(Vector2.Zero));
        entity.Set(new SpriteInfoComponent
        {
            SpriteSheet = pixel,
            Source = new Rectangle(0, 0, 1, 1),
            Size = Vector2.One,
            Origin = origin,
            Color = Color.Transparent,
            Target = RenderTargetID.Main,
            LayerDepth = depth,
        });
        entity.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        return entity;
    }

    /// <summary>One world-space text entity of the balloon, hidden until it is placed.</summary>
    private static Entity Text(World world, string name, BitmapFont font, string content)
    {
        var entity = world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        entity.Set(new TransformComponent(Vector2.Zero));
        entity.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.Main,
            LayerDepth = ContentDepth,
            TextContent = content,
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
        entity.Set<VisibleComponent>();
        return entity;
    }

    /// <summary>Positions a quad at its own anchor — the CENTRE for the balloon's boxes, the TOP-LEFT for
    /// the cap's, according to the origin each was built with.</summary>
    private static void Place(Entity entity, Vector2 anchor, Vector2 size, Color color)
    {
        ref var transform = ref entity.Get<TransformComponent>();
        transform.Position = anchor;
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
