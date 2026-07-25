using System;

namespace Gmtk2026.Gameplay.Generation;

/// <summary>
/// Every dial of the generated world in one place — the lattice the room LAYOUTS are stitched into,
/// how they are allowed to slide to meet each other, the breathing room every placement must respect,
/// and what each biome is made of down to its litter.
///
/// <para><b>The world is assembled from stocked layouts</b> (<see cref="RoomTemplate"/>), not carved
/// from noise: the world starts as solid bedrock, each slot's layout is stamped into it as a closed
/// box, and only the connectors actually used get opened. Enclosure is therefore structural — space
/// that was not deliberately opened is rock — and every room is a shape someone designed. A layout
/// may span several slots, which is where the bigger areas come from.</para>
///
/// <para>The numbers below respect the player's reach: the full-hold jump clears ~10 cells, so
/// <see cref="LedgeSpacing"/> is 8; layouts author their tiers two block-rows (8 cells) apart for the
/// same reason. Nothing here is trusted — <c>JumpReachability</c> proves the climb and
/// <see cref="Design"/> proves the room to move in.</para>
/// </summary>
public sealed class WorldSpec
{
    /// <summary>Cell size in pixels — the adve pack's 8px grid, same as the painted arena.</summary>
    public int CellSize = 8;

    // ── The slot lattice ────────────────────────────────────────────────────────────────────────
    // A slot is one 1x1 room LAYOUT (96x64 cells, from RoomTemplate's 24x16 characters) plus SlotPad
    // cells of slide room. The slide is what lets a layout be nudged until its door lines up exactly
    // with the neighbour's — the whole point of authoring connectors as ranges.
    public int Cols = 8;
    public int Rows = 4;
    public int SlotPad = 12;

    /// <summary>Cells of bedrock kept between two vertically stacked rooms. The Z-corridor between them
    /// runs its landing there — walking on the lower room's own ceiling block — so this is the one
    /// number that decides whether a vertical passage has room to dogleg or the two rooms are welded
    /// together with nowhere to put one.</summary>
    public int VerticalBand = 12;

    public int SlotWidth => 24 * RoomTemplate.BlockCells + SlotPad;   // 96 + pad
    public int SlotHeight => 16 * RoomTemplate.BlockCells + SlotPad;  // 64 + pad

    /// <summary>Solid bedrock kept around the whole world, so nothing that gets loose can leave it.</summary>
    public int FrameThickness = 8;

    public int WidthCells => Cols * SlotWidth + FrameThickness * 2;
    public int HeightCells => Rows * SlotHeight + FrameThickness * 2;

    // ── Stitching ───────────────────────────────────────────────────────────────────────────────
    /// <summary>Extra connections beyond the spanning tree, as a fraction of it — loops, so the world
    /// is not a tree you must backtrack through.</summary>
    public float ExtraEdgeFraction = 0.35f;

    /// <summary>Cells between climbing steps in a shaft or a repair staircase. The full-hold jump clears
    /// ~10 cells, so 8 leaves margin for a player who does not hold it perfectly.</summary>
    public int LedgeSpacing = 8;

    /// <summary>Cells of thickness for a step the generator paints. Same as a template's block, because
    /// a step IS terrain: a 2-cell shelf reads as scaffolding and breaks
    /// <see cref="DesignLimits.MinSolidRun"/>.</summary>
    public int LedgeThickness = 4;

    /// <summary>How many times the generator may ladder unreachable rooms and re-run the jump check
    /// before giving up and reporting.</summary>
    public int RepairPasses = 8;

    /// <summary>Passes of the slab-erode / pocket-fill tidy-up after the corridors are cut. Two is
    /// enough in practice: eroding a sliver can expose one more, and filling a pocket never makes
    /// another.</summary>
    public int CleanupPasses = 3;

    /// <summary>The placement rules every layout and every generated step must respect — the
    /// breathing-room contract (see <see cref="LevelDesignRules"/>).</summary>
    public DesignLimits Design = DesignLimits.Default;

    /// <summary>Whether to audit the finished world against <see cref="Design"/>. On by default: it is
    /// one pass over the cells, and it is the only thing standing between a rule and a hope.</summary>
    public bool AuditDesign = true;

    // ── Population ──────────────────────────────────────────────────────────────────────────────
    public int MinEnemiesPerRoom = 8;
    public int MaxEnemiesPerRoom = 14;

    /// <summary>Cells around the player spawn kept clear of enemies — a little over one screen-half at
    /// zoom 2, so a run starts with something to walk toward rather than something already touching you.</summary>
    public int SpawnSafeCells = 26;

    /// <summary>Chest CANDIDATE spots per room — <c>ChestSystem</c> deals 3 high / 5 medium / 10 low
    /// across all candidates each run, so a surplus just means more possible placements.</summary>
    public int ChestSpotsPerRoom = 1;

