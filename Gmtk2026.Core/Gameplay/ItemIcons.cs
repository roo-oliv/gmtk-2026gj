using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Item icons, drawn as MESH geometry — no art files.
///
/// <para><b>Authored as tiny pixel grids rather than as triangles.</b> Each icon is eight strings of eight
/// characters; a filled cell becomes one quad. That is the same amount of geometry as hand-placing
/// triangles and enormously easier to read, edit and get right — and the result looks like the pixel art
/// the rest of the game is made of instead of like vector shapes wearing a costume.</para>
///
/// <para><b>Keyed by STAT, not by item name.</b> Two items that both raise sword damage share a blade
/// silhouette and differ by tier COLOUR, which is what makes a grid of twenty items scannable: shape tells
/// you what it does, brightness tells you how much. It also means adding an item needs no new art, only a
/// row in <c>Items</c>.</para>
///
/// <para>Swappable for real sprites later without touching the inventory: the grid asks for geometry inside a
/// rectangle, so a sprite path would replace this one call.</para>
/// </summary>
public static class ItemIcons
{
    /// <summary>Grid resolution. 8x8 to match the game's art grid.</summary>
    public const int Cells = 8;

    // '.' nothing · '#' body (tier colour) · '+' highlight · 'o' shadow
    private static readonly Dictionary<ItemStat, string[]> Patterns = new()
    {
        // A blade: point up, cross-guard, grip.
        [ItemStat.AttackDamage] =
        [
            "...++...",
            "...##...",
            "..+##...",
            "..###...",
            "..###...",
            ".ooooo..",
            "...oo...",
            "...oo...",
        ],
        // Lightning: swings per second.
        [ItemStat.AttackSpeed] =
        [
            "....++..",
            "...+##..",
            "..+##...",
            ".#####..",
            "...##+..",
            "..##+...",
            ".##+....",
            ".#......",
        ],
        // A lens: crit chance.
        [ItemStat.CritChance] =
        [
            "..####..",
            ".#++++#.",
            "#++##++#",
            "#+#oo#+#",
            "#+#oo#+#",
            "#++##++#",
            ".#++++#.",
            "..####..",
        ],
        // A starburst: crit damage.
        [ItemStat.CritDamage] =
        [
            "...#....",
            "#..#..#.",
            ".#+#+#..",
            "..+++...",
            "##+#+##.",
            "..+++...",
            ".#+#+#..",
            "#..#..#.",
        ],
        // A winged boot: move speed.
        [ItemStat.MoveSpeed] =
        [
            "........",
            "..++....",
            "..##....",
            "+.##....",
            "++###...",
            ".#####+.",
            ".oooooo.",
            "........",
        ],
        // A flask: heal speed.
        [ItemStat.HealSpeed] =
        [
            "..oo....",
            "..##....",
            ".####...",
            ".#++#...",
            "#++++#..",
            "#+##+#..",
            "#++++#..",
            ".####...",
        ],
        // A coin.
        [ItemStat.CoinGain] =
        [
            "..####..",
            ".#++++#.",
            "#+#++#+#",
            "#+#++#+#",
            "#+#++#+#",
            "#+#++#+#",
            ".#++++#.",
            "..####..",
        ],
        // A heart.
        [ItemStat.MaxHearts] =
        [
            ".##..##.",
            "#++##++#",
            "#++++++#",
            "#++++++#",
            ".#++++#.",
            "..#++#..",
            "...##...",
            "........",
        ],
        // A flame.
        [ItemStat.MaxFlames] =
        [
            "...#....",
            "..##....",
            "..###...",
            ".#+###..",
            ".#++##..",
            "#++++#..",
            "#+++##..",
            ".####...",
        ],
        // The two MULTIPLIER pools are the flat icon's own object shrunk into the lower-right corner with a
        // MULTIPLY SIGN read first, top-left: "× hearts", "× flames". The mark is what the stat is — these
        // are the only percentages over a pool of whole icons — and it is the same mark on both, so the two
        // pairs (flat, mult) are one family rather than four unrelated drawings.
        //
        // The object had to SHRINK for the mark to fit, and 5 cells wide is the floor for both: a heart needs
        // an odd width for its notch and point, and 6-wide-with-a-lit-interior reads as a BOWL (the lobes
        // stop being lobes). The mark is 3x3 for the same kind of reason — at 4x4 an × has a solid 2x2 middle
        // and reads as a bowtie — with a lit core so it still registers on the dimmest ranks (VeryRare's dark
        // green is the darkest body colour either of these items wears).
        [ItemStat.HeartsMult] =
        [
            "#.#.....",
            ".+......",
            "#.#.....",
            "...##.##",
            "...#+++#",
            "...#+++#",
            "....###.",
            ".....#..",
        ],
        // The same mark over a small flame. It leans the other way from the big one on purpose: two drawings
        // of one substance, not the same drawing at two sizes.
        [ItemStat.FlamesMult] =
        [
            "#.#.....",
            ".+......",
            "#.#...#.",
            ".....##.",
            "....###.",
            "...#+###",
            "...#++##",
            "....###.",
        ],
        // Specks going round a core: the halo. The core is the same tapered blob the flame icon uses, so
        // the two read as the same substance doing two different jobs.
        [ItemStat.OrbitFire] =
        [
            "..#..#..",
            ".#....#.",
            "#..++..#",
            "...##...",
            "...##...",
            "#..++..#",
            ".#....#.",
            "..#..#..",
        ],
        // A dart with two specks of tail: something thrown that is still going.
        [ItemStat.Seeker] =
        [
            "........",
            ".....#..",
            "o...##+.",
            ".o#####+",
            ".o#####+",
            "o...##+.",
            ".....#..",
            "........",
        ],
        // A wand: rod up to a spark. Deliberately DIAGONAL — the blade (attack damage) is upright and the
        // two must not be one shape at icon size.
        [ItemStat.SpellDamage] =
        [
            "......#.",
            ".....#+#",
            "......#.",
            "....##..",
            "...##...",
            "..##....",
            ".##.....",
            "oo......",
        ],
        // A shield. The one item in the table that protects rather than improves, so it gets the one
        // silhouette everybody already reads as protection.
        [ItemStat.DeathWard] =
        [
            ".######.",
            "#++++++#",
            "#++##++#",
            "#++##++#",
            "#o####o#",
            ".#+##+#.",
            "..#++#..",
            "...##...",
        ],
    };

