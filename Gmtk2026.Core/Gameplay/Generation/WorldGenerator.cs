using System;
using System.Collections.Generic;
using System.Text;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Generation;

/// <summary>What a marker the generator placed is for — the game reads these back as
/// <c>gmtk.*</c> marker entities (<c>WorldGenSystem</c> builds them).</summary>
public enum WorldMarkerKind
{
    /// <summary>Not a marker — the zero value, so a failed lookup is never mistaken for a spawn.</summary>
    None = 0,
    PlayerSpawn,
    Exit,
    ChestSpot,
    Enemy,

    /// <summary>The tutorial room's ceiling plate — solid from above, passable from below
    /// (<c>CollisionLayers.OneWay</c>). <c>Kind</c> carries its width in cells.</summary>
    OneWayPlatform,

    /// <summary>A blue flame laid out in the tutorial room for the player to collect and heal with.</summary>
    TutorialFlame,

    /// <summary>A keyboard-key sign on the tutorial wall. <c>Kind</c> carries the index into
    /// <c>TutorialLegend.Entries</c>.</summary>
    TutorialKey,

    /// <summary>A one-way plate that is NOT the exit — the lid over the tutorial's attack-down pit. Same
    /// collider as <see cref="OneWayPlatform"/>, and distinct from it for exactly one reason: the exit plate
    /// ARMS THE RUN when she gets above it, and a plate she walks over on the way there must not.</summary>
    OneWayLedge,

    /// <summary>A body already dead, laid on the tutorial floor to be smashed. <c>Kind</c> carries the
    /// <c>EnemyKind</c> whose remains to draw.</summary>
    TutorialCorpse,

    /// <summary>The heal gate: the line she cannot pass until she has bought a heart back. <c>Kind</c> carries
    /// its height in cells; the marker's cell is its TOP.</summary>
    HealGate,

    /// <summary>The Necromancer, one per world, standing on the boss room's floor. Not an
    /// <see cref="Enemy"/>: he is the world's exit condition, not part of its population.</summary>
    Necromancer,
}

/// <summary>One placed marker in CELL coordinates (the generator's whole world is cell space; the
/// system converts with the grid origin). <see cref="Kind"/> carries the enemy kind for
/// <see cref="WorldMarkerKind.Enemy"/>.</summary>
public readonly record struct WorldMarker(WorldMarkerKind Type, int CellX, int CellY, string Kind = "");

/// <summary>
/// One placed decoration: a sprite from the terrain sheet at a cell, sized in cells. Deliberately
/// free of any engine type (sheet COLUMN/ROW, not a <c>Rectangle</c>) so the generator stays pure
/// data and testable headless — <c>WorldGenSystem</c> turns these into sprite entities on the decor
/// band, with no collider and no gameplay meaning.
/// </summary>
public readonly record struct WorldDecor(int CellX, int CellY, int SheetCol, int SheetRow, int Cols, int Rows);

/// <summary>A placed room: which layout, where it landed, and its role in the run.</summary>
public sealed class WorldRoom
{
    public RoomTemplate Template = null!;
    public int Col, Row;              // its anchor slot
    public int X0, Y0;                // top-left cell of the stamped template
    public BiomeSpec Biome = null!;
    public bool IsSpawn, IsExit, IsBoss;

    public int X1 => X0 + Template.WidthCells - 1;
    public int Y1 => Y0 + Template.HeightCells - 1;
    public int CentreX => (X0 + X1) / 2;
    public int CentreY => (Y0 + Y1) / 2;

    /// <summary>Cells inside the template's wall ring — where markers and checks belong.</summary>
    public (int X0, int Y0, int X1, int Y1) Interior =>
        (X0 + RoomTemplate.BlockCells, Y0 + RoomTemplate.BlockCells,
         X1 - RoomTemplate.BlockCells, Y1 - RoomTemplate.BlockCells);
}

/// <summary>The finished world: painted cells, the placed rooms, the markers, the decoration, and the
/// verdicts of the jump-reachability check and the design rules.</summary>
public sealed class GeneratedWorld
{
    public int Seed;
    public int WidthCells, HeightCells;
    public byte[,] Cells = new byte[0, 0];
    public List<WorldRoom> Rooms = new();
    public List<WorldMarker> Markers = new();
    public List<WorldDecor> Decor = new();
    public int PaintedCells;

    /// <summary>False when the JUMP check could not reach the exit or some room from the spawn — not
    /// "is the space connected" but "can the player's actual jump get there".</summary>
    public bool FullyConnected = true;
    public string ConnectivityReport = "";

    /// <summary>What the placement rules found in the finished layout (<see cref="LevelDesignRules"/>):
    /// squeezes, narrow aisles, surfaces with no headroom, thin slabs. Empty is the goal.</summary>
    public DesignReport Design = new();

    /// <summary>
    /// The first row of HAND-BUILT cells: the tutorial band, once it has been carved. No generator surgery
    /// may touch this row or anything below it.
    ///
    /// <para>It exists because the tidy-up pass is right about the generated world and wrong about this room.
    /// <c>Cleanup</c> erodes any solid run shorter than <c>MinSolidRun</c> — which is exactly what the exit
    /// shaft's staircase ledges ARE, single-cell slabs deliberately narrow enough to stand on and climb past.
    /// A repair pass whose region happened to reach down into the band quietly dissolved the whole staircase
    /// and turned the tutorial into a sealed box on most seeds. The band's shape is authored, so the fix is
    /// for the generator to keep its hands off rather than for the room to survive being tidied.</para>
    /// </summary>
    public int HandBuiltFromRow = int.MaxValue;
}

/// <summary>
/// The world generator: stocked room LAYOUTS stitched into a multi-biome world, verified with the
/// player's real jump, measured against the placement rules, and finally decorated in context.
///
/// <para><b>Puzzle pieces, not carved boxes.</b> Each slot takes a hand-authored
/// <see cref="RoomTemplate"/> — a closed layout with declared connectors — and a template may span
/// several slots, so the world gets genuinely big areas alongside small ones. Adjacent pieces are made
/// to FIT: a template SLIDES inside its slot (that is what <see cref="WorldSpec.SlotPad"/> is for)
/// until the door it is entered through lines up exactly with the door it is entered from, so the
/// corridor between them is a straight tunnel.</para>
///
/// <para><b>Then it is checked by JUMPING, not by flooding.</b> <see cref="JumpReachability"/> walks
/// and jumps the real controller arc from the spawn; the exit and every room's floor must be in the
/// reached set. That is what catches the passage that is simply too high for the jump — a flood fill
/// calls it connected and the player calls it a dead end.</para>
///
/// <para><b>And measured for BREATHING ROOM.</b> Every ledge this generator paints is offered to
/// <see cref="LevelDesignRules.CanPlacePlatform"/> first, because a repair ledge that lands three cells
/// over a room's own terrace produces exactly the pair of platforms-with-no-gap that has no business
/// existing; and the finished world is audited by <see cref="LevelDesignRules"/> so what is left is a
/// number in the log instead of a surprise in the level.</para>
/// </summary>
public sealed class WorldGenerator(WorldSpec spec)
{
    private const byte FrameFlavor = 3;   // Stone: bedrock, whatever biome it borders
    private const byte LavaValue = 7;
    private const byte WaterValue = 8;

    /// <summary>Terrain flavors (1-6) are rock; lava and water are crossable.</summary>
    private static bool Blocks(byte value) => value is >= 1 and <= 6;

    private readonly WorldSpec _spec = spec;
    private readonly JumpReachability.MoveSet _moves = JumpReachability.MoveSet.Default;

    private static bool _templatesValidated;

    /// <summary>
    /// Inspects every stocked layout ONCE per process and logs the verdict: a layout whose own floor is
    /// not reachable from its own doors, or that breaks a placement rule, is a bug in the layout — and
    /// this is where it should surface, at the authoring level, by name, rather than as a stranded room
    /// or a squeezed platform three seeds later.
    /// </summary>
    private void ValidateTemplates()
    {
        if (_templatesValidated) return;
        _templatesValidated = true;

        foreach (var template in RoomTemplate.Stock)
        {
            var verdict = template.Inspect(_spec.CellSize, _moves, _spec.Design);
            var size = $"{template.WidthCells}x{template.HeightCells}";
            if (verdict.Ok)
            {
                Logger.Debug($"[world] Layout '{template.Name}' ({size}): reachable from its doors, " +
                             "no rule broken.");
                continue;
            }
            if (verdict.Unreachable < 0)
                Logger.Error($"[world] Layout '{template.Name}' has no usable entrance — no standable cell " +
                             "inside any connector. Fix its connector offsets.");
            else if (verdict.Unreachable > 0)
                Logger.Warning($"[world] Layout '{template.Name}': {verdict.Unreachable} standable cell(s) " +
                               "are NOT jump-reachable from its doors — a shelf or pocket the player cannot use.");
            if (!verdict.Design.Clean)
                Logger.Warning($"[world] Layout '{template.Name}' breaks placement rules: " +
                               $"{verdict.Design.Summary()}");
        }
    }

