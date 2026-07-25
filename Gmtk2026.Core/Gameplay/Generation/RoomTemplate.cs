using System;
using System.Collections.Generic;

namespace Gmtk2026.Gameplay.Generation;

/// <summary>Which edge of a template a connector sits on.</summary>
public enum Side { Left, Right, Top, Bottom }

/// <summary>
/// A door the generator may open. <see cref="Offset"/> is in CELLS along the side (from the
/// template's left/top edge) and <see cref="Span"/> is the opening's size — the corridor punched
/// through the template's wall.
///
/// <para>A connector is a RANGE, not a point: the generator slides a template inside its slot to make
/// two facing connectors line up exactly, and <see cref="Slack"/> is how far this one may travel while
/// still being a sensible door (a floor-level opening cannot slide up into the ceiling). That slack is
/// what makes differently-shaped layouts fit together like puzzle pieces instead of needing identical
/// door positions.</para>
/// </summary>
public readonly record struct Connector(Side Side, int Offset, int Span, int Slack = 0);

/// <summary>What inspecting a layout found: unreachable floor, and the design rules it breaks.</summary>
public readonly record struct TemplateVerdict(int Unreachable, DesignReport Design)
{
    /// <summary>-1 unreachable means "no usable entrance" — a different bug from a stranded shelf.</summary>
    public bool Ok => Unreachable == 0 && Design.Clean;
}

/// <summary>
/// A stocked room layout: a fully enclosed box of cells plus the connectors the generator may open.
///
/// <para><b>Authored coarse, built fine.</b> Rows are ASCII at <see cref="BlockCells"/> cells per
/// character, so a 96x64-cell room is 24x16 characters — small enough to read and edit as a shape in
/// source, while the world it builds is still on the 8px grid. Characters: <c>#</c> a solid 4x4 block,
/// <c>.</c> open, <c>~</c> lava and <c>,</c> water in the block's bottom two cells (a pool, sitting in
/// a basin the surrounding floor recesses around). The border is expected to be solid — the room is a
/// closed box and the generator opens exactly the connectors it uses, which is what keeps the world
/// sealed no matter which pieces get stitched.</para>
///
/// <para><b>Everything is a whole block, on purpose.</b> There is no thin-shelf glyph: a platform is a
/// 4-cell-thick block like the ground it grows out of, which is what makes the terrain read as terrain
/// instead of as a stack of ledges — and it satisfies <see cref="DesignLimits.MinSolidRun"/> by
/// construction rather than by inspection.</para>
///
/// <para><b>The authoring rule that follows from the jump</b> (<see cref="Inspect"/> enforces both
/// halves): a climb step is ONE tier up — 2 character rows, 8 cells, inside the ~10-cell jump — and
/// tiers <b>never sit above one another</b>. Staggering each tier past the end of the one below leaves
/// the whole column above it open, so every surface has room to jump from; two overlapping tiers 8
/// cells apart would leave 4 cells of air, which is the "platforms right on top of each other" that
/// the design rules exist to catch. The lowest tier is always attached to the floor (a step, not a
/// floating slab), because a slab one tier over the ground leaves that same unusable 4-cell gap.</para>
/// </summary>
public sealed class RoomTemplate
{
    /// <summary>Cells per authored character. 4 keeps a 96x64 room to 24x16 characters — and makes the
    /// thinnest possible mass 4 cells, comfortably over <see cref="DesignLimits.MinSolidRun"/>.</summary>
    public const int BlockCells = 4;

    /// <summary>Cells of liquid in a <c>~</c>/<c>,</c> block, measured from the block's bottom. ONE, on
    /// purpose: the adve pack draws lava and water as a SURFACE (a wavy line with transparency under it),
    /// so stacking two rows of it draws two stripes with a gap between them rather than a filled pool.
    /// One row of liquid at the bottom of a three-cell recess is what reads as a pit with something in
    /// it — and the pit is the template's own floor block, so it costs no extra geometry.</summary>
    public const int PoolCells = 1;

    public string Name { get; init; } = "room";

    /// <summary>Size in SLOTS, so a wide hall can claim two lattice slots and read as one big area.</summary>
    public int SlotsWide { get; init; } = 1;
    public int SlotsTall { get; init; } = 1;

    public string[] Rows { get; init; } = Array.Empty<string>();
    public IReadOnlyList<Connector> Connectors { get; init; } = Array.Empty<Connector>();

    /// <summary>Weight in the random pick (higher = more common).</summary>
    public int Weight { get; init; } = 1;

