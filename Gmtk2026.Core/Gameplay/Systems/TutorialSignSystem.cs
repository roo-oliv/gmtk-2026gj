using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Generation;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Draws the tutorial room's instructions on the wall: a KEYBOARD KEY per control — a white cap with a grey
/// border and the glyph in black at its centre — with the explanatory caption above it.
///
/// <para><b>Drawn as a KEY, not as text saying the key.</b> "PRESS A" needs reading and translating; a picture
/// of the A key is the thing the player is looking at on their desk. That is the whole reason the caps are
/// built rather than written.</para>
///
/// <para><b>World space, on the background band</b>, with no collider — the signs are painted on the wall, so
/// they scroll with the room and the player walks past them.</para>
///
/// <para><b>Caps are sprites, glyphs are text.</b> The cap is tinted white-pixel quads (border and face)
/// because a nine-patch for a square is overkill; the glyph and the caption are the game font, at the same
/// whole-pixel scale as the rest of the world's text so nothing here is the one blurry thing on screen.</para>
///
/// <para><b>Except the arrow keys, which are QUADS.</b> The game font has no U+2190..2193 and there is no
/// .ttf in the repo to re-rasterise one from, so the four arrows are authored as 7x7 pixel grids and painted
/// one quad per horizontal run — the <c>ItemIcons</c> idiom, which already exists here because the cap
/// itself is quads. A grid cell is ONE world pixel, exactly what a font pixel is at
/// <see cref="TextScale"/>, so an arrow cap and a letter cap carry the same weight of ink; anything else
/// would be the one thing on the wall drawn at a different pixel size.</para>
///
/// <para><b>A separator is drawn BETWEEN caps, never on one.</b> A cap is a picture of a key, and no key on
/// the player's desk has a slash on it — the old MENU sign put "ESC P" on a single cap, which reads as one
/// impossible key. The `/` and `+` therefore sit bare on the wall in the CAPTION's colour: the cap's glyph
/// colour is near-black, which is legible on a white face and invisible on dark rock.</para>
///
/// <para><b>One station can be DEMANDED</b> (<see cref="TutorialSignNudge"/>): its caption judders sideways
/// and its cap flashes. That is why the built entities are kept per station instead of being built and
/// forgotten — the heal gate needs to point at its own sign and nothing else. The judder is horizontal
/// because the flame row's refusal is horizontal too, and both mean "you have not paid yet"; and it is
/// quantised to whole world pixels, since sliding a third of a pixel at a time is exactly the fake-pixel
/// motion the zoom rule exists to prevent.</para>
/// </summary>
public sealed class TutorialSignSystem : ISystem<GameState>
{
    /// <summary>Cap size in WORLD pixels, and the border thickness inside it.</summary>
    private const int CapSize = 20;
    private const int CapBorder = 2;

    /// <summary>Gap between two caps of the SAME binding (A then D), and the wider air a separator gets on
    /// both sides. The two differ so "A D / ← →" reads as two pairs rather than as five evenly spaced
    /// things — the grouping is the whole message of the row.</summary>
    private const int CapGap = 5;
    private const int SepGap = 8;

    /// <summary>The arrow keys as pixel grids: a 7x7 box, one world pixel per cell, so the ink is the same
    /// height as a 7px-tall capital and the cap needs no special size. Each is a 90° rotation of the same
    /// shaft-and-barbs shape — written out rather than rotated in code, because a picture of the arrow is
    /// the point of authoring it this way.</summary>
    private const int ArrowCells = 7;

    /// <summary>How far above the caps the caption sits.</summary>
    private const int CaptionRise = 16;

    /// <summary>World-space text scale. The game font is 8px and the world draws art 1:1, so 1 keeps a glyph
    /// pixel exactly one world pixel — the same rule the HUD follows at its own scale.</summary>
    private const int TextScale = 1;