    /// <summary>
    /// Appends one icon's triangles, fitted inside <paramref name="bounds"/>.
    ///
    /// <para>Cell size is FLOORED to a whole number of pixels and the result is centred, so an icon never
    /// lands on half pixels — the same rule the rest of the game's art follows. A bounds too small for
    /// <see cref="Cells"/> pixels draws nothing rather than a smear.</para>
    /// </summary>
    public static void Append(List<VertexPositionColor> vertices, List<int> indices, Rectangle bounds,
        ItemDef item, float alpha = 1f)
    {
        if (!Patterns.TryGetValue(item.Stat, out var rows)) return;

        var cell = (int)(MathHelper.Min(bounds.Width, bounds.Height) / (float)Cells);
        if (cell < 1) return;
        var size = cell * Cells;
        var originX = bounds.X + (bounds.Width - size) / 2;
        var originY = bounds.Y + (bounds.Height - size) / 2;

        var rank = Items.RankColor(item.Rank);
        var body = rank * alpha;
        var highlight = Lighten(rank, 0.45f) * alpha;
        var shadow = Darken(rank, 0.45f) * alpha;

        for (var row = 0; row < rows.Length && row < Cells; row++)
        {
            var line = rows[row];
            for (var col = 0; col < line.Length && col < Cells; col++)
            {
                var colour = line[col] switch
                {
                    '#' => body,
                    '+' => highlight,
                    'o' => shadow,
                    _ => (Color?)null,
                };
                if (colour == null) continue;
                Quad(vertices, indices,
                    new Rectangle(originX + col * cell, originY + row * cell, cell, cell), colour.Value);
            }
        }
    }

    /// <summary>Two triangles over a rectangle, in absolute HUD pixels.</summary>
    public static void Quad(List<VertexPositionColor> vertices, List<int> indices, Rectangle r, Color c)
    {
        var start = vertices.Count;
        vertices.Add(new VertexPositionColor(new Vector3(r.Left, r.Top, 0), c));
        vertices.Add(new VertexPositionColor(new Vector3(r.Right, r.Top, 0), c));
        vertices.Add(new VertexPositionColor(new Vector3(r.Right, r.Bottom, 0), c));
        vertices.Add(new VertexPositionColor(new Vector3(r.Left, r.Bottom, 0), c));
        indices.Add(start); indices.Add(start + 1); indices.Add(start + 2);
        indices.Add(start); indices.Add(start + 2); indices.Add(start + 3);
    }

    private static Color Lighten(Color c, float t) => new(
        (int)(c.R + (255 - c.R) * t), (int)(c.G + (255 - c.G) * t), (int)(c.B + (255 - c.B) * t), c.A);

    private static Color Darken(Color c, float t) => new(
        (int)(c.R * (1f - t)), (int)(c.G * (1f - t)), (int)(c.B * (1f - t)), c.A);
}