    public GeneratedWorld Generate(int seed)
    {
        ValidateTemplates();
        var rng = new Random(seed);
        var w = _spec.WidthCells;
        var h = _spec.HeightCells;
        var world = new GeneratedWorld
        {
            Seed = seed,
            WidthCells = w,
            HeightCells = h,
            Cells = new byte[w, h],
        };

        // Everything starts as SOLID ROCK: layouts are stamped into it and corridors cut between them,
        // so enclosure is structural — unstamped space is rock, and the player can only ever be
        // somewhere that was deliberately opened.
        for (var x = 0; x < w; x++)
        for (var y = 0; y < h; y++)
            world.Cells[x, y] = FrameFlavor;

        var biomeOf = AssignBiomes(rng);
        var placements = PlaceRooms(world, rng, biomeOf);
        var edges = PositionAndConnect(world, rng, placements);
        StampRooms(world);
        var vertical = 0;
        foreach (var (a, b) in edges)
        {
            if (a.Col == b.Col) vertical++;
            CarveCorridor(world, a, b);
        }
        Logger.Debug($"[world] Stitched {edges.Count} corridor(s): {vertical} vertical, " +
                     $"{edges.Count - vertical} horizontal.");

        Cleanup(world);
        PlaceMarkers(world, rng);

        // THE TUTORIAL GOES IN BEFORE THE CHECKS, and that ordering is the fix for a bug that made most
        // seeds unwinnable.
        //
        // It used to be carved dead last, after everything had been verified — reasonable-sounding, because
        // the room is hand-shaped and breaks the placement rules on purpose. But carving it DELETES the
        // generator's spawn marker and installs its own, and she leaves the room through a shaft at the
        // world's CENTRE rather than at the bottom-left corner the generator spawns in. So every reachability
        // guarantee was about a spawn the player never starts from, and reachability is not symmetric.
        // Measured over 24 seeds once the check below existed: on 13 of them the exit was NOT reachable from
        // where the shaft actually comes out, and one seed opened into a 274-cell pocket. Verified from the
        // real spawn, the existing repair machinery — sliding the exit, then forcing passages into stranded
        // rooms — fixes all of that with no new code.
        var tutorial = TutorialRoom.Carve(world, _spec, FrameFlavor);
        VerifyAndRepair(world, tutorial);
        PlaceNecromancer(world);
        VerifyTutorial(world, tutorial);
        Decorate(world, rng);
        Audit(world);

        for (var x = 0; x < world.WidthCells; x++)
        for (var y = 0; y < world.HeightCells; y++)
            if (world.Cells[x, y] != 0) world.PaintedCells++;

        Logger.Info($"[world] Generated seed {seed}: {world.Rooms.Count} rooms " +
                    $"({string.Join(", ", RoomNames(world))}) over " +
                    $"{world.WidthCells}x{world.HeightCells} cells (incl. the tutorial band) " +
                    $"({world.WidthCells * _spec.CellSize}x{world.HeightCells * _spec.CellSize}px), " +
                    $"{world.PaintedCells} painted, " +
                    $"{world.Markers.Count} markers, {world.Decor.Count} decorations. Jump-reachability: " +
                    $"{(world.FullyConnected ? "OK — " : "INCOMPLETE — ")}{world.ConnectivityReport}. " +
                    $"Placement rules: {world.Design.Summary()}");
        return world;
    }

    private static IEnumerable<string> RoomNames(GeneratedWorld world)
    {
        var counts = new Dictionary<string, int>();
        foreach (var room in world.Rooms)
            counts[room.Template.Name] = counts.TryGetValue(room.Template.Name, out var n) ? n + 1 : 1;
        foreach (var (name, count) in counts) yield return $"{count}x{name}";
    }

    // ── Biomes ───────────────────────────────────────────────────────────────────────────────────

    private BiomeSpec[,] AssignBiomes(Random rng)
    {
        var map = new BiomeSpec[_spec.Cols, _spec.Rows];
        for (var c = 0; c < _spec.Cols; c++)
        {
            var band = BandFor(c);
            for (var r = 0; r < _spec.Rows; r++)
            {
                var biome = band;
                if (rng.NextDouble() < 0.25)
                {
                    var lean = c - band.FirstCol <= band.LastCol - c ? -1 : 1;
                    biome = BandFor(Math.Clamp(c + lean, 0, _spec.Cols - 1));
                }
                map[c, r] = biome;
            }
        }
        return map;
    }

    private BiomeSpec BandFor(int col)
    {
        foreach (var biome in _spec.Biomes)
            if (col >= biome.FirstCol && col <= biome.LastCol) return biome;
        return _spec.Biomes[^1];
    }

    // ── Placement ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Fills the slot lattice with layouts (a multi-slot layout claims its neighbours).
    /// Positions come later, when doors are matched.</summary>
    private WorldRoom[,] PlaceRooms(GeneratedWorld world, Random rng, BiomeSpec[,] biomeOf)
    {
        var placements = new WorldRoom[_spec.Cols, _spec.Rows];
        var bossSlot = (Col: _spec.Cols / 2, Row: _spec.Rows / 2);

        for (var r = 0; r < _spec.Rows; r++)
        for (var c = 0; c < _spec.Cols; c++)
        {
            if (placements[c, r] != null) continue;

            var isSpawn = c == 0 && r == _spec.Rows - 1;
            var isExit = c == _spec.Cols - 1 && r == 0;
            var isBoss = (c, r) == bossSlot;
            var template = PickTemplate(rng, placements, c, r, isBoss, isSpawn || isExit);

            var room = new WorldRoom
            {
                Template = template,
                Col = c,
                Row = r,
                Biome = biomeOf[c, r],
                IsSpawn = isSpawn,
                IsExit = isExit,
                IsBoss = isBoss,
            };
            for (var dc = 0; dc < template.SlotsWide; dc++)
            for (var dr = 0; dr < template.SlotsTall; dr++)
                placements[c + dc, r + dr] = room;
            world.Rooms.Add(room);
        }
        return placements;
    }

    /// <summary>A weighted pick that fits the free lattice — the boss slot takes an arena, and the
    /// spawn/exit slots stay single-slot so their markers land predictably.</summary>
    private RoomTemplate PickTemplate(Random rng, WorldRoom[,] placements, int col, int row,
        bool isBoss, bool singleSlotOnly)
    {
        var candidates = new List<RoomTemplate>();
        foreach (var template in RoomTemplate.Stock)
        {
            if (isBoss != template.IsArena) continue;
            if (singleSlotOnly && (template.SlotsWide > 1 || template.SlotsTall > 1)) continue;
            if (col + template.SlotsWide > _spec.Cols || row + template.SlotsTall > _spec.Rows) continue;
            var free = true;
            for (var dc = 0; dc < template.SlotsWide && free; dc++)
            for (var dr = 0; dr < template.SlotsTall && free; dr++)
                if (placements[col + dc, row + dr] != null) free = false;
            if (free) candidates.Add(template);
        }
        if (candidates.Count == 0)
            foreach (var template in RoomTemplate.Stock)
                if (template is { SlotsWide: 1, SlotsTall: 1 } && !template.IsArena) candidates.Add(template);

        var total = 0;
        foreach (var candidate in candidates) total += Math.Max(1, candidate.Weight);
        var roll = rng.Next(Math.Max(1, total));
        foreach (var candidate in candidates)
        {
            var weight = Math.Max(1, candidate.Weight);
            if (roll < weight) return candidate;
            roll -= weight;
        }
        return candidates[0];
    }