    private const float BackDepth = 0.20f;   // behind everything that moves
    private const float FaceDepth = 0.21f;
    private const float GlyphDepth = 0.22f;

    /// <summary>How long a nudge lasts after the last request, the judder's period and reach, and the cap
    /// flash's period. The two periods differ so the pair reads as agitation rather than one pulse — the same
    /// trick the flame row's shake plays against its blink.</summary>
    private const float NudgeSeconds = 0.25f;
    private const float ShakePeriod = 0.11f;
    private const int ShakePixels = 2;
    private const float FlashPeriod = 0.16f;

    /// <summary>'#' is one world pixel of ink; every other character is nothing.</summary>
    private static readonly Dictionary<TutorialLegend.ArrowGlyph, string[]> Arrows = new()
    {
        [TutorialLegend.ArrowGlyph.Left] =
        [
            "...#...",
            "..#....",
            ".#.....",
            "#######",
            ".#.....",
            "..#....",
            "...#...",
        ],
        [TutorialLegend.ArrowGlyph.Right] =
        [
            "...#...",
            "....#..",
            ".....#.",
            "#######",
            ".....#.",
            "....#..",
            "...#...",
        ],
        [TutorialLegend.ArrowGlyph.Up] =
        [
            "...#...",
            "..###..",
            ".#.#.#.",
            "#..#..#",
            "...#...",
            "...#...",
            "...#...",
        ],
        [TutorialLegend.ArrowGlyph.Down] =
        [
            "...#...",
            "...#...",
            "...#...",
            "#..#..#",
            ".#.#.#.",
            "..###..",
            "...#...",
        ],
    };

    /// <summary>One built station: what to move, what to flash, and where those things live at rest.</summary>
    private sealed class Station
    {
        public readonly List<(Entity Entity, Vector2 Home)> Movable = [];
        public readonly List<Entity> Faces = [];
        public float Nudge;
    }

    private readonly World _world;
    private readonly Texture2D _pixel;
    private readonly BitmapFont _font;
    private readonly List<Entity> _built = [];
    private readonly Dictionary<int, Station> _stations = [];
    private readonly List<IDisposable> _subscriptions = [];

    public bool IsEnabled { get; set; } = true;

    public TutorialSignSystem(World world, Texture2D pixel, BitmapFont font)
    {
        _world = world;
        _pixel = pixel;
        _font = font;
        _subscriptions.Add(world.Subscribe<TutorialSignRequest>(OnRequest));
        _subscriptions.Add(world.Subscribe<TutorialSignNudge>(OnNudge));
    }

    private void Clear()
    {
        foreach (var entity in _built)
            if (entity.IsAlive) entity.Dispose();
        _built.Clear();
        _stations.Clear();
    }

    private void OnNudge(in TutorialSignNudge nudge)
    {
        if (_stations.TryGetValue(nudge.Index, out var station)) station.Nudge = NudgeSeconds;
    }

