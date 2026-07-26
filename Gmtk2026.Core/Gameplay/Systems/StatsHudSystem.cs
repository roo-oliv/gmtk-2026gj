using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The two counters that are just a number and its icon: the COINS (under the life meter) and the live
/// ENEMY COUNT (top-right, under the countdown). Both follow the same rule — the icon is the label, so
/// there is no word.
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
///
/// <para><b>The enemy count is an ANIMATED quantity, not a read.</b> What it displays chases the real
/// count instead of being it, because the two things that move it want opposite treatment: a kill should
/// land at once (and flash red, so the number acknowledges the blow), while a cycle cull deletes half the
/// world in ONE frame — a number teleporting from 290 to 145 reads as a glitch, where the same number
/// tumbling down through every value in between reads as a massacre you are watching. That is the whole
/// reason the displayed count is state this system owns.</para>
/// </summary>
public sealed class StatsHudSystem : ISystem<GameState>
{
    /// <summary>Gap between the number and the coin, in HUD pixels.</summary>
    private const int CoinGap = 10;

    /// <summary>Gap between the enemy number and its skull, in HUD pixels.</summary>
    private const int SkullGap = 10;

    // The enemy row sits under the countdown and right-aligns to the SAME margin it uses
    // (WorldClockSystem), so the two readouts share one right edge and the column reads as one block.
    private const float RightEdge = 1280f - 36f;
    private const float EnemyRowY = 82f;

    private const float Depth = 0.95f;

    /// <summary>How long the count holds red after a kill. One flash — long enough to see, too short to
    /// still be lit when the next blow lands in a fight.</summary>
    private const float FlashSeconds = 0.18f;

    /// <summary>Minimum time between two steps of the walk-down. At 60Hz this is one step per frame, which
    /// is also the cap: stepping more than once per Update would compute values the screen never shows,
    /// and "never skipping a value" has to be true ON SCREEN to mean anything.</summary>
    private const float WalkStepSeconds = 1f / 60f;

    // Below the heart AND flame rows. Taken from LifeHudSystem rather than hard-coded, so adding or
    // moving a row cannot silently overlap the coin counter (which is what a second literal here would
    // do the first time the rows changed).
    private static readonly Vector2 Anchor = new(28, LifeHudSystem.RowsBottom + 10);

    private readonly EntitySet _players;

    /// <summary>The living enemies — the SAME filter <c>WorldCycleSystem</c> culls from, so the HUD can
    /// never disagree with the system doing the killing about how many are left.</summary>
    private readonly EntitySet _enemies;

    private readonly Entity _text;
    private readonly Entity _coin;
    private readonly Entity _enemyText;

    /// <summary>The animated skull beside the enemy count, or none when the art is missing — the counter
    /// then draws its number alone rather than crashing or drawing nothing.</summary>
    private readonly Entity? _skull;

    private readonly BitmapFont _font;

    /// <summary>The skull strip, or null when the art did not resolve.</summary>
    private readonly Texture2D? _skullSheet;
    private readonly HudAnchors _anchors;
    private readonly List<IDisposable> _subscriptions = [];
    private int _shownCoins = -1;

    /// <summary>The count the HUD is DISPLAYING (see the class doc). -1 means "nothing shown yet", which
    /// makes the first frame — and the first frame after a reset — a snap rather than a 300-step walk.</summary>
    private int _shownEnemies = -1;

    /// <summary>The count the row was last laid out for, so the font is measured when the digits move and
    /// not once a frame while the number sits still.</summary>
    private int _placedEnemies = int.MinValue;

    private float _walk;
    private float _flash;

    public bool IsEnabled { get; set; } = true;