    /// <summary>Whether this layout is a candidate for the boss arena (open, few platforms).</summary>
    public bool IsArena { get; init; }

    public int WidthCells => (Rows.Length == 0 ? 0 : Rows[0].Length) * BlockCells;
    public int HeightCells => Rows.Length * BlockCells;

    /// <summary>Connectors on one side.</summary>
    public IEnumerable<Connector> On(Side side)
    {
        foreach (var connector in Connectors)
            if (connector.Side == side) yield return connector;
    }

    /// <summary>
    /// Stamps this template's cells into a world at <paramref name="originX"/>,
    /// <paramref name="originY"/> through <paramref name="paint"/> (cell x, y, value) — rock uses
    /// <paramref name="flavor"/>, the pools their own values.
    /// </summary>
    public void Stamp(int originX, int originY, byte flavor, byte lavaValue, byte waterValue,
        Action<int, int, byte> paint)
    {
        for (var row = 0; row < Rows.Length; row++)
        for (var col = 0; col < Rows[row].Length; col++)
        {
            var glyph = Rows[row][col];
            var x0 = originX + col * BlockCells;
            var y0 = originY + row * BlockCells;

            switch (glyph)
            {
                case '#':
                    for (var dx = 0; dx < BlockCells; dx++)
                    for (var dy = 0; dy < BlockCells; dy++)
                        paint(x0 + dx, y0 + dy, flavor);
                    break;
                case '~':
                case ',':
                {
                    var value = glyph == '~' ? lavaValue : waterValue;
                    for (var dx = 0; dx < BlockCells; dx++)
                    for (var dy = BlockCells - PoolCells; dy < BlockCells; dy++)
                        paint(x0 + dx, y0 + dy, value);
                    break;
                }
                // '.' and anything else: open.
            }
        }
    }

    /// <summary>
    /// Everything that can be checked about a layout without playing it: whether its own floor is
    /// jump-reachable from its own doors, and whether it breaks a design rule (thin slabs, squeezes,
    /// narrow aisles, surfaces with no headroom). Both are build-time numbers by design — a layout
    /// that fails here is a bug in the ASCII above, reported by name.
    /// </summary>
    public TemplateVerdict Inspect(float cellSize, JumpReachability.MoveSet moves, DesignLimits? limits = null)
    {
        var w = WidthCells;
        var h = HeightCells;
        var rock = new bool[w, h];
        Stamp(0, 0, 1, 7, 8, (x, y, value) =>
        {
            if (x >= 0 && y >= 0 && x < w && y < h) rock[x, y] = value == 1; // pools are not walls
        });

        bool Solid(int x, int y) => x < 0 || y < 0 || x >= w || y >= h || rock[x, y];

        // Entry points: the first standable cell a player would come to rest on after stepping (or
        // falling) through each connector. The probe starts just INSIDE the wall ring — the border is a
        // whole block thick, so cell 1 is still rock — and for a top/bottom door it scans the full
        // height, because arriving through a ceiling means falling until something catches you.
        var starts = new List<(int X, int Y)>();
        foreach (var connector in Connectors)
        for (var i = 0; i < connector.Span; i++)
        {
            var (x, y) = connector.Side switch
            {
                Side.Left => (BlockCells, connector.Offset + i),
                Side.Right => (w - 1 - BlockCells, connector.Offset + i),
                Side.Top => (connector.Offset + i, BlockCells),
                _ => (connector.Offset + i, h - 1 - BlockCells),
            };
            if (x < 0 || y < 0 || x >= w || y >= h) continue;
            for (var probe = y; probe < h - 1; probe++)
            {
                if (Solid(x, probe)) break; // ran into rock before finding footing
                if (!JumpReachability.IsStandable(Solid, x, probe, cellSize, moves)) continue;
                starts.Add((x, probe));
                break;
            }
        }

        var design = LevelDesignRules.Check(Solid, 0, 0, w - 1, h - 1, cellSize, moves, limits);
        if (starts.Count == 0) return new TemplateVerdict(-1, design);

        var reached = JumpReachability.Reachable(Solid, starts, cellSize, moves);
        var standable = JumpReachability.StandableCells(Solid, 1, 1, w - 2, h - 2, cellSize, moves);
        var unreachable = 0;
        foreach (var cell in standable)
            if (!reached.Contains(cell)) unreachable++;
        return new TemplateVerdict(unreachable, design);
    }