    private void OnRequest(in TutorialSignRequest request)
    {
        var entries = TutorialLegend.Entries;
        if (request.Index < 0 || request.Index >= entries.Length) return;
        if (_font == null || _pixel == null) return;   // no art: draw nothing rather than throw

        // CLEARING IS TIED TO REBUILDING, not to RunReset — and that is the whole fix for signs vanishing
        // after a death. Clearing on the reset MESSAGE meant the old signs were destroyed the instant the run
        // ended, while the replacements only arrive when WorldGenSystem gets around to rebuilding the world
        // (it queues the work and does it on a later frame). Anything that published a second RunReset in
        // between — or any ordering where the rebuild had already happened — left the room with no
        // instructions at all for the rest of the run. Index 0 is always the first sign of a fresh layout, so
        // clearing there means the old set only ever dies immediately before the new one is built.
        if (request.Index == 0) Clear();

        var entry = entries[request.Index];
        var station = new Station();
        _stations[request.Index] = station;

        // The row is laid out centred on the marker, so a multi-key entry straddles it rather than hanging
        // off to one side. Widths vary per item (SPACE is a wide cap, `/` is bare punctuation), so the row
        // is measured before it is placed rather than stepped by a fixed stride.
        var row = entry.Row;
        var total = 0f;
        for (var i = 0; i < row.Length; i++)
        {
            if (i > 0) total += Gap(row[i - 1], row[i]);
            total += ItemWidth(row[i]);
        }

        // ROUNDED, so every cap edge and every arrow pixel lands on a whole world pixel: an odd total
        // otherwise puts the whole row on halves, which is the fake-pixel blur the zoom rule exists to stop.
        var x = MathF.Round(request.Position.X - total / 2f);
        for (var i = 0; i < row.Length; i++)
        {
            if (i > 0) x += Gap(row[i - 1], row[i]);
            var item = row[i];
            if (item.Separator)
            {
                // Centred on the CAP row rather than on its own line: the slash has to read as being
                // between the two keys, not floating above or below them.
                var height = _font.MeasureString(item.Text).Height * TextScale;
                Label(new Vector2(x, request.Position.Y + (CapSize - height) / 2f),
                    item.Text, Palette.TutorialCaption, GlyphDepth);
            }
            else Cap(station, new Vector2(x, request.Position.Y), item);
            x += ItemWidth(item);
        }

        // The caption, centred over the whole group.
        var width = _font.MeasureString(entry.Caption).Width * TextScale;
        var caption = Label(new Vector2(request.Position.X - width / 2f, request.Position.Y - CaptionRise),
            entry.Caption, Palette.TutorialCaption, GlyphDepth);
        station.Movable.Add((caption, caption.Get<TransformComponent>().Position));
    }

    /// <summary>How much floor one row item takes: a cap's own width, or a separator's bare glyph.</summary>
    private float ItemWidth(TutorialLegend.KeyItem item)
    {
        if (item.Arrow != TutorialLegend.ArrowGlyph.None) return CapSize;
        var glyph = _font.MeasureString(item.Text).Width * TextScale;
        // A wide glyph (SPACE) gets a wider cap, so the label is never clipped by its own key.
        return item.Separator ? glyph : MathF.Max(CapSize, glyph + CapBorder * 4 + 4);
    }

    /// <summary>The air between two neighbouring row items.</summary>
    private static float Gap(TutorialLegend.KeyItem before, TutorialLegend.KeyItem after) =>
        before.Separator || after.Separator ? SepGap : CapGap;

    /// <summary>One key cap: grey border, white face, black glyph — or black arrow.</summary>
    private void Cap(Station station, Vector2 topLeft, TutorialLegend.KeyItem item)
    {
        var width = ItemWidth(item);

        Quad(topLeft, new Vector2(width, CapSize), Palette.TutorialKeyBorder, BackDepth);
        var face = Quad(topLeft + new Vector2(CapBorder),
            new Vector2(width - CapBorder * 2, CapSize - CapBorder * 2), Palette.TutorialKeyFace, FaceDepth);
        station.Faces.Add(face);

        if (item.Arrow != TutorialLegend.ArrowGlyph.None)
        {
            // Centred by INTEGER division, the same rule ItemIcons follows: an arrow half a pixel off centre
            // is an arrow drawn twice as wide on one edge. The grid sits ON the face at the glyph's depth,
            // so a flashing cap flashes underneath it exactly as it does under a letter.
            Arrow(topLeft + new Vector2(((int)width - ArrowCells) / 2, (CapSize - ArrowCells) / 2),
                Arrows[item.Arrow]);
            return;
        }

        var glyphWidth = _font.MeasureString(item.Text).Width * TextScale;
        var glyphHeight = _font.MeasureString(item.Text).Height * TextScale;
        Label(topLeft + new Vector2((width - glyphWidth) / 2f, (CapSize - glyphHeight) / 2f),
            item.Text, Palette.TutorialKeyGlyph, GlyphDepth);
    }

