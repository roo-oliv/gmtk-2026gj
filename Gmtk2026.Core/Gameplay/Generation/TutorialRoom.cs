using System;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Generation;

/// <summary>
/// Where the carved room put the things a check needs to know about: the cell she starts on, the shaft's
/// mouth, and <see cref="ClimbRow"/> — the lowest row she must be able to STAND on for the exit plate to be
/// one jump away.
///
/// <para><see cref="ClimbRow"/> exists because the plate is a COLLIDER, not a cell, and so is invisible to a
/// simulation that reads the tile grid. "Can she stand on the plate?" is therefore unaskable; "can she get
/// high enough in the shaft that the plate is within a jump?" is the same claim in terms the grid can
/// answer.</para>
/// </summary>
public readonly record struct TutorialLayout(
    int SpawnX, int SpawnY, int BandTop, int ExitX, int ExitY, int ClimbRow,
    int PlateX, int PlateWidth);

/// <summary>
/// The starting room, carved into a band appended BELOW the generated world — and the tutorial.
///
/// <para><b>A post-process, not a generator change.</b> The world generator stitches hand-authored layouts
/// on a lattice, proves them with the real jump arc, and audits them against the placement rules; wedging a
/// hand-shaped room into that pipeline would mean teaching every one of those stages about a room that plays
/// by none of their rules. Instead the finished world is GROWN downward and the tutorial is cut into the new
/// space. The generator keeps its guarantees and this room keeps its exact shape.</para>
///
/// <para><b>It is a COURSE, not a hall with signs.</b> The room is a sequence of stations from
/// <c>TutorialLegend</c>, each one a key on the wall and the apparatus that key is for, and two of them are
/// in the way: the jump step cannot be walked around and (with the heal gate) the flames cannot be walked
/// past. Everything else is a toy she meets at the moment she has just been told about it. Its width is
/// DERIVED from the course — the room ends where the last station does, just short of the exit — because the
/// old room spanned the whole world and left four hundred cells of empty floor nobody ever walked through.
/// Adding a station lengthens the room rather than crowding the ones already there.</para>
///
/// <para><b>The exit is a one-way ceiling.</b> A platform under an opening, and the opening itself is on
/// <c>CollisionLayers.OneWay</c> — passable upward, solid from above. That single choice does three jobs at
/// once: the player cannot fall back in and lose her tutorial, enemies (which are not active on that layer)
/// cannot fall down into it, and the room needs no door, gate or trigger to be one-way.</para>
///
/// <para><b>The shaft is carved by SEARCHING, not by assuming.</b> It rises from the ceiling opening until it
/// breaks into a cell the world already left open. Aiming for a fixed coordinate — even "the centre" — would
/// eventually open into solid rock and seal the player in the tutorial forever, because unstamped space in
/// this generator IS rock. Searching upward for real open space cannot do that, and it logs where it broke
/// through so a suspicious layout is inspectable. It is also found BEFORE anything is carved, because the
/// course is laid out to END at the shaft and so has to know where the shaft is first.</para>
/// </summary>
public static class TutorialRoom
{
    /// <summary>Rows of the appended band: the ceiling rock, a hall tall enough to jump in, the pit under
    /// its floor, and a wall under that.</summary>
    public const int Rows = 34;

    /// <summary>Cells of solid rock kept between the old world's bottom and the tutorial's ceiling, so the
    /// two never share a wall and the shaft has something to be a shaft through.</summary>
    private const int CeilingThickness = 4;

    /// <summary>Interior wall thickness.</summary>
    private const int Wall = 3;

    /// <summary>Width of the one-way opening AND of the shaft above it. Wide enough to jump through without
    /// pixel-hunting, and wide enough for the staircase ledges to alternate inside it.</summary>
    public const int OpeningCells = 10;

    /// <summary>Rows between staircase ledges in the shaft. A jump clears about 10 cells, so 7 leaves margin
    /// for arriving at the lip rather than exactly at it.</summary>
    private const int LedgeRise = 7;