    // ── The stock ────────────────────────────────────────────────────────────────────────────────
    // 24x16 characters = 96x64 cells per slot (a 2-slot layout doubles one axis).
    //
    // Read a layout as a shape: the border is the room's shell, `#` masses grow out of the floor and
    // walls, and the diagonal of blocks is the climb. The conventions, all of them consequences of the
    // player's own numbers and all enforced by Inspect():
    //
    //   * The shell is ONE character thick. It looks — and is — far thicker than that in play: outside
    //     a room is unstamped bedrock, so a wall between two rooms is this block plus the slot's pad
    //     plus the neighbour's block.
    //   * The climb steps ONE tier (2 rows = 8 cells, inside the ~10-cell jump) and stays ADJACENT
    //     sideways. At an 8-cell rise the jump only carries ~8.8 cells horizontally, so tiers are
    //     staggered by exactly their own length: the gap from one tier's edge to the next is a cell.
    //   * Tiers never overlap the tier below unless they clear it by 4 rows. Two overlapping tiers a
    //     tier apart leave 4 cells of air — a pocket you can neither stand nor jump in, which is the
    //     "platforms right on top of each other" the rules exist to catch.
    //   * The lowest tier is ATTACHED to the floor (2 rows), for the same reason: a slab floating one
    //     tier over the ground leaves that same 4-cell crawlspace under it.
    //   * A pool (`~`/`,`) sits in the floor row, which makes it a recessed basin by construction:
    //     two cells of liquid with two cells of air over them, four cells below the walkway — a pit
    //     to fall into and hop out of, not a stripe painted on the ground.
    //
    // Doors: side connectors sit on the floor band so a tunnel between rooms is walkable; top and
    // bottom connectors are 12 cells wide and sit over the head and foot of the climb, so a shaft
    // between two rooms lands where the layout expects to be entered — and so a staircase in that
    // shaft can hold two 6-cell steps side by side, neither stacked on the other nor narrowing the
    // channel beside them below what a player can walk down.
    public static IReadOnlyList<RoomTemplate> Stock { get; } = new[]
    {
        new RoomTemplate
        {
            // A wide hall whose floor terraces up, left to right, to the right-hand ceiling door.
            Name = "hall", Weight = 4,
            Rows =
            [
                "########################",
                "#......................#",
                "#......................#",
                "#.................###..#",
                "#......................#",
                "#..............###.....#",
                "#......................#",
                "#...........###........#",
                "#......................#",
                "#........###...........#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#..###.................#",
                "#..###.................#",
                "########################",
            ],
            Connectors =
            [
                new Connector(Side.Left, 52, 8, Slack: 8), new Connector(Side.Right, 52, 8, Slack: 8),
                new Connector(Side.Top, 78, 12, Slack: 12), new Connector(Side.Bottom, 80, 12, Slack: 12),
            ],
        },
        new RoomTemplate
        {
            // The mirror of the hall, so two of them side by side make one long climb either way.
            Name = "terraces", Weight = 3,
            Rows =
            [
                "########################",
                "#......................#",
                "#......................#",
                "#..###.................#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#........###...........#",
                "#......................#",
                "#...........###........#",
                "#......................#",
                "#..............###.....#",
                "#......................#",
                "#.................###..#",
                "#.................###..#",
                "########################",
            ],
            Connectors =
            [
                new Connector(Side.Left, 52, 8, Slack: 8), new Connector(Side.Right, 52, 8, Slack: 8),
                new Connector(Side.Top, 18, 12, Slack: 12), new Connector(Side.Bottom, 4, 12, Slack: 12),
            ],
        },
        new RoomTemplate
        {
            // A hill of thick ground in the middle with a shoulder each side, and a zigzag of blocks
            // up the left wall. The ground line rises and falls instead of being one flat slab.
            Name = "caves", Weight = 3,
            Rows =
            [
                "########################",
                "#......................#",
                "#......................#",
                "#........###...........#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#..###.................#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#.........####.........#",
                "#.........####.........#",
                "#.....############.....#",
                "#.....############.....#",
                "########################",
            ],
            Connectors =
            [
                new Connector(Side.Left, 52, 8, Slack: 8), new Connector(Side.Right, 52, 8, Slack: 8),
                new Connector(Side.Top, 42, 12, Slack: 12), new Connector(Side.Bottom, 76, 12, Slack: 12),
            ],
        },
        new RoomTemplate
        {
            // A water basin sunk into the floor: contextual decoration that is also level design, since
            // it splits the walkable floor into two approaches and something to climb out of.
            Name = "basin", Weight = 2,
            Rows =
            [
                "########################",
                "#......................#",
                "#......................#",
                "#.................###..#",
                "#......................#",
                "#..............###.....#",
                "#......................#",
                "#...........###........#",
                "#......................#",
                "#........###...........#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#..###.................#",
                "#..###.................#",
                "########,,,,,,##########",
            ],
            Connectors =
            [
                new Connector(Side.Left, 52, 8, Slack: 8), new Connector(Side.Right, 52, 8, Slack: 8),
                new Connector(Side.Top, 78, 12, Slack: 12), new Connector(Side.Bottom, 60, 12, Slack: 12),
            ],
        },
        new RoomTemplate
        {
            // The same idea in the hot half of the world — a lava pit to go around, and the climb runs
            // right to left over it.
            Name = "forge", Weight = 2,
            Rows =
            [
                "########################",
                "#......................#",
                "#......................#",
                "#..###.................#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#........###...........#",
                "#......................#",
                "#...........###........#",
                "#......................#",
                "#..............###.....#",
                "#......................#",
                "#.................###..#",
                "#.................###..#",
                "##########~~~~~~########",
            ],
            Connectors =
            [
                new Connector(Side.Left, 52, 8, Slack: 8), new Connector(Side.Right, 52, 8, Slack: 8),
                new Connector(Side.Top, 18, 12, Slack: 12), new Connector(Side.Bottom, 20, 12, Slack: 12),
            ],
        },
        new RoomTemplate
        {
            // The boss arena: an open middle to fight in, terraces up both flanks, and a plateau over
            // the centre so the fight has high ground.
            Name = "arena", Weight = 1, IsArena = true,
            Rows =
            [
                "########################",
                "#......................#",
                "#......................#",
                "#..............###.....#",
                "#......................#",
                "#.................###..#",
                "#......................#",
                "#..............###.....#",
                "#......................#",
                "#.........####.........#",
                "#......................#",
                "#.....###......###.....#",
                "#......................#",
                "#..###............###..#",
                "#..###............###..#",
                "########################",
            ],
            Connectors =
            [
                new Connector(Side.Left, 52, 8, Slack: 8), new Connector(Side.Right, 52, 8, Slack: 8),
                new Connector(Side.Top, 66, 12, Slack: 12), new Connector(Side.Bottom, 80, 12, Slack: 12),
            ],
        },
        new RoomTemplate
        {
            // Two slots wide: one big area with a climb at each end and a plateau between them — the
            // widest run of open floor in the world, and the "bigger rooms" of the brief.
            Name = "gallery", Weight = 2, SlotsWide = 2,
            Rows =
            [
                "################################################",
                "#..............................................#",
                "#..............................................#",
                "#.................###.....................###..#",
                "#..............................................#",
                "#..............###.....................###.....#",
                "#..............................................#",
                "#...........###.....................###........#",
                "#..............................................#",
                "#........###.....................###...........#",
                "#..............................................#",
                "#.....###.....................###..............#",
                "#..............................................#",
                "#..###..............#####..###.................#",
                "#..###..............#####..###.................#",
                "################################################",
            ],
            Connectors =
            [
                new Connector(Side.Left, 52, 8, Slack: 8), new Connector(Side.Right, 52, 8, Slack: 8),
                new Connector(Side.Top, 78, 12, Slack: 12), new Connector(Side.Bottom, 176, 12, Slack: 12),
            ],
        },
        new RoomTemplate
        {
            // Two slots tall: a proper shaft. The climb SPIRALS — right along the bottom, back left above
            // it, right again — and each leg clears the one under it by four rows, so the overlap that
            // would squeeze a player never happens.
            Name = "well", Weight = 2, SlotsTall = 2,
            Rows =
            [
                "########################",
                "#......................#",
                "#......................#",
                "#...........###........#",
                "#......................#",
                "#........###...........#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#..###.................#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#........###...........#",
                "#......................#",
                "#...........###........#",
                "#......................#",
                "#..............###.....#",
                "#......................#",
                "#.................###..#",
                "#......................#",
                "#..............###.....#",
                "#......................#",
                "#...........###........#",
                "#......................#",
                "#........###...........#",
                "#......................#",
                "#.....###..............#",
                "#......................#",
                "#..###.................#",
                "#..###.................#",
                "########################",
            ],
            Connectors =
            [
                new Connector(Side.Left, 116, 8, Slack: 8), new Connector(Side.Right, 116, 8, Slack: 8),
                new Connector(Side.Top, 54, 12, Slack: 12), new Connector(Side.Bottom, 76, 12, Slack: 12),
            ],
        },
    };
}