    /// <summary>Paints one arrow grid, ONE QUAD PER HORIZONTAL RUN rather than per cell — the arrow's shaft
    /// is seven cells of one row, so runs turn ~19 entities into 8 for free.</summary>
    private void Arrow(Vector2 topLeft, string[] rows)
    {
        for (var row = 0; row < rows.Length; row++)
        {
            var line = rows[row];
            var col = 0;
            while (col < line.Length)
            {
                if (line[col] != '#') { col++; continue; }
                var run = 1;
                while (col + run < line.Length && line[col + run] == '#') run++;
                Quad(topLeft + new Vector2(col, row), new Vector2(run, 1),
                    Palette.TutorialKeyGlyph, GlyphDepth);
                col += run;
            }
        }
    }

    private Entity Quad(Vector2 topLeft, Vector2 size, Color colour, float depth)
    {
        var entity = _world.CreateEntity();
        entity.Set(new EntityInfoComponent("TutorialSign"));
        entity.Set(new TransformComponent(topLeft));
        entity.Set(new SpriteInfoComponent
        {
            SpriteSheet = _pixel,
            Source = new Rectangle(0, 0, 1, 1),
            Size = size,
            Origin = Vector2.Zero,   // the transform is the top-left, so layout maths stays readable
            Color = colour,
            Target = RenderTargetID.Main,
            LayerDepth = depth,
        });
        entity.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        _built.Add(entity);
        return entity;
    }

    private Entity Label(Vector2 topLeft, string content, Color colour, float depth)
    {
        var entity = _world.CreateEntity();
        entity.Set(new EntityInfoComponent("TutorialSignText"));
        entity.Set(new TransformComponent(topLeft));
        entity.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.Main,
            LayerDepth = depth,
            TextContent = content,
            Font = _font,
            Color = colour,
            Scale = TextScale,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        // Main-target TEXT must declare its own visibility: CullingSystem derives that from
        // SpriteInfoComponent bounds, which text does not have, so it would never be tagged and never draw.
        entity.Set<VisibleComponent>();
        _built.Add(entity);
        return entity;
    }

    /// <summary>
    /// Animates whichever station is being demanded. Nothing ticks while nothing is: the signs are built once
    /// and are static until a nudge arrives.
    ///
    /// <para>Every frame of a nudge REPLACES the offset from the home position rather than accumulating one,
    /// which is what lets the sign snap back to its row the moment the demand stops without anything having to
    /// remember that it moved.</para>
    /// </summary>
    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        foreach (var station in _stations.Values)
        {
            if (station.Nudge <= 0f) continue;
            station.Nudge -= state.Time;
            var settling = station.Nudge <= 0f;

            // PHASE COMES FROM THE WALL CLOCK, not from the countdown. The countdown is re-armed to its full
            // length every frame the demand stands, so using it as the phase left the sine argument almost
            // constant — the caption sat at a fixed offset and never moved, which looked like a misplaced
            // sign rather than an agitated one. Caught by reading the code back after a screenshot showed the
            // cap flashing correctly and the caption apparently just… off to one side.
            var shake = settling
                ? 0f
                : MathF.Round(MathF.Sin(state.TotalTime / ShakePeriod * MathF.Tau) * ShakePixels);
            foreach (var (entity, home) in station.Movable)
            {
                if (!entity.IsAlive) continue;
                ref var transform = ref entity.Get<TransformComponent>();
                transform.Position = home + new Vector2(shake, 0f);
            }

            var lit = !settling && MathF.Sin(state.TotalTime / FlashPeriod * MathF.Tau) > 0f;
            foreach (var face in station.Faces)
            {
                if (!face.IsAlive) continue;
                ref var sprite = ref face.Get<SpriteInfoComponent>();
                sprite.Color = lit ? Palette.TutorialKeyPressed : Palette.TutorialKeyFace;
            }
        }
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        Clear();
    }
}