    /// <summary>Ledge width. FOUR is the floor: <c>LevelDesignRules</c> calls a shorter surface a "perch" —
    /// somewhere you cannot reliably land — and a shaft made of perches is a shaft you fall down.</summary>
    private const int LedgeWidth = 5;

    /// <summary>How many blue flames are laid out to be collected — exactly one heart's worth, so the
    /// tutorial's healing lesson can be completed and no more.</summary>
    public const int TutorialFlames = 4;

    /// <summary>Cells of clear floor left of the first station: she lands, and has somewhere to stand and
    /// look before anything asks her to do something.</summary>
    private const int LeadIn = 12;

    /// <summary>Cells between the last station and the exit shaft — the run-up to the climb, and where the
    /// heal gate stands.</summary>
    public const int RunUp = 16;

    /// <summary>Rows of open pocket under the floor at the attack-down station. FOUR puts the sealed
    /// skeleton's body about 25px below the plate she stands on, which is inside a down-slash's ~60px reach
    /// even from the very start of a hop — and deep enough that a FORWARD swing cannot reach it, which is
    /// what makes the station teach the move it is named after.</summary>
    private const int PitDepth = 4;

    /// <summary>Cells of pocket mouth, and so of the one-way lid over it. Four is wide enough to read as a
    /// hole and to see the skeleton in, and narrow enough to cross in one stride.</summary>
    private const int PitWidth = 4;

    /// <summary>The jump step: taller than she can walk over, far under what a jump clears.</summary>
    private const int StepHeight = 3;
    private const int StepWidth = 8;

    /// <summary>Cells above the floor for the floating skull, and cells right of its sign.
    ///
    /// <para>Both numbers are pinned by the slash geometry and the sign's. HOVER 7 puts the skull's body about
    /// 60px above the floor: over the top of a forward swing, comfortably inside the ~79px an up-slash reaches
    /// (measured off <c>UpSlashSize</c>/<c>UpSlashCenterY</c>). It cannot go higher to clear the sign, because
    /// the sign's caption tops out at about -80px — which is the reach itself. So it steps SIDEWAYS instead:
    /// the ATTACK UP row is 111px wide once it carries its alternate binding (W J / up X), so its half-width is
    /// 55px and the skull's 32px cell has to start past that: 9 cells = 72px puts its left edge at +56.
    /// This number is pinned to the ROW's width, so widening that row means revisiting it — at the
    /// original 2 cells, and again at 6, the skull drew straight over the last cap.</para></summary>
    private const int SkullHover = 7;
    private const int SkullOffset = 9;

    /// <summary>Cells of depth variation still counted as "the world's lowest ground" when choosing which
    /// room the exit shaft comes out in. Three blocks: enough for templates that bottom out a little
    /// differently, nowhere near enough to reach the storey above.</summary>
    private const int BottomBandSlack = RoomTemplate.BlockCells * 3;

    /// <summary>How many bodies the smashing station lays out, and the cells between them (under a body's
    /// own width, so the row reads as a pile rather than a queue).</summary>
    private const int PileBodies = 6;
    private const int PileStride = 2;