    /// <summary>
    /// Decides every room's exact position by MATCHING DOORS, and returns the pairs to carve. A BFS
    /// from the spawn room slides each neighbour inside its slot so the connector it is entered by
    /// lines up with the connector it is entered from.
    /// </summary>
    private List<(WorldRoom A, WorldRoom B)> PositionAndConnect(
        GeneratedWorld world, Random rng, WorldRoom[,] placements)
    {
        var edges = new List<(WorldRoom, WorldRoom)>();
        var positioned = new HashSet<WorldRoom>();
        var queue = new Queue<WorldRoom>();

        var start = placements[0, _spec.Rows - 1];
        Place(start, SlotOriginX(start.Col) + _spec.SlotPad / 2, SlotOriginY(start.Row) + _spec.SlotPad / 2);
        positioned.Add(start);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var room = queue.Dequeue();
            foreach (var (neighbour, side) in Neighbours(placements, room))
            {
                if (positioned.Contains(neighbour)) continue;

                var exit = FirstOn(room, side);
                var entry = FirstOn(neighbour, Opposite(side));
                if (exit == null || entry == null) continue;

                var slotX = SlotOriginX(neighbour.Col);
                var slotY = SlotOriginY(neighbour.Row);
                int x, y;
                if (side is Side.Left or Side.Right)
                {
                    // Slide vertically so the two doors sit at the same world Y.
                    var wantY = room.Y0 + exit.Value.Offset - entry.Value.Offset;
                    y = Math.Clamp(wantY, slotY, slotY + _spec.SlotPad);
                    x = side == Side.Right ? slotX : slotX + _spec.SlotPad;
                }
                else
                {
                    // A vertical pair does not slide to align doors — a ceiling door sits over the head
                    // of its layout's climb and a floor door over clear ground, and those are rarely the
                    // same column; the Z-corridor between them absorbs any horizontal offset instead.
                    // What it needs is a BAND to run its landing in, so the neighbour is placed to leave
                    // exactly VerticalBand cells of bedrock between the two rooms — the difference
                    // between a corridor with room to dogleg and two rooms welded together.
                    x = Math.Clamp(room.X0, slotX, slotX + _spec.SlotPad);
                    y = Math.Clamp(
                        side == Side.Bottom
                            ? room.Y1 + 1 + _spec.VerticalBand
                            : room.Y0 - _spec.VerticalBand - neighbour.Template.HeightCells,
                        slotY, slotY + _spec.SlotPad);
                }
                Place(neighbour, x, y);
                positioned.Add(neighbour);
                edges.Add((room, neighbour));
                queue.Enqueue(neighbour);
            }
        }

        // A room the BFS never reached (no matching door on the needed side) still has to exist
        // somewhere sane: centre it in its slot and join it to whichever neighbour shares a door.
        foreach (var room in world.Rooms)
        {
            if (positioned.Contains(room)) continue;
            Place(room, SlotOriginX(room.Col) + _spec.SlotPad / 2, SlotOriginY(room.Row) + _spec.SlotPad / 2);
            positioned.Add(room);
            foreach (var (neighbour, side) in Neighbours(placements, room))
            {
                if (FirstOn(room, side) == null || FirstOn(neighbour, Opposite(side)) == null) continue;
                edges.Add((room, neighbour));
                break;
            }
        }

        // Extra loops, so the world is a graph rather than a tree you must retrace.
        var extra = (int)(edges.Count * _spec.ExtraEdgeFraction);
        var joined = new HashSet<(WorldRoom, WorldRoom)>();
        foreach (var edge in edges) { joined.Add(edge); joined.Add((edge.Item2, edge.Item1)); }
        var guard = 0;
        while (extra > 0 && guard++ < 400)
        {
            var room = world.Rooms[rng.Next(world.Rooms.Count)];
            foreach (var (neighbour, side) in Neighbours(placements, room))
            {
                if (joined.Contains((room, neighbour))) continue;
                if (FirstOn(room, side) == null || FirstOn(neighbour, Opposite(side)) == null) continue;
                edges.Add((room, neighbour));
                joined.Add((room, neighbour));
                joined.Add((neighbour, room));
                extra--;
                break;
            }
        }
        return edges;