    public StatsHudSystem(World world, BitmapFont font, Texture2D coinSheet, HudAnchors anchors,
        Texture2D? skullSheet = null)
    {
        _font = font;
        _skullSheet = skullSheet;
        _anchors = anchors;
        _players = world.GetEntities()
            .With<PlayerLoadoutComponent>()
            .With<PlayerStateComponent>()
            .AsSet();
        _enemies = world.GetEntities()
            .With<EnemyComponent>()
            .With<HealthComponent>()
            .AsSet();

        // A kill flashes the number; a CULL does not (EnemyDied.Rewards is what tells them apart). The cull
        // already announces itself by walking the count down for a couple of seconds, and painting that
        // whole stretch red would drown the per-kill flash it is meant to be distinguishable from.
        _subscriptions.Add(world.Subscribe<EnemyDied>((in EnemyDied died) =>
        {
            if (died.Rewards) _flash = FlashSeconds;
        }));
        // A new world is not a hundred deaths: reset re-arms the snap so the counter adopts the new run's
        // population instead of animating its way to it.
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) =>
        {
            _shownEnemies = -1;
            _flash = 0f;
        }));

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

        _enemyText = world.CreateEntity();
        _enemyText.Set(new EntityInfoComponent("EnemyCount"));
        _enemyText.Set(new TransformComponent(new Vector2(RightEdge, EnemyRowY)));
        _enemyText.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = Depth,
            TextContent = "",
            Font = font,
            Color = Palette.StatsText,
            Scale = GameplayLayers.HudTextScale,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        _enemyText.Set<VisibleComponent>();

        if (_skullSheet == null)
        {
            Logger.Warning($"Skull icon art missing ({SkullIconSprites.Key}) — the enemy count draws bare.");
        }
        else
        {
            var skull = world.CreateEntity();
            skull.Set(new EntityInfoComponent("EnemyCountIcon"));
            skull.Set(new TransformComponent(new Vector2(RightEdge, EnemyRowY)));
            skull.Set(new SpriteInfoComponent
            {
                AssetKey = SkullIconSprites.Key,
                SpriteSheet = _skullSheet,
                Source = SkullIconSprites.CellRect(0),
                // Size is the whole CELL at HudPixelScale, because the renderer derives its scale as
                // Size/Source and one art pixel has to stay three screen pixels. LAYOUT is the opposite
                // rule: the skull is 11x10 of ink inside that 32px frame, so the row measures against
                // SkullIconSprites.Ink and the origin puts the ink's left edge on the position. Placing by
                // the cell instead would park 21px of transparent margin between the number and its icon
                // and reserve 96 screen pixels for something thirty pixels wide.
                Size = new Vector2(SkullIconSprites.Cell * GameplayLayers.HudPixelScale),
                Origin = SkullIconSprites.Origin,
                Color = Color.White,
                Target = RenderTargetID.HUD,
                LayerDepth = Depth,
            });
            skull.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.HUD });
            skull.Set(new SpriteAnimationComponent
            {
                Frames = SkullIconSprites.Idle,
                DefaultFrameDuration = SkullIconSprites.FrameSeconds,
                Loop = true,
            });
            // A HUD sprite owns its own visibility: CullingSystem derives bounds from WORLD coordinates,
            // so left to arbitrate it would read 1244,82 as a point far outside the view.
            skull.Set<VisibleComponent>();
            skull.Set<CullingExemptComponent>();
            _skull = skull;
        }
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;
        UpdateEnemyCount(state);
        UpdateCoins();
    }

    /// <summary>
    /// The enemy count: the displayed number takes ONE step per frame toward the live one.
    ///
    /// <para>Growth SNAPS. Enemies only appear when a world is built, and counting up from zero would
    /// animate an event that happened before the player was looking; deaths are the only direction worth
    /// watching.</para>
    /// </summary>
    private void UpdateEnemyCount(GameState state)
    {
        var live = _enemies.Count;

        if (_shownEnemies < 0 || live > _shownEnemies)
        {
            _shownEnemies = live;
            _walk = 0f;
        }
        else if (_shownEnemies > live)
        {
            _walk += state.Time;
            if (_walk >= WalkStepSeconds)
            {
                _walk = 0f;
                _shownEnemies--;
            }
        }
        else
        {
            _walk = 0f;
        }

        if (_flash > 0f) _flash = MathF.Max(0f, _flash - state.Time);

        ref var text = ref _enemyText.Get<DynamicTextComponent>();
        text.Color = _flash > 0f ? Palette.EnemyCountFlash : Palette.StatsText;

        if (_shownEnemies == _placedEnemies) return;
        _placedEnemies = _shownEnemies;

        var label = _shownEnemies.ToString();
        text.TextContent = label;

        // Right-aligned as a whole row (number + gap + skull) against the countdown's margin. The useful
        // consequence is that the SKULL never moves — its x works out to the same place whatever the digit
        // count — so a walk-down through 100 grows the number leftward instead of dragging its icon along.
        var width = _font.MeasureString(label).Width * GameplayLayers.HudTextScale;
        var iconRun = _skull.HasValue
            ? SkullGap + SkullIconSprites.Ink.Width * GameplayLayers.HudPixelScale
            : 0f;
        var left = RightEdge - width - iconRun;
        _enemyText.Get<TransformComponent>().Position = new Vector2(left, EnemyRowY);

        if (!_skull.HasValue) return;
        // The origin already carries the ink's vertical centre, so the icon only needs the text line's
        // middle to sit level with the digits.
        var lineMiddle = _font.LineHeight * GameplayLayers.HudTextScale / 2f;
        _skull.Value.Get<TransformComponent>().Position =
            new Vector2(left + width + SkullGap, EnemyRowY + lineMiddle);
    }

    private void UpdateCoins()
    {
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

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _players.Dispose();
        _enemies.Dispose();
    }
}