    /// <summary>
    /// Grows <paramref name="world"/> downward and carves the room, its course and its exit. Returns the
    /// coordinates a reachability check needs (see <c>WorldGenerator.VerifyTutorial</c>).
    /// </summary>
    public static TutorialLayout Carve(GeneratedWorld world, WorldSpec spec, byte floorFlavor)
    {
        var w = world.WidthCells;
        var oldHeight = world.HeightCells;
        var newHeight = oldHeight + Rows;

        // Grow: the original world keeps its coordinates, so every marker, room and decor already placed
        // stays valid. That is the whole reason the band goes BELOW rather than the world moving down.
        var cells = new byte[w, newHeight];
        for (var x = 0; x < w; x++)
        {
            for (var y = 0; y < oldHeight; y++) cells[x, y] = world.Cells[x, y];
            for (var y = oldHeight; y < newHeight; y++) cells[x, y] = floorFlavor;   // solid to start
        }
        world.Cells = cells;
        world.HeightCells = newHeight;

        var top = oldHeight + CeilingThickness;
        // The hall's lowest OPEN row. Everything below it is budgeted: the pit's pocket, the rock the pocket
        // stands on, and the band's own wall.
        var floorRow = newHeight - Wall - PitDepth - 2;

        // WHERE THE EXIT IS, decided first — it has to be, because the course is laid out to finish at it.
        //
        // It AIMS AT A ROOM'S FLOOR, and that is the whole fix for the shaft coming out a storey too high.
        // The old rule was "rise until every column of the opening is open", which sounds like "until you
        // break into a room" and is not: if the ten columns happen to straddle a bottom room's WALL rather
        // than its floor, that row is never fully open, the scan sails straight past the room and stops at
        // the first fully-open row it does find — the floor of the room ABOVE. The player then popped out one
        // storey up, in the middle of the world, having skipped the room the shaft was meant to enter.
        //
        // Searching for a FLOOR instead makes the target the thing we actually wanted, and it enforces the
        // invariant for free: the entrance can never be above the lowest rooms' ground, because it IS one of
        // their grounds.
        var (openingX, breakthrough) = FindBottomRoomFloor(world, cells, OpeningCells, oldHeight);
        if (breakthrough < 0)
        {
            // No room offered a wide enough flat floor. Fall back to the old scan at the world's centre —
            // worse, but a shaft that comes out in an odd place still beats no shaft at all.
            openingX = w / 2 - OpeningCells / 2;
            breakthrough = FindOpenAbove(cells, openingX, OpeningCells, oldHeight);
            Logger.Warning("[tutorial] no bottom room had a flat floor wide enough for the exit shaft — " +
                           $"fell back to scanning upward from the world's centre ({openingX}).");
        }
        if (breakthrough < 0)
        {
            var spawn = world.Markers.Find(m => m.Type == WorldMarkerKind.PlayerSpawn);
            openingX = Math.Clamp(spawn.CellX - OpeningCells / 2, Wall + 2, w - Wall - 3 - OpeningCells);
            breakthrough = FindOpenAbove(cells, openingX, OpeningCells, oldHeight);
            Logger.Warning("[tutorial] nothing open above the world's centre either — the exit shaft was " +
                           $"moved to the generator's spawn column ({openingX}).");
        }
        if (breakthrough < 0) breakthrough = 1;   // pathological: carve to the very top

        // Everything from the breakthrough DOWN is now hand-built and off-limits to the generator's tidy-up
        // and repair passes — not just the appended band, because the shaft's upper ledges live in the
        // world's own rows and they are exactly the single-cell slabs Cleanup exists to erode. It ate the
        // staircase on most seeds before this line existed. The cost is that a repair passage cut into the
        // world's bottom rows goes untidied; the alternative was a tutorial with no way out.
        world.HandBuiltFromRow = breakthrough;

        // The room ENDS just past the exit. The course is measured backwards from there, so the last thing
        // she learns is the last thing she does before climbing out.
        var right = Math.Min(w - Wall - 3, openingX + OpeningCells + 2);
        var courseStart = openingX - RunUp - TutorialLegend.CourseCells;
        var left = Math.Max(Wall + 2, courseStart - LeadIn);

        for (var x = left; x <= right; x++)
        for (var y = top; y <= floorRow; y++)
            cells[x, y] = 0;   // 0 = open

        // The exit shaft, from the ceiling up to the open cell the search found.
        for (var x = openingX; x < openingX + OpeningCells; x++)
        for (var y = breakthrough; y <= top; y++)
            cells[x, y] = 0;

        // ONE STAIRCASE, from the room's floor all the way to the breakthrough — it does not matter whether a
        // given step is "in the room" or "in the shaft", it matters that no step is further than a jump.
        //
        // This was got WRONG first, and the jump simulator caught it: a single platform 11 cells above the
        // floor, when the jump clears about 10, made the tutorial a sealed box on every seed. The rule now is
        // one number (LedgeRise) applied from the floor up, so the climb cannot have a gap the arc misses.
        //
        // Steps ALTERNATE sides of the shaft, the same trick the generator's own vertical corridors use: a
        // ledge directly above another leaves no room to stand up under it.
        var ledges = 0;
        var topLedge = floorRow;
        for (var y = floorRow - LedgeRise; y > breakthrough + 1; y -= LedgeRise)
        {
            // A step ON the ceiling line is a step with the ceiling rock immediately above it — somewhere she
            // cannot stand up. It used to be SKIPPED, and that was a sealed box waiting for the arithmetic to
            // line up: dropping a step leaves TWICE the rise, and 13 cells is three more than the jump clears.
            // It lined up the moment the room grew to make space for the pit, and the reachability check caught
            // it on every seed. NUDGED clear of the ceiling instead, the rise only ever gets SHORTER — which is
            // always climbable — and the sequence carries on from where the step actually went.
            if (Math.Abs(y - top) <= 2 && top + 3 < topLedge) y = top + 3;

            var onLeft = ledges % 2 == 0;
            var ledgeX = onLeft ? openingX - 2 : openingX + OpeningCells - LedgeWidth + 2;
            for (var x = ledgeX; x < ledgeX + LedgeWidth; x++)
                if (x >= left && x <= right) cells[x, y] = floorFlavor;
            ledges++;
            topLedge = y;
        }

        // The one-way plate sits at the TOP of the shaft, in the floor line of the room it opens into —
        // NOT in the tutorial's ceiling.
        //
        // At the ceiling it made the whole shaft a pit on the world's side: anything that wandered over the
        // hole fell 20-plus cells into the tutorial and waited there, which turned the safest room in the game
        // into the most dangerous one. At the top, the plate is the floor those enemies walk on, and crossing
        // it puts the player on solid ground in the world rather than at the bottom of a chimney.
        world.Markers.Add(new WorldMarker(WorldMarkerKind.OneWayPlatform, openingX, breakthrough,
            OpeningCells.ToString()));

        // The player starts at the far LEFT, so she walks the whole course on her way to the exit — the
        // tutorial is the route, not a wall of text she has to choose to read.
        world.Markers.RemoveAll(m => m.Type == WorldMarkerKind.PlayerSpawn);
        world.Markers.Add(new WorldMarker(WorldMarkerKind.PlayerSpawn, left + 4, floorRow));

        // The course: one station per legend entry, its sign at eye height and its apparatus on the floor.
        var legendY = floorRow - 6;
        var entries = TutorialLegend.Entries;
        var cursor = Math.Max(left + LeadIn, courseStart);
        var props = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var stationX = cursor + entry.Span / 2;
            cursor += entry.Span;

            world.Markers.Add(new WorldMarker(WorldMarkerKind.TutorialKey, stationX, legendY, i.ToString()));
            if (Furnish(world, cells, entry.Prop, stationX, floorRow, left, right, floorFlavor)) props++;
        }