        void Place(WorldRoom room, int x, int y)
        {
            room.X0 = Math.Clamp(x, _spec.FrameThickness,
                Math.Max(_spec.FrameThickness, world.WidthCells - room.Template.WidthCells - _spec.FrameThickness));
            room.Y0 = Math.Clamp(y, _spec.FrameThickness,
                Math.Max(_spec.FrameThickness, world.HeightCells - room.Template.HeightCells - _spec.FrameThickness));
        }
    }

    private int SlotOriginX(int col) => _spec.FrameThickness + col * _spec.SlotWidth;
    private int SlotOriginY(int row) => _spec.FrameThickness + row * _spec.SlotHeight;

    private static Connector? FirstOn(WorldRoom room, Side side)
    {
        foreach (var connector in room.Template.On(side)) return connector;
        return null;
    }

    private static Side Opposite(Side side) => side switch
    {
        Side.Left => Side.Right,
        Side.Right => Side.Left,
        Side.Top => Side.Bottom,
        _ => Side.Top,
    };

    /// <summary>The distinct rooms adjacent to this one, with the side they lie on.</summary>
    private IEnumerable<(WorldRoom Room, Side Side)> Neighbours(WorldRoom[,] placements, WorldRoom room)
    {
        var seen = new HashSet<WorldRoom> { room };
        for (var dc = 0; dc < room.Template.SlotsWide; dc++)
        for (var dr = 0; dr < room.Template.SlotsTall; dr++)
        {
            var c = room.Col + dc;
            var r = room.Row + dr;
            var probes = new (int C, int R, Side Side)[]
            {
                (c - 1, r, Side.Left),
                (room.Col + room.Template.SlotsWide, r, Side.Right),
                (c, r - 1, Side.Top),
                (c, room.Row + room.Template.SlotsTall, Side.Bottom),
            };
            foreach (var (nc, nr, side) in probes)
            {
                if (nc < 0 || nr < 0 || nc >= _spec.Cols || nr >= _spec.Rows) continue;
                var neighbour = placements[nc, nr];
                if (neighbour == null || !seen.Add(neighbour)) continue;
                yield return (neighbour, side);
            }
        }
    }

    // ── Stamping and corridors ───────────────────────────────────────────────────────────────────

    private void StampRooms(GeneratedWorld world)
    {
        foreach (var room in world.Rooms)
        {
            for (var x = room.X0; x <= room.X1; x++)
            for (var y = room.Y0; y <= room.Y1; y++)
                if (Inside(world, x, y)) world.Cells[x, y] = 0;

            room.Template.Stamp(room.X0, room.Y0, room.Biome.Flavor, LavaValue, WaterValue, (x, y, value) =>
            {
                if (Inside(world, x, y)) world.Cells[x, y] = value;
            });
        }
    }

    /// <summary>
    /// Opens both doors and cuts the passage between them. Aligned doors give a straight tunnel; a
    /// leftover offset (the slide ran out) becomes a taller opening with a ledge under the drop, so the
    /// mismatch is a step or a jump instead of a wall.
    /// </summary>
    private void CarveCorridor(GeneratedWorld world, WorldRoom a, WorldRoom b)
    {
        var horizontal = Math.Abs(a.CentreX - b.CentreX) >= Math.Abs(a.CentreY - b.CentreY);
        if (horizontal)
        {
            var (left, right) = a.X0 <= b.X0 ? (a, b) : (b, a);
            var exit = FirstOn(left, Side.Right);
            var entry = FirstOn(right, Side.Left);
            if (exit == null || entry == null) return;

            var leftY = left.Y0 + exit.Value.Offset;
            var rightY = right.Y0 + entry.Value.Offset;
            var span = Math.Max(exit.Value.Span, entry.Value.Span);
            var top = Math.Min(leftY, rightY);
            var bottom = Math.Max(leftY, rightY) + span - 1;

            // Both doorways through their walls, then the tunnel spanning both door heights.
            Carve(world, left.X1 - RoomTemplate.BlockCells, leftY, left.X1, leftY + span - 1);
            Carve(world, right.X0, rightY, right.X0 + RoomTemplate.BlockCells, rightY + span - 1);
            Carve(world, left.X1, top, right.X0, bottom);

            // A floor along the tunnel when the doors differ in height, so the drop has something to
            // stand on and the climb back is a jump rather than a sheer face. Painted as a full-
            // thickness slab, not a shelf — and rule-checked like every other slab this generator
            // lays down, because a tunnel floor a few cells over a room's own terrace is the same
            // crowding bug wherever it comes from.
            if (leftY != rightY)
                TryLedge(world, left.X1, bottom + 1, right.X0, left.Biome.Flavor);
            return;
        }

        var (upper, lower) = a.Y0 <= b.Y0 ? (a, b) : (b, a);
        var exitDoor = FirstOn(upper, Side.Bottom);
        var entryDoor = FirstOn(lower, Side.Top);
        if (exitDoor == null || entryDoor == null) return;
        CarveShaft(world, upper, lower, exitDoor.Value, entryDoor.Value);
    }

    /// <summary>
    /// The passage between a room and the one under it, as a Z rather than a chasm.
    ///
    /// <para><b>Why a Z.</b> A ceiling door sits over the head of its layout's climb and a floor door
    /// over clear ground; in two different layouts those are rarely the same column, and sliding a room
    /// inside its slot can only close ~12 cells of that. Carving one shaft over the union of the two
    /// doors — the obvious thing, and what this used to do — cut openings up to 158 cells wide, which
    /// took out both rooms' floors and left the "shaft" unclimbable. So the passage doglegs instead:
    /// a leg down from the upper room's floor, a LANDING along the band between the rooms, and a hole
    /// through the lower room's ceiling wherever that door happens to be. Each leg is exactly one door
    /// wide, so both stay climbable, and the horizontal offset costs a short walk.</para>
    ///
    /// <para>The landing needs no floor built for it: the lower room's own ceiling block IS the floor,
    /// which is why the placement leaves a <see cref="WorldSpec.VerticalBand"/>-cell band there.</para>
    /// </summary>
    private void CarveShaft(GeneratedWorld world, WorldRoom upper, WorldRoom lower,
        Connector exitDoor, Connector entryDoor)
    {
        var ux = upper.X0 + exitDoor.Offset;
        var lx = lower.X0 + entryDoor.Offset;
        var landingSurface = lower.Y0 - 1;                                  // walk along the ceiling block
        var landingTop = Math.Max(lower.Y0 - _spec.VerticalBand, upper.Y1 + 1);

        // The hole through the lower room's ceiling, the landing along the band, and the leg up through
        // the upper room's floor.
        Carve(world, lx, lower.Y0, lx + entryDoor.Span - 1, lower.Y0 + RoomTemplate.BlockCells);
        Carve(world, Math.Min(ux, lx), landingTop,
            Math.Max(ux + exitDoor.Span, lx + entryDoor.Span) - 1, landingSurface);
        Carve(world, ux, upper.Y1 - RoomTemplate.BlockCells, ux + exitDoor.Span - 1, landingSurface);

        // One step inside the lower room, so its top tier reaches the ceiling hole — placed in whichever
        // half of the doorway is NOT over that tier (every layout offsets its ceiling door half a span
        // past the tier for exactly this reason), then the player hops out sideways onto the landing.
        Staircase(world, lx, lx + entryDoor.Span - 1,
            climbTop: landingSurface,
            climbBottom: lower.Y0 + RoomTemplate.BlockCells,
            lower.Biome.Flavor);

        // And the leg's own staircase, growing off the landing floor.
        Staircase(world, ux, ux + exitDoor.Span - 1,
            climbTop: upper.Y1,
            climbBottom: landingSurface,
            lower.Biome.Flavor,
            plinthFloorY: lower.Y0);
    }

    /// <summary>
    /// One staircase for a whole shaft: a step every <see cref="WorldSpec.LedgeSpacing"/> cells,
    /// alternating between the shaft's two HALVES so no step ever sits above another. That is the
    /// difference between a climbable shaft and a stack of platforms with 4 cells of air between them:
    /// staggered steps leave the entire column above each one open, so every step is somewhere the
    /// player can stand AND jump. Each step is offered to the placement rules first, so a staircase
    /// crossing a room's own terrain skips the steps that would crowd it instead of painting them.
    /// </summary>
    private void Staircase(GeneratedWorld world, int shaftX0, int shaftX1, int climbTop, int climbBottom,
        byte flavor, int? plinthFloorY = null)
    {
        var width = shaftX1 - shaftX0 + 1;
        // Each step takes HALF the shaft, so the free channel beside it is the other half — which is
        // why connectors are 12 cells wide: two 6-cell steps stack nothing and still leave an aisle
        // wide enough to walk, where two 4-cell steps in an 8-cell shaft would not.
        var half = Math.Max(_spec.Design.MinOpenWidth + 2, width / 2);
        var placed = 0;
        var skipped = 0;
        var right = true;
        var y = climbBottom;

        // A staircase rising off a FLOOR starts with a plinth: a step whose top is one jump above the
        // ground would otherwise float there with four cells of dead air beneath it — the same crowding
        // a layout avoids by growing its lowest tier out of the floor. The plinth does exactly that.
        if (plinthFloorY is { } floorY && y >= floorY - _spec.LedgeSpacing)
        {
            y = floorY - _spec.LedgeSpacing;
            if (TryLedge(world, shaftX0, y, Math.Min(shaftX1, shaftX0 + half - 1), flavor, floorY - 1))
            {
                placed++;
                y -= _spec.LedgeSpacing;
            }
        }

        for (; y > climbTop; y -= _spec.LedgeSpacing)
        {
            // Prefer the half that alternates, but take the other one when the rules refuse this one —
            // which is what happens when a room's own terrace sits under one side of the shaft. Trying
            // both is the difference between a climbable shaft and a staircase with a rung missing.
            if (TryHalf(right)) { right = !right; placed++; }
            else if (TryHalf(!right)) placed++;
            else skipped++;
            continue;

            bool TryHalf(bool useRight)
            {
                var lx = useRight ? Math.Max(shaftX0, shaftX1 - half + 1) : shaftX0;
                return TryLedge(world, lx, y, Math.Min(shaftX1, lx + half - 1), flavor);
            }
        }

        if (skipped > 0)
            Logger.Debug($"[world] Staircase at x{shaftX0}-{shaftX1}: {placed} step(s) placed, " +
                         $"{skipped} skipped to keep breathing room.");
    }

    /// <summary>Paints a climbing step ONLY where it will not crowd what is already there (the check
    /// that stops a repair ladder from landing a few cells over a room's own terrace). Returns whether
    /// it went down. <paramref name="bottom"/> overrides the default slab thickness — a plinth reaches
    /// all the way down to the floor it grows from.</summary>
    private bool TryLedge(GeneratedWorld world, int x0, int y, int x1, byte flavor, int? bottom = null)
    {
        var y1 = bottom ?? y + _spec.LedgeThickness - 1;
        if (y1 < y) return false;
        if (!LevelDesignRules.CanPlacePlatform(Solidity(world), x0, y, x1, y1, _spec.Design)) return false;
        Paint(world, x0, y, x1, y1, flavor);
        return true;
    }

    /// <summary>The world's "does this block the body" predicate — out of bounds reads as solid.</summary>
    private static Func<int, int, bool> Solidity(GeneratedWorld world) =>
        (x, y) => !Inside(world, x, y) || Blocks(world.Cells[x, y]);

    private static bool Inside(GeneratedWorld world, int x, int y) =>
        x >= 0 && y >= 0 && x < world.WidthCells && y < world.HeightCells;

    private void Carve(GeneratedWorld world, int x0, int y0, int x1, int y1)
    {
        var lo = _spec.FrameThickness;
        // Never into the hand-built band: see GeneratedWorld.HandBuiltFromRow.
        var floor = Math.Min(world.HeightCells - 1 - lo, world.HandBuiltFromRow - 1);
        for (var x = Math.Max(lo, x0); x <= Math.Min(world.WidthCells - 1 - lo, x1); x++)
        for (var y = Math.Max(lo, y0); y <= Math.Min(floor, y1); y++)
            world.Cells[x, y] = 0;
    }

    private void Paint(GeneratedWorld world, int x0, int y0, int x1, int y1, byte value)
    {
        var lo = _spec.FrameThickness;
        var floor = Math.Min(world.HeightCells - 1 - lo, world.HandBuiltFromRow - 1);
        for (var x = Math.Max(lo, x0); x <= Math.Min(world.WidthCells - 1 - lo, x1); x++)
        for (var y = Math.Max(lo, y0); y <= Math.Min(floor, y1); y++)
            world.Cells[x, y] = value;
    }

    // ── Cleanup ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Repairs what cutting corridors through authored rooms leaves behind. Layouts are clean on their
    /// own (<c>RoomTemplate.Inspect</c> proves it) and every slab is rule-checked before it is painted,
    /// but a doorway carved through one room's wall can still shave a neighbouring mass down to two
    /// cells, and a tunnel cut past a terrace can leave a one-cell slot of air over it. Both are cheap
    /// to fix and impossible to author away, so they are fixed here:
    ///
    /// <list type="bullet">
    ///   <item><b>Erode</b> a slab under <see cref="DesignLimits.MinSolidRun"/> thick in both axes —
    ///   it is a sliver, not terrain, and removing it can only open space up.</item>
    ///   <item><b>Fill</b> an open pocket under <see cref="DesignLimits.MinOpenHeight"/> tall — no body
    ///   fits in it, so it cannot be a passage, and filling it merges the two masses into the thick
    ///   shape the eye expects instead of a hairline crack.</item>
    /// </list>
    ///
    /// <para>Both tests are LOCAL (walk out a few cells), so this is a couple of cheap passes over the
    /// grid, and it runs BEFORE the reachability check — anything it removes that was load-bearing, the
    /// repair pass puts back properly.</para>
    /// </summary>
    private void Cleanup(GeneratedWorld world) =>
        Cleanup(world, 0, 0, world.WidthCells - 1, world.HeightCells - 1);

    /// <summary>The same tidy-up over one region — what a forced repair passage needs, without paying
    /// for a whole-world sweep per repair pass.</summary>
    private void Cleanup(GeneratedWorld world, int rx0, int ry0, int rx1, int ry1)
    {
        var lo = _spec.FrameThickness;
        var eroded = 0;
        var filled = 0;

        for (var pass = 0; pass < _spec.CleanupPasses; pass++)
        {
            var changed = 0;
            var solid = Solidity(world);

            var floor = Math.Min(world.HeightCells - 1 - lo, world.HandBuiltFromRow - 1);
            for (var x = Math.Max(lo, rx0); x <= Math.Min(world.WidthCells - 1 - lo, rx1); x++)
            for (var y = Math.Max(lo, ry0); y <= Math.Min(floor, ry1); y++)
            {
                var value = world.Cells[x, y];
                if (Blocks(value))
                {
                    if (Math.Min(Run(solid, x, y, 1, 0, true), Run(solid, x, y, 0, 1, true))
                        >= _spec.Design.MinSolidRun) continue;
                    world.Cells[x, y] = 0;
                    eroded++;
                    changed++;
                    continue;
                }
                if (value != 0) continue; // a pool is not a pocket
                // Too short for a body, or so narrow that a body could stand in it but not move: both
                // are dead space, and rock reads better than a hairline crack.
                if (Run(solid, x, y, 0, 1, false) >= _spec.Design.MinOpenHeight
                    && Run(solid, x, y, 1, 0, false) > _spec.Design.MinOpenWidth / 2) continue;
                world.Cells[x, y] = NearestRock(world, x, y);
                filled++;
                changed++;
            }

            if (changed == 0) break;
        }

        if (eroded + filled > 0)
            Logger.Debug($"[world] Cleanup: {eroded} sliver cell(s) eroded, {filled} dead pocket cell(s) " +
                         "filled — corridor cuts tidied up to the placement rules.");
    }

    /// <summary>Length of the run of same-kind cells through (<paramref name="x"/>,<paramref name="y"/>)
    /// along one axis, walked outwards only as far as the rules care about.</summary>
    private int Run(Func<int, int, bool> solid, int x, int y, int dx, int dy, bool wantSolid)
    {
        var limit = Math.Max(_spec.Design.MinSolidRun, _spec.Design.MinOpenHeight);
        var length = 1;
        for (var step = 1; step <= limit; step++)
        {
            if (solid(x + dx * step, y + dy * step) != wantSolid) break;
            length++;
        }
        for (var step = 1; step <= limit; step++)
        {
            if (solid(x - dx * step, y - dy * step) != wantSolid) break;
            length++;
        }
        return length;
    }

    /// <summary>A rock value from the immediate neighbourhood, so a filled pocket takes the flavor of
    /// the mass it joins rather than announcing itself in bedrock grey.</summary>
    private static byte NearestRock(GeneratedWorld world, int x, int y)
    {
        for (var radius = 1; radius <= 3; radius++)
        for (var dx = -radius; dx <= radius; dx++)
        for (var dy = -radius; dy <= radius; dy++)
        {
            if (!Inside(world, x + dx, y + dy)) continue;
            var value = world.Cells[x + dx, y + dy];
            if (Blocks(value)) return value;
        }
        return FrameFlavor;
    }

    // ── Markers ──────────────────────────────────────────────────────────────────────────────────

    private void PlaceMarkers(GeneratedWorld world, Random rng)
    {
        var solid = Solidity(world);

        foreach (var room in world.Rooms)
        {
            var (ix0, iy0, ix1, iy1) = room.Interior;
            var standable = JumpReachability.StandableCells(solid, ix0, iy0, ix1, iy1, _spec.CellSize, _moves);
            // A cell INSIDE a pool is standable — lava does not block the body, that is the whole point
            // of it being a hazard — so nothing that stands on the ground may be placed from that list:
            // the spawn marker landing in the lava is a player losing life on frame one.
            standable.RemoveAll(cell => world.Cells[cell.X, cell.Y] != 0);
            if (standable.Count == 0) continue;

            if (room.IsSpawn || room.IsExit)
            {
                // The room's FLOOR, near its middle — the lowest standable cell closest to the centre.
                // Taking the last of the sorted list instead (the lowest of the right-most column) is
                // how a spawn ends up on a shelf in a corner, or an exit in a pocket the player can see
                // and not reach.
                var floor = standable[0];
                foreach (var cell in standable)
                {
                    if (cell.Y < floor.Y) continue;
                    if (cell.Y == floor.Y &&
                        Math.Abs(cell.X - room.CentreX) >= Math.Abs(floor.X - room.CentreX)) continue;
                    floor = cell;
                }
                if (room.IsSpawn) world.Markers.Add(new WorldMarker(WorldMarkerKind.PlayerSpawn, floor.X, floor.Y));
                if (room.IsExit) world.Markers.Add(new WorldMarker(WorldMarkerKind.Exit, floor.X, floor.Y));
            }

            for (var i = 0; i < _spec.ChestSpotsPerRoom; i++)
            {
                var spot = standable[rng.Next(standable.Count)];
                world.Markers.Add(new WorldMarker(WorldMarkerKind.ChestSpot, spot.X, spot.Y));
            }

            var count = rng.Next(_spec.MinEnemiesPerRoom, _spec.MaxEnemiesPerRoom + 1);
            if (room.IsBoss) count += 4;
            for (var i = 0; i < count; i++)
            {
                var kind = PickEnemy(rng, room.Biome);
                if (kind == "skull")
                {
                    // A flier goes in the AIR: anywhere open in the room's upper reaches, since it
                    // floats to its post rather than standing on it.
                    var fx = rng.Next(ix0, ix1 + 1);
                    var fy = rng.Next(iy0, Math.Max(iy0 + 1, iy1 - 6));
                    if (!Blocks(world.Cells[fx, fy]))
                        world.Markers.Add(new WorldMarker(WorldMarkerKind.Enemy, fx, fy, kind));
                    continue;
                }
                // Everything else walks, so it goes on a floor the reachability check already
                // approved of.
                var ground = standable[rng.Next(standable.Count)];
                world.Markers.Add(new WorldMarker(WorldMarkerKind.Enemy, ground.X, ground.Y, kind));
            }
        }

        // Nothing stands on the doormat. A run that opens with contact damage on frame one is not a
        // difficulty curve, it is a bug the player reads as one — so the cells around the player spawn
        // are cleared of enemies afterwards, once the spawn is known.
        var spawn = world.Markers.Find(m => m.Type == WorldMarkerKind.PlayerSpawn);
        if (spawn.Type != WorldMarkerKind.PlayerSpawn) return;
        var cleared = world.Markers.RemoveAll(m =>
            m.Type == WorldMarkerKind.Enemy
            && Math.Abs(m.CellX - spawn.CellX) <= _spec.SpawnSafeCells
            && Math.Abs(m.CellY - spawn.CellY) <= _spec.SpawnSafeCells);
        if (cleared > 0)
            Logger.Debug($"[world] Cleared {cleared} enemy spawn(s) from the player's start.");
    }

    private static string PickEnemy(Random rng, BiomeSpec biome)
    {
        var total = 0;
        foreach (var (_, weight) in biome.Enemies) total += weight;
        if (total <= 0) return "skeleton";
        var roll = rng.Next(total);
        foreach (var (kind, weight) in biome.Enemies)
        {
            if (roll < weight) return kind;
            roll -= weight;
        }
        return "skeleton";
    }

    // ── Decoration ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The contextual decoration pass: sprites chosen by what a cell IS, not sprinkled at random.
    /// A fringe hangs from an overhang and only where the rock is the kind that has one (dirt drips,
    /// moss creepers, snow icicles); tufts, mushrooms and pots sit on floor the player can stand on;
    /// torches go on wall faces in the biomes with no daylight; and a fall of water or lava pours from
    /// a ceiling into the pool or floor beneath it — which is what makes a lava pit read as a lava pit
    /// rather than an orange stripe.
    ///
    /// <para>Runs LAST, on the geometry the player will actually walk, so nothing decorates a wall the
    /// repair pass later cut through. Decoration never collides and never blocks: it is drawn on the
    /// decor band and has no gameplay meaning, so it cannot invalidate a reachability verdict.</para>
    /// </summary>
    private void Decorate(GeneratedWorld world, Random rng)
    {
        var solid = Solidity(world);

        foreach (var room in world.Rooms)
        {
            var (ix0, iy0, ix1, iy1) = room.Interior;
            var budget = _spec.MaxDecorPerRoom;
            var biome = room.Biome;

            budget -= TryFall(world, room, rng);

            for (var x = ix0; x <= ix1 && budget > 0; x++)
            for (var y = iy0; y <= iy1 && budget > 0; y++)
            {
                if (Blocks(world.Cells[x, y])) continue;

                // Under an overhang: the rock above this open cell wears a fringe, if its flavor has one.
                if (Blocks(world.Cells[x, y - 1]) && biome.FringeRow >= 0
                    && rng.NextDouble() < _spec.FringeChance)
                {
                    var col = biome.FringeCols[rng.Next(biome.FringeCols.Length)];
                    world.Decor.Add(new WorldDecor(x, y, col, biome.FringeRow, 1, 1));
                    budget--;
                    continue;
                }

                // On the ground: the biome's own small life and litter.
                if (biome.Props.Length > 0 && rng.NextDouble() < _spec.PropChance
                    && JumpReachability.IsStandable(solid, x, y, _spec.CellSize, _moves))
                {
                    var (col, row) = biome.Props[rng.Next(biome.Props.Length)];
                    world.Decor.Add(new WorldDecor(x, y, col, row, 1, 1));
                    budget--;
                    continue;
                }

                // On a wall face, well clear of the floor: a torch, where the biome needs the light.
                if (biome.Torches && rng.NextDouble() < _spec.TorchChance
                    && (Blocks(world.Cells[x - 1, y]) || Blocks(world.Cells[x + 1, y]))
                    && !Blocks(world.Cells[x, y + 1]) && !Blocks(world.Cells[x, y - 1]))
                {
                    world.Decor.Add(new WorldDecor(x, y, TorchCol, TorchRow, 1, 1));
                    budget--;
                }
            }
        }
    }

    private const int TorchCol = 19, TorchRow = 12;
    // The adve sheet's two falls, top / middle / base (see tools/build-adve-sheets.py for the layout).
    private static readonly (int Col, int Row)[] WaterFall = [(21, 4), (21, 5), (21, 6)];
    private static readonly (int Col, int Row)[] LavaFall = [(23, 4), (23, 5), (23, 7)];

    /// <summary>
    /// Hangs one fall in a room, if it has anywhere for one: a column under the ceiling with a clear
    /// drop, ending on the pool or floor below. Lava in the hot biomes, water in the rest — and always
    /// over a pool when the room has one, because a fall that feeds something is the whole point.
    /// Returns how much of the room's decoration budget it spent.
    /// </summary>
    private int TryFall(GeneratedWorld world, WorldRoom room, Random rng)
    {
        if (rng.NextDouble() > _spec.FallChance) return 0;
        var (ix0, iy0, ix1, iy1) = room.Interior;

        var candidates = new List<(int X, int Top, int Bottom, bool OverPool)>();
        for (var x = ix0; x <= ix1; x++)
        {
            if (!Blocks(world.Cells[x, iy0 - 1]) && !Blocks(world.Cells[x, iy0])) continue; // no ceiling
            var top = Blocks(world.Cells[x, iy0]) ? iy0 + 1 : iy0;
            var y = top;
            while (y <= iy1 && !Blocks(world.Cells[x, y]) && world.Cells[x, y] != LavaValue
                   && world.Cells[x, y] != WaterValue) y++;
            var height = y - top;
            if (height < _spec.MinFallCells) continue;
            var overPool = y <= iy1 && world.Cells[x, y] is LavaValue or WaterValue;
            candidates.Add((x, top, y - 1, overPool));
        }
        if (candidates.Count == 0) return 0;

        // A fall over a pool beats one over bare ground, so pick from those when the room has any.
        var pooled = candidates.FindAll(c => c.OverPool);
        var pick = pooled.Count > 0 ? pooled[rng.Next(pooled.Count)] : candidates[rng.Next(candidates.Count)];

        var hot = room.Biome.HotFalls;
        var fall = hot ? LavaFall : WaterFall;
        for (var y = pick.Top; y <= pick.Bottom; y++)
        {
            var (col, row) = y == pick.Top ? fall[0] : y == pick.Bottom ? fall[2] : fall[1];
            world.Decor.Add(new WorldDecor(pick.X, y, col, row, 1, 1));
        }
        return pick.Bottom - pick.Top + 1;
    }

    // ── Verification ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Audits the finished world against the placement rules — the assertion that the layout
    /// the player gets has the breathing room the layouts were authored for.</summary>
    /// <summary>
    /// Audits the GENERATED world against the placement rules — everything above
    /// <c>GeneratedWorld.HandBuiltFromRow</c>.
    ///
    /// <para><b>The hand-built rows are deliberately out of scope</b>, and it is the SAME boundary the
    /// generator's own cell surgery respects, so there is one rule here rather than two. The tutorial breaks
    /// these rules on purpose: a legend wall IS a thin slab, the pit under the attack-down station IS a pocket
    /// nobody can stand up in, and the exit shaft's staircase IS made of single-cell ledges (measured: six
    /// "thin" findings per seed, every seed, all of them the design). An audit that always complains is an
    /// audit nobody reads. Reachability is the check the tutorial does get held to
    /// (<see cref="VerifyTutorial"/>), because that one is about whether the run is playable at all.</para>
    /// </summary>
    private void Audit(GeneratedWorld world)
    {
        if (!_spec.AuditDesign) return;
        var floor = Math.Min(world.HeightCells - 1, world.HandBuiltFromRow - 1);
        world.Design = LevelDesignRules.Check(Solidity(world), 0, 0,
            world.WidthCells - 1, floor, _spec.CellSize, _moves, _spec.Design);
        if (!world.Design.Clean)
            Logger.Warning($"[world] Placement rules broken in the finished world: {world.Design.Summary()}");
    }

    /// <summary>
    /// Stands the Necromancer ON THE EXIT — and that is a reachability decision, not a thematic one.
    ///
    /// <para>He was placed in the BOSS room, which nothing guarantees you can get to. Measured over 30 seeds
    /// once <see cref="VerifyTutorial"/> started checking him: <b>he was unreachable on 10 of them</b>, i.e.
    /// a third of runs could never be finished, silently. The exit is the one cell in the world the repair
    /// machinery actively works for — <see cref="VerifyAndRepair"/> slides it within its room, forces
    /// passages into stranded rooms, and as a last resort moves it to the farthest room the player can
    /// actually reach — so putting him there inherits every one of those guarantees for free.</para>
    ///
    /// <para>It also collapses two objectives into one. The exit used to be a thing you touched to bank the
    /// clock; that mechanic is gone, and a world with both a boss and a separate finish line asks the player
    /// which one is the point. Now the exit IS the boss, and this runs AFTER the repair so it lands on the
    /// exit's final cell rather than the one it started at.</para>
    /// </summary>
    /// <summary>Solidity with the tutorial's exit plate filled in — the one row the grid cannot represent.
    /// See <see cref="VerifyAndRepair"/> and <see cref="VerifyTutorial"/>: both need it, for the same
    /// reason, and neither may bake it into the real cells (the climb must pass through those very
    /// cells).</summary>
    private static Func<int, int, bool> PlateAware(Func<int, int, bool> solid, TutorialLayout tutorial) =>
        (x, y) => solid(x, y) || (y == tutorial.ExitY + 1
                                  && x >= tutorial.PlateX && x < tutorial.PlateX + tutorial.PlateWidth);

    private static void PlaceNecromancer(GeneratedWorld world)
    {
        var exit = world.Markers.Find(m => m.Type == WorldMarkerKind.Exit);
        if (exit.Type != WorldMarkerKind.Exit)
        {
            Logger.Error("[world] No exit marker to stand the Necromancer on — the world cannot be finished.");
            return;
        }
        world.Markers.RemoveAll(m => m.Type == WorldMarkerKind.Necromancer);
        world.Markers.Add(new WorldMarker(WorldMarkerKind.Necromancer, exit.CellX, exit.CellY));

        // AND CLEAR THE CHESTS OFF HIM. Chest spots are dealt across a room's standable cells with no idea
        // that one of them is now the boss's tile, so a chest could land on top of him — drawing in front of
        // his sprite (chests sit at a higher depth) and parking its cost balloon across the middle of the
        // fight, with the E prompt competing for attention with his flame patterns. Found while staging a
        // promo shot, where the workaround was deleting the chest by hand.
        //
        // The whole APRON is cleared, not just his exact cell: the balloon is drawn above the chest and the
        // activation radius is generous, so a chest a couple of cells away still overlaps the fight.
        var cleared = world.Markers.RemoveAll(m =>
            m.Type == WorldMarkerKind.ChestSpot
            && Math.Abs(m.CellX - exit.CellX) <= BossClearCells
            && Math.Abs(m.CellY - exit.CellY) <= BossClearCells);
        if (cleared > 0)
            Logger.Debug($"[world] Cleared {cleared} chest spot(s) from the Necromancer's ground.");
    }

    /// <summary>Cells around the Necromancer kept free of chest spots. Three is the reach of a chest's cost
    /// balloon plus its activation region, measured in cells.</summary>
    private const int BossClearCells = 3;

    /// <summary>
    /// Proves the tutorial with the same jump arc everything else is proved with: from the cell she actually
    /// spawns on, can she get out of the band, and can she still reach the exit?
    ///
    /// <para><b>Why this runs even though the tutorial is exempt from the audit.</b> The placement rules and
    /// the room audit are about SHAPE, and a hand-built room is allowed to break them (its legend wall is a
    /// thin slab on purpose). Reachability is about whether the run is playable at all, and the tutorial is
    /// the one room where getting that wrong means every seed is bricked — which has already happened once,
    /// when a single platform sat 11 cells above a floor a jump clears 10 of.</para>
    ///
    /// <para><b>And it closes a hole that predates the tutorial.</b> <see cref="VerifyAndRepair"/> proves the
    /// exit reachable from the GENERATOR's spawn — a marker the tutorial then deletes and replaces. Until this
    /// ran, the spawn the player actually starts from was the one cell in the world nothing had ever checked,
    /// and she emerges into the world at its centre rather than at the corner the check used. Reachability is
    /// not symmetric, so those are genuinely different claims.</para>
    ///
    /// <para>It reports rather than repairs: there is nothing safe to move automatically here (the shaft
    /// column is already chosen by searching for open space), so a failure is a bug in this file and says
    /// so.</para>
    /// </summary>
    private void VerifyTutorial(GeneratedWorld world, TutorialLayout room)
    {
        var solid = Solidity(world);
        var reached = JumpReachability.Reachable(
            solid, new[] { (room.SpawnX, room.SpawnY) }, _spec.CellSize, _moves);

        // "Out" is having climbed high enough in the shaft that the exit plate is one jump away. It cannot be
        // "stands on the plate": the plate is a collider and the simulation only knows cells.
        var climbed = false;
        var highest = int.MaxValue;
        foreach (var (_, y) in reached)
        {
            if (y <= room.ClimbRow) climbed = true;
            if (y < highest) highest = y;
        }

        // THE SECOND BFS, from the plate she lands on — and it is not optional.
        //
        // The exit plate is a COLLIDER, so the simulation cannot see it, and the shaft punches a hole through
        // the room's floor to reach it. Read off the raw grid the world therefore looks like a 10-cell gap
        // she emerges into and immediately falls back down, which made the check report two seeds in thirty
        // as unwinnable when the plate makes them perfectly fine. Modelling the plate as SOLID for one row is
        // exactly what happens in play — she comes up through it and then stands on it — and it has to be a
        // separate pass rather than a tweak to the first, because the same cells must stay PASSABLE for the
        // climb that got her there.
        var landed = JumpReachability.Reachable(
            PlateAware(solid, room), new[] { (room.ExitX, room.ExitY) }, _spec.CellSize, _moves);

        var exit = world.Markers.Find(m => m.Type == WorldMarkerKind.Exit);
        var exitReached = exit.Type == WorldMarkerKind.Exit
                          && (reached.Contains((exit.CellX, exit.CellY))
                              || landed.Contains((exit.CellX, exit.CellY)));

        // THE NECROMANCER IS THE WIN CONDITION, so he has to be standable-reachable too — and he is placed
        // in the BOSS room, which is a different room from the exit's and gets no repair of its own. A world
        // where he cannot be reached is a world that can never be left, which is strictly worse than one with
        // a short route to the exit.
        var boss = world.Markers.Find(m => m.Type == WorldMarkerKind.Necromancer);
        var bossPlaced = boss.Type == WorldMarkerKind.Necromancer;
        var bossReached = bossPlaced && (reached.Contains((boss.CellX, boss.CellY))
                                         || landed.Contains((boss.CellX, boss.CellY)));

        if (climbed && exitReached && (!bossPlaced || bossReached))
        {
            Logger.Debug($"[tutorial] proven: {reached.Count} cells reachable from the spawn, the shaft is " +
                         $"climbed to y{highest} (plate at y{room.ExitY}), the run's exit is reachable and " +
                         $"the Necromancer is {(bossPlaced ? "reachable" : "absent")}.");
            return;
        }

        world.FullyConnected = false;
        world.ConnectivityReport = !climbed
            ? "THE TUTORIAL IS A SEALED BOX — the player cannot climb out of the starting room"
            : !bossReached && bossPlaced
                ? "THE NECROMANCER IS UNREACHABLE — the world can never be left"
                : "the tutorial is escapable but the run's exit is not reachable from where the shaft comes out";
        Logger.Error($"[tutorial] {world.ConnectivityReport}. Spawn ({room.SpawnX},{room.SpawnY}), shaft at " +
                     $"({room.ExitX},{room.ExitY}), climbed to y{highest} but needed y{room.ClimbRow}, " +
                     $"{reached.Count} cells reached. This is a bug in TutorialRoom, not a bad seed.");
    }

    /// <summary>
    /// Jump-checks the world from the spawn and ladders what it cannot reach: for each stranded room,
    /// add alternating ledges down its interior, then check again. "The space is connected" and "the
    /// player can get there" are different claims; this asserts the second one.
    /// </summary>
    private void VerifyAndRepair(GeneratedWorld world, TutorialLayout tutorial)
    {
        var spawn = world.Markers.Find(m => m.Type == WorldMarkerKind.PlayerSpawn);
        if (spawn.Type != WorldMarkerKind.PlayerSpawn)
        {
            world.FullyConnected = false;
            world.ConnectivityReport = "no spawn marker was placed";
            return;
        }

        for (var pass = 0; pass <= _spec.RepairPasses; pass++)
        {
            // THE PLATE HAS TO BE PART OF THIS, or the repair works from a false picture of the world.
            //
            // The exit plate is a collider, invisible to the grid, and the shaft punches a hole through the
            // room floor to reach it — so a BFS that starts at the tutorial spawn and cannot see the plate
            // reaches ~271 cells (the tutorial and nothing else) and concludes that almost every room in the
            // world is stranded. The repair then has no reachable anchor to cut passages FROM, so it does
            // nothing useful and the run is left genuinely unfinishable. Seeding from the plate as well, with
            // its one row treated as solid, is what the player actually experiences: she climbs the shaft,
            // stands on the plate, and walks off it into the world.
            var raw = Solidity(world);
            var solid = PlateAware(raw, tutorial);
            var reached = JumpReachability.Reachable(
                solid, new[] { (spawn.CellX, spawn.CellY), (tutorial.ExitX, tutorial.ExitY) },
                _spec.CellSize, _moves);

            var stranded = new List<WorldRoom>();
            foreach (var room in world.Rooms)
            {
                var (ix0, iy0, ix1, iy1) = room.Interior;
                var any = false;
                for (var x = ix0; x <= ix1 && !any; x++)
                for (var y = iy0; y <= iy1 && !any; y++)
                    if (reached.Contains((x, y))) any = true;
                if (!any) stranded.Add(room);
            }

            var exit = world.Markers.Find(m => m.Type == WorldMarkerKind.Exit);
            var exitReached = exit.Type == WorldMarkerKind.Exit && reached.Contains((exit.CellX, exit.CellY));

            // The exit's ROOM is reachable but the cell it landed on is not? Slide the marker to a cell
            // in the same room that is — the run stays the length it was designed to be, which is a
            // different and much better outcome than moving the exit to another room entirely.
            if (!exitReached && exit.Type == WorldMarkerKind.Exit)
            {
                var exitRoom = world.Rooms.Find(r => r.IsExit);
                if (exitRoom != null && !stranded.Contains(exitRoom))
                {
                    var (ex0, ey0, ex1, ey1) = exitRoom.Interior;
                    foreach (var cell in JumpReachability.StandableCells(
                                 solid, ex0, ey0, ex1, ey1, _spec.CellSize, _moves))
                    {
                        if (!reached.Contains(cell)) continue;
                        world.Markers.RemoveAll(m => m.Type == WorldMarkerKind.Exit);
                        world.Markers.Add(new WorldMarker(WorldMarkerKind.Exit, cell.X, cell.Y));
                        exitReached = true;
                        Logger.Debug("[world] The exit cell was not jump-reachable — moved it to a " +
                                     "reachable spot in the same room.");
                        break;
                    }
                }
            }

            if (stranded.Count == 0 && exitReached)
            {
                world.FullyConnected = true;
                world.ConnectivityReport = $"{reached.Count} standable cells reachable by jumping";
                return;
            }

            // Last pass and the exit is still stranded? MOVE IT to the farthest room the player can
            // actually get to. A run must be COMPLETABLE: an exit behind a passage the jump cannot make
            // is a dead run, whereas an exit in the deepest reachable room is a shorter world — worse
            // than intended, but playable, and the report says so.
            if (pass == _spec.RepairPasses && !exitReached)
            {
                WorldRoom? farthest = null;
                var bestDistance = -1;
                foreach (var room in world.Rooms)
                {
                    if (stranded.Contains(room)) continue;
                    var distance = Math.Abs(room.Col - 0) + Math.Abs(room.Row - (_spec.Rows - 1));
                    if (distance <= bestDistance) continue;
                    bestDistance = distance;
                    farthest = room;
                }
                if (farthest != null)
                {
                    var (ex0, ey0, ex1, ey1) = farthest.Interior;
                    foreach (var cell in JumpReachability.StandableCells(
                                 solid, ex0, ey0, ex1, ey1, _spec.CellSize, _moves))
                    {
                        if (!reached.Contains(cell)) continue;
                        world.Markers.RemoveAll(m => m.Type == WorldMarkerKind.Exit);
                        world.Markers.Add(new WorldMarker(WorldMarkerKind.Exit, cell.X, cell.Y));
                        farthest.IsExit = true;
                        exitReached = true;
                        Logger.Warning($"[world] The authored exit was not jump-reachable — moved it to " +
                                       $"'{farthest.Template.Name}'@{farthest.Col},{farthest.Row}, the " +
                                       "farthest room the player can reach, so the run can still be finished.");
                        break;
                    }
                }
            }

            if (pass == _spec.RepairPasses)
            {
                world.FullyConnected = false;
                world.ConnectivityReport =
                    $"exit reachable: {exitReached}; {stranded.Count} unreachable room(s)" +
                    (stranded.Count == 0
                        ? ""
                        : $" [{string.Join(",", stranded.ConvertAll(r => $"{r.Template.Name}@{r.Col},{r.Row}"))}]");
                return;
            }

            // FORCE the connection. Matching authored doors is how the world SHOULD stitch, but a door
            // pair that lines up on paper can still leave a climb the jump cannot make, and a player must
            // never meet that. So each stranded room gets a passage cut straight from a reachable
            // neighbour's interior into its own — a chimney with a full staircase, or a level tunnel —
            // which cannot fail geometrically. The report says how much of this was needed, so the
            // stitching can be improved with evidence instead of being trusted.
            var reachableRooms = new HashSet<WorldRoom>();
            foreach (var room in world.Rooms)
            {
                var (rx0, ry0, rx1, ry1) = room.Interior;
                var any = false;
                for (var x = rx0; x <= rx1 && !any; x++)
                for (var y = ry0; y <= ry1 && !any; y++)
                    if (reached.Contains((x, y))) any = true;
                if (any) reachableRooms.Add(room);
            }

            var forced = 0;
            foreach (var room in stranded)
            {
                // A reachable neighbour to cut in from, VERTICALLY where there is one — a missing climb
                // is what strands a room far more often than a missing side door, and measuring said so:
                // rotating through the other candidates on later passes (so a failed chimney is not
                // re-cut identically) made things worse, because it gives up the one link that works.
                var anchors = new List<WorldRoom>();
                foreach (var other in reachableRooms)
                {
                    var sameCol = Math.Abs(other.Col - room.Col) <= 1 && other.Row != room.Row;
                    var sameRow = Math.Abs(other.Row - room.Row) <= 1 && other.Col != room.Col;
                    if (sameCol) anchors.Insert(0, other);
                    else if (sameRow) anchors.Add(other);
                }
                if (anchors.Count == 0) continue;
                var anchor = anchors[0];
                ForceConnect(world, anchor, room);
                // Tidy the passage we just cut BEFORE the next reachability check, so the geometry the
                // check judges — and the one the player finally gets — is the cleaned one.
                Cleanup(world,
                    Math.Min(anchor.X0, room.X0) - _spec.LedgeSpacing,
                    Math.Min(anchor.Y0, room.Y0) - _spec.LedgeSpacing,
                    Math.Max(anchor.X1, room.X1) + _spec.LedgeSpacing,
                    Math.Max(anchor.Y1, room.Y1) + _spec.LedgeSpacing);
                forced++;
            }
            Logger.Debug($"[world] Reachability repair pass {pass + 1}: {stranded.Count} stranded, " +
                         $"{forced} passage(s) forced.");
        }
    }

    /// <summary>
    /// Cuts a passage between two rooms' interiors that cannot fail: a level tunnel for a side-by-side
    /// pair, or a chimney with a staircase for a stacked one. The last resort behind the door-matching
    /// stitch — and it uses the same rule-checked staircase, so a forced passage is no more crowded
    /// than an authored one.
    /// </summary>
    private void ForceConnect(GeneratedWorld world, WorldRoom from, WorldRoom to)
    {
        var vertical = Math.Abs(from.CentreY - to.CentreY) > Math.Abs(from.CentreX - to.CentreX);
        if (vertical)
        {
            var (upper, lower) = from.CentreY <= to.CentreY ? (from, to) : (to, from);
            var (ux0, _, ux1, uy1) = upper.Interior;
            var (lx0, ly0, lx1, ly1) = lower.Interior;

            // A column inside BOTH interiors, so the chimney opens into real floor at each end.
            var x0 = Math.Max(ux0, lx0);
            var x1 = Math.Min(ux1, lx1);
            if (x1 - x0 < 12)
            {
                var centre = (Math.Max(ux0, lx0) + Math.Min(ux1, lx1)) / 2;
                x0 = centre - 6;
                x1 = centre + 6;
            }
            var chimneyX0 = Math.Max(x0, x1 - 15);

            Carve(world, chimneyX0, uy1 - _spec.LedgeSpacing, x1, ly0 + _spec.LedgeSpacing);
            // A forced chimney cannot lean on the lower room's own tiers — it is cut wherever the two
            // interiors overlap, which need not be over a terrace — so it climbs the whole way from
            // that room's floor, starting with a plinth off the ground.
            // ly1 is the lowest cell the player can STAND on, so the floor the plinth grows from is the
            // cell under it. Aiming a block-height higher (the bug this replaces) floated the plinth
            // four cells off the ground, the rules refused it, and the chimney was climbable by nobody —
            // which is what a repair pass forcing the same passage eight times in a row looks like.
            Staircase(world, chimneyX0, x1,
                climbTop: uy1 - _spec.LedgeSpacing,
                climbBottom: ly1,
                lower.Biome.Flavor,
                plinthFloorY: ly1 + 1);
            return;
        }

        var (left, right) = from.CentreX <= to.CentreX ? (from, to) : (to, from);
        var (_, _, lix1, liy1) = left.Interior;
        var (rix0, _, _, riy1) = right.Interior;
        // Tunnel at the higher of the two floors, so it opens at or above each.
        var floor = Math.Min(liy1, riy1);
        Carve(world, lix1 - _spec.LedgeSpacing, floor - _spec.LedgeSpacing, rix0 + _spec.LedgeSpacing, floor);
        TryLedge(world, lix1 - _spec.LedgeSpacing, floor + 1, rix0 + _spec.LedgeSpacing, left.Biome.Flavor);
    }

    /// <summary>A text map for eyeballing a layout without playing it: one character per
    /// <paramref name="step"/> cells — <c>#</c> rock, <c>~</c> lava, <c>w</c> water, <c>.</c> open —
    /// with markers stamped over it.</summary>
    public static string AsciiMap(GeneratedWorld world, int step = 2)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"seed {world.Seed}  {world.WidthCells}x{world.HeightCells} cells  " +
                      $"{world.Rooms.Count} rooms  {world.PaintedCells} painted  {world.ConnectivityReport}  " +
                      $"rules: {world.Design.Summary()}");

        var cols = world.WidthCells / step;
        var rows = world.HeightCells / step;
        var grid = new char[cols, rows];
        for (var cx = 0; cx < cols; cx++)
        for (var cy = 0; cy < rows; cy++)
        {
            var rock = false;
            var lava = false;
            var water = false;
            for (var x = cx * step; x < (cx + 1) * step; x++)
            for (var y = cy * step; y < (cy + 1) * step; y++)
            {
                var v = world.Cells[x, y];
                if (v == LavaValue) lava = true;
                else if (v == WaterValue) water = true;
                else if (v != 0) rock = true;
            }
            grid[cx, cy] = lava ? '~' : water ? 'w' : rock ? '#' : '.';
        }

        foreach (var marker in world.Markers)
        {
            var cx = marker.CellX / step;
            var cy = marker.CellY / step;
            if (cx < 0 || cy < 0 || cx >= cols || cy >= rows) continue;
            grid[cx, cy] = marker.Type switch
            {
                WorldMarkerKind.PlayerSpawn => 'P',
                WorldMarkerKind.Exit => 'X',
                WorldMarkerKind.ChestSpot => 'c',
                _ => 'e',
            };
        }

        for (var cy = 0; cy < rows; cy++)
        {
            for (var cx = 0; cx < cols; cx++) sb.Append(grid[cx, cy]);
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