    // ── Decoration ──────────────────────────────────────────────────────────────────────────────
    // Contextual, not sprinkled: each chance below is rolled only on a cell that already QUALIFIES
    // (an overhang, a standable floor, a wall face), so the density dials never put a mushroom in
    // mid-air. The per-room cap is what keeps the entity count of a 6400x2400px world sane.
    public int MaxDecorPerRoom = 26;
    public float FringeChance = 0.16f;
    public float PropChance = 0.10f;
    public float TorchChance = 0.05f;

    /// <summary>Chance a room gets a fall of water or lava at all, when it has a column for one.</summary>
    public float FallChance = 0.5f;

    /// <summary>Shortest drop worth drawing as a fall (cells) — under this it reads as a smear.</summary>
    public int MinFallCells = 5;

    /// <summary>The biome bands, left to right. Each slot takes its column's band (with a little
    /// jitter at the seams), painting its layout in that flavor, drawing its enemies from that table
    /// and its decoration from its own props — so crossing the world crosses biomes.</summary>
    public BiomeSpec[] Biomes = BiomeSpec.Default;
}

/// <summary>One biome: which terrain flavor its rock is painted with (a <c>TilePaintValue.Id</c>
/// from <c>GameplayLayers.CreateTileGrid</c>), how its enemy population is weighted, and what it
/// looks like up close.
///
/// <para>The decoration fields address the adve sheet by 8px CELL (column, row) — see
/// <c>tools/build-adve-sheets.py</c> for the layout. Each terrain block in that pack comes with its
/// own hanging fringe on the row under its 5x5 frame (dirt drips, moss creepers, snow icicles), which
/// is why <see cref="FringeRow"/> tracks <see cref="Flavor"/>; the stone/dark/copper blocks have none,
/// and those biomes light themselves with torches instead.</para>
/// </summary>
public sealed class BiomeSpec
{
    public string Name = "Biome";

    /// <summary>Paint value id: 1 Dirt, 2 Moss, 3 Stone, 4 Dark, 5 Snow, 6 Copper.</summary>
    public byte Flavor = 1;

    /// <summary>Enemy kind weights — the bestiary's names ("skeleton", "skull"; see
    /// <c>EnemyKind</c>). A biome that leans one way is the biome's character: the Grove is thick with
    /// skulls, the Deep is a bone yard.</summary>
    public (string Kind, int Weight)[] Enemies = Array.Empty<(string, int)>();

    /// <summary>Lattice columns this band covers (inclusive).</summary>
    public int FirstCol;
    public int LastCol;

    /// <summary>Sheet row of this rock's hanging fringe, or -1 when its flavor has none.</summary>
    public int FringeRow = -1;

    /// <summary>Sheet columns of that fringe row that actually carry art.</summary>
    public int[] FringeCols = Array.Empty<int>();

    /// <summary>Small things that sit on this biome's floor (sheet column, row).</summary>
    public (int Col, int Row)[] Props = Array.Empty<(int, int)>();

    /// <summary>Whether wall torches belong here — the biomes with no light of their own.</summary>
    public bool Torches;

    /// <summary>Whether this biome's falls are lava rather than water.</summary>
    public bool HotFalls;

    public static BiomeSpec[] Default =>
    [
        new()
        {
            Name = "Grove", Flavor = 2, FirstCol = 0, LastCol = 1,
            Enemies = [("skeleton", 3), ("skull", 3)],
            FringeRow = 13, FringeCols = [2, 3, 4],
            Props = [(2, 7), (3, 7), (4, 7), (2, 0), (5, 0)], // grass, flower, bush, sprig, mushroom
        },
        new()
        {
            Name = "Hollow", Flavor = 1, FirstCol = 2, LastCol = 3,
            Enemies = [("skeleton", 4), ("skull", 2)],
            FringeRow = 6, FringeCols = [1, 2],
            Props = [(1, 0), (4, 0), (5, 0)], // sprig, pebbles, mushroom
        },
        new()
        {
            // The middle band is the hard one — the boss room lives here, and it is lit by fire.
            Name = "Foundry", Flavor = 6, FirstCol = 4, LastCol = 4,
            Enemies = [("skeleton", 3), ("skull", 3)],
            Props = [(21, 8), (4, 0)], // pot, pebbles
            Torches = true, HotFalls = true,
        },
        new()
        {
            Name = "Deep", Flavor = 4, FirstCol = 5, LastCol = 6,
            Enemies = [("skeleton", 2), ("skull", 4)],
            Props = [(4, 0), (21, 8)], // pebbles, pot
            Torches = true, HotFalls = true,
        },
        new()
        {
            Name = "Frost", Flavor = 5, FirstCol = 7, LastCol = 7,
            Enemies = [("skeleton", 3), ("skull", 2)],
            FringeRow = 20, FringeCols = [2, 3],
            Props = [(2, 14), (3, 14), (4, 0)], // candy cane, pine, pebbles
        },
    ];
}