        // THE HEAL GATE, in the run-up between the last station and the climb. It is the only station that
        // holds her: everything before it can be tried and left, but healing is the one lesson she will need
        // within a minute of leaving, so the tutorial insists. Placed past the flames and short of the
        // staircase's lowest ledge, so neither the pickup nor the climb is inside it.
        world.Markers.Add(new WorldMarker(WorldMarkerKind.HealGate, openingX - RunUp / 2, top,
            (floorRow - top + 1).ToString()));

        Logger.Info($"[tutorial] room carved: rows {top}..{floorRow}, x {left}..{right} " +
                    $"({right - left + 1} cells of course); exit at x{openingX}+{OpeningCells}, breaking " +
                    $"through at y{breakthrough} ({floorRow - breakthrough} cells of climb, {ledges} step(s) " +
                    $"of {LedgeRise}); {entries.Length} station(s), {props} with apparatus.");

        // The staircase's loop guarantees its top step sits in [breakthrough+2, breakthrough+1+LedgeRise], so
        // standing on it puts her at most LedgeRise rows under the plate — one jump, with margin.
        return new TutorialLayout(left + 4, floorRow, oldHeight, openingX + OpeningCells / 2, breakthrough,
            breakthrough + LedgeRise, openingX, OpeningCells);
    }

    /// <summary>
    /// Puts one station's apparatus on the floor: carves the terrain ones directly, and leaves a marker for
    /// the ones that become entities. Returns whether it placed anything.
    /// </summary>
    private static bool Furnish(GeneratedWorld world, byte[,] cells, TutorialLegend.TutorialProp prop,
        int stationX, int floorRow, int left, int right, byte floorFlavor)
    {
        switch (prop)
        {
            case TutorialLegend.TutorialProp.JumpStep:
            {
                // Sat to the RIGHT of the sign, so she reads the key and THEN meets the thing it is for
                // rather than being stopped by a wall with the answer written on top of it.
                var stepX = stationX + 2;
                for (var x = stepX; x < stepX + StepWidth; x++)
                for (var y = floorRow - StepHeight + 1; y <= floorRow; y++)
                    if (x >= left && x <= right) cells[x, y] = floorFlavor;
                return true;
            }

            case TutorialLegend.TutorialProp.SkullPile:
            {
                var pileX = stationX - PileBodies * PileStride / 2;
                for (var i = 0; i < PileBodies; i++)
                    world.Markers.Add(new WorldMarker(WorldMarkerKind.TutorialCorpse,
                        Math.Clamp(pileX + i * PileStride, left + 1, right - 1), floorRow, "skull"));
                return true;
            }

            case TutorialLegend.TutorialProp.FloatingSkull:
                world.Markers.Add(new WorldMarker(WorldMarkerKind.Enemy,
                    stationX + SkullOffset, floorRow - SkullHover, "skull"));
                return true;

            case TutorialLegend.TutorialProp.PitSkeleton:
            {
                // The pocket: open cells straight under the floor line, so it is a hole she can SEE into
                // rather than rock with an enemy hidden inside it. (Enemies draw in front of terrain, so a
                // buried skeleton would be drawn standing in the floor — visibly a bug, not a lesson.)
                var pitX = Math.Clamp(stationX - PitWidth / 2, left + 1, right - PitWidth - 1);
                for (var x = pitX; x < pitX + PitWidth; x++)
                for (var y = floorRow + 1; y <= floorRow + PitDepth; y++)
                    cells[x, y] = 0;

                // The lid: a one-way plate at the hall's own floor line. She walks over it, cannot fall in,
                // and can swing down through it — and the skeleton, which is not active on that layer and
                // cannot jump, has no way out of a pocket that is rock on every other side.
                world.Markers.Add(new WorldMarker(WorldMarkerKind.OneWayLedge, pitX, floorRow,
                    PitWidth.ToString()));
                world.Markers.Add(new WorldMarker(WorldMarkerKind.Enemy,
                    pitX + PitWidth / 2, floorRow + PitDepth, "skeleton"));
                return true;
            }

            case TutorialLegend.TutorialProp.Flames:
            {
                // ON THE FLOOR ROW, flat ground either side: a pickup she has to jump for is a platforming
                // lesson, not a healing one.
                var flameX = stationX - TutorialFlames * 4 / 2;
                for (var i = 0; i < TutorialFlames; i++)
                    world.Markers.Add(new WorldMarker(WorldMarkerKind.TutorialFlame,
                        Math.Clamp(flameX + i * 4, left + 2, right - 2), floorRow));
                return true;
            }

            default:
                return false;
        }
    }

    /// <summary>
    /// Picks the shaft's column and breakthrough row by finding a FLAT FLOOR in one of the world's lowest
    /// rooms, nearest the world's horizontal centre. Returns (-1, -1) if no room offers one.
    ///
    /// <para>"Lowest rooms" is measured by interior BOTTOM rather than by lattice row, because a template can
    /// span two slots vertically and the lattice row is only its anchor. Rooms within one room-height of the
    /// deepest are all treated as candidates, so a world whose bottom row sits at slightly different depths
    /// still offers every one of them.</para>
    ///
    /// <para>A "floor" is a row where the whole opening width is open with SOLID DIRECTLY BENEATH — the same
    /// thing the player would call standable. Scanning each candidate from its interior bottom upward finds
    /// its main floor first, which is where the plate belongs; anything higher is a platform, and coming out
    /// onto a platform in mid-room is the confusing case this exists to avoid.</para>
    /// </summary>
    private static (int OpeningX, int Breakthrough) FindBottomRoomFloor(
        GeneratedWorld world, byte[,] cells, int width, int bandTop)
    {
        if (world.Rooms.Count == 0) return (-1, -1);

        var deepest = 0;
        foreach (var room in world.Rooms)
            if (room.Interior.Y1 > deepest) deepest = room.Interior.Y1;

        // "The bottom rooms" means rooms standing on essentially the world's lowest ground — a few cells of
        // slack for templates that bottom out at slightly different depths, and no more.
        //
        // A whole room-height of slack was the first attempt and it is far too generous: it admits a room a
        // full STOREY up whenever that room's floor happens to land on the boundary, which is exactly what
        // seed 42 did — the shaft chose an arena at interior 170..225 while the real bottom rooms sat at
        // 246..301, putting the player out 76 rows above the ground the rule exists to keep her at.
        var cutoff = deepest - BottomBandSlack;
        var centre = world.WidthCells / 2;

        var bestX = -1;
        var bestY = -1;
        var bestDistance = int.MaxValue;

        foreach (var room in world.Rooms)
        {
            var (ix0, iy0, ix1, iy1) = room.Interior;
            if (iy1 < cutoff) continue;

            // EACH ROOM IS RESOLVED TO ITS OWN LOWEST FLOOR FIRST, and only then do rooms compete. Scoring
            // every qualifying row against every other room's lets a PLATFORM high inside one room win on
            // nearness-to-centre and steal the shaft — observed putting the breakthrough at y223, a hundred
            // rows above the ground it was supposed to be. A room's lowest standable run is its floor;
            // anything above that is furniture.
            var roomX = -1;
            var roomY = -1;
            for (var y = Math.Min(iy1, bandTop - 2); y >= iy0 && roomY < 0; y--)
            {
                var run = 0;
                var roomBest = int.MaxValue;
                for (var x = ix0; x <= ix1; x++)
                {
                    var standable = cells[x, y] == 0 && cells[x, y + 1] != 0;
                    run = standable ? run + 1 : 0;
                    if (run < width) continue;

                    // Within the floor, prefer the run whose CENTRE is nearest the world's, so the shaft
                    // comes out somewhere a player reads as "the middle" rather than against a side wall.
                    var startX = x - width + 1;
                    var distance = Math.Abs(startX + width / 2 - centre);
                    if (distance >= roomBest) continue;
                    roomBest = distance;
                    roomX = startX;
                    roomY = y;
                }
            }
            if (roomY < 0) continue;

            var roomDistance = Math.Abs(roomX + width / 2 - centre);
            if (roomDistance >= bestDistance) continue;
            bestDistance = roomDistance;
            bestX = roomX;
            bestY = roomY;
        }

        return (bestX, bestY);
    }

    /// <summary>The lowest already-open row above <paramref name="fromY"/> across the whole opening width,
    /// or -1 if the column is solid all the way up.</summary>
    private static int FindOpenAbove(byte[,] cells, int x0, int width, int fromY)
    {
        for (var y = fromY - 1; y >= 1; y--)
        {
            var allOpen = true;
            for (var x = x0; x < x0 + width; x++)
                if (cells[x, y] != 0) { allOpen = false; break; }
            if (allOpen) return y;
        }
        return -1;
    }
}
