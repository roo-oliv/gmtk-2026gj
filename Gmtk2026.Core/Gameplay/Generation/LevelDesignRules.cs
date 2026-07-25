using System;
using System.Collections.Generic;
using System.Text;

namespace Gmtk2026.Gameplay.Generation;

/// <summary>One cell that breaks a design rule: which rule, where, and by how much.</summary>
public readonly record struct DesignViolation(string Rule, int X, int Y, int Measured, int Required);

/// <summary>
/// The BREATHING-ROOM dials, in cells (one cell = 8px; the player body is 1 cell wide and 2.25 tall,
/// and a full-hold jump rises ~10 cells and carries ~14).
///
/// <para>Every number is a player measurement, not a taste: <see cref="MinOpenHeight"/> is "a body
/// fits with room to move", <see cref="MinHeadroom"/> is "a body can JUMP here" (stand 2.25 + the
/// ~4 cells a jump needs to be worth anything), <see cref="MinOpenWidth"/> is "wide enough to fit AND
/// walk a little" rather than the 1 cell the collider strictly needs, and
/// <see cref="MinSolidRun"/> is the thinnest slab that still reads as terrain instead of a shelf.</para>
/// </summary>
public sealed class DesignLimits
{
    /// <summary>Cells of vertical open space any pocket must have — under this, no body fits and the
    /// space is dead (this is the rule that catches two platforms stacked with a slit between them).</summary>
    public int MinOpenHeight = 4;

    /// <summary>Cells of horizontal open space any passage must have: fit (1) plus room to walk. Four
    /// cells is 32px against an 8px body — three body widths of walking room — and it is also the
    /// coarsest this rule can be on a 4-cell block grid, where the smallest gap between two masses is
    /// one block. Authored layouts leave two blocks between masses and clear it twice over.</summary>
    public int MinOpenWidth = 4;

    /// <summary>Cells of clear space above a surface the player can stand on — enough to JUMP from,
    /// not merely to crouch in. A surface with less is somewhere you can arrive and not leave.</summary>
    public int MinHeadroom = 6;

    /// <summary>Thinnest solid slab allowed in either axis: no 1-cell spikes, no 2-cell shelves.</summary>
    public int MinSolidRun = 3;

    /// <summary>Shortest standable run that counts as a surface (land on it, take a step).</summary>
    public int MinStandRun = 4;

    public static DesignLimits Default => new();
}

/// <summary>What a design check found: a count per rule, a few example cells per rule, and one line
/// fit for a log.</summary>
public sealed class DesignReport
{
    public readonly Dictionary<string, int> Counts = new();
    public readonly List<DesignViolation> Samples = new();

    public int Total
    {
        get
        {
            var total = 0;
            foreach (var (_, count) in Counts) total += count;
            return total;
        }
    }

    public bool Clean => Total == 0;

    public void Add(DesignViolation violation, int maxSamplesPerRule)
    {
        Counts[violation.Rule] = Counts.TryGetValue(violation.Rule, out var n) ? n + 1 : 1;
        var samples = 0;
        foreach (var sample in Samples)
            if (sample.Rule == violation.Rule) samples++;
        if (samples < maxSamplesPerRule) Samples.Add(violation);
    }

    public string Summary()
    {
        if (Clean) return "clean";
        var sb = new StringBuilder();
        foreach (var (rule, count) in Counts)
        {
            if (sb.Length > 0) sb.Append(", ");
            sb.Append($"{rule} x{count}");
            foreach (var sample in Samples)
            {
                if (sample.Rule != rule) continue;
                sb.Append($" (e.g. {sample.X},{sample.Y}: {sample.Measured}<{sample.Required})");
                break;
            }
        }
        return sb.ToString();
    }
}

/// <summary>
/// The level-design checker: the same idea as the autotile rules, but for SHAPE instead of skin — a
/// set of named placement rules a layout must satisfy, checked programmatically over cells so a bad
/// arrangement is a build-time number rather than something the player discovers.
///
/// <para><b>Why this exists.</b> The generator used to paint a climbing ledge wherever a room needed
/// one, with no idea what was already there — so two ledges could end up three cells apart with a
/// single cell of air between them: connected on paper, and in the game a pair of platforms stacked
/// with nowhere to stand. Jump-reachability cannot see it (a cell nobody can stand in is not a cell
/// the check wants), which is exactly why breathing room needs rules of its own.</para>
///
/// <para><b>The rules</b> (see <see cref="DesignLimits"/> for the numbers):</para>
/// <list type="bullet">
///   <item><c>squeeze</c> — an open pocket too short for a body: the stacked-platform bug, by name.</item>
///   <item><c>aisle</c> — an open passage too narrow to walk in, not merely too narrow to fit in.</item>
///   <item><c>headroom</c> — a standable surface you cannot jump from.</item>
///   <item><c>thin</c> — a solid slab under <see cref="DesignLimits.MinSolidRun"/> in both axes: the
///   thin-walls/thin-platforms look, caught as geometry rather than left to the eye.</item>
///   <item><c>perch</c> — a standable run too short to land on and take a step.</item>
/// </list>
///
/// <para>Cheap enough to run on the whole world every generate (a few passes over the cells), so it
/// runs as an assertion, not as an occasional audit.</para>
/// </summary>
public static class LevelDesignRules
{
    /// <summary>
    /// Checks the rect (<paramref name="x0"/>,<paramref name="y0"/>)-(<paramref name="x1"/>,
    /// <paramref name="y1"/>) against <paramref name="limits"/>. <paramref name="solid"/> answers
    /// "does this cell block the body" — lava and water are NOT solid (they are crossable, and a
    /// pool is not a squeeze).
    /// </summary>
    public static DesignReport Check(
        Func<int, int, bool> solid, int x0, int y0, int x1, int y1,
        float cellSize, JumpReachability.MoveSet moves,
        DesignLimits? limits = null, int maxSamplesPerRule = 4)
    {
        var lim = limits ?? DesignLimits.Default;
        var report = new DesignReport();
        var w = x1 - x0 + 1;
        var h = y1 - y0 + 1;
        if (w <= 0 || h <= 0) return report;

        // Run lengths of the maximal same-kind run through every cell, in both axes. One pass per
        // axis: walk a row/column, find each maximal run, write its length to every cell in it.
        var openWide = new int[w, h];
        var openTall = new int[w, h];
        var rockWide = new int[w, h];
        var rockTall = new int[w, h];

        for (var y = 0; y < h; y++)
        {
            var start = 0;
            while (start < w)
            {
                var isSolid = solid(x0 + start, y0 + y);
                var end = start;
                while (end + 1 < w && solid(x0 + end + 1, y0 + y) == isSolid) end++;
                var length = end - start + 1;
                for (var x = start; x <= end; x++)
                    if (isSolid) rockWide[x, y] = length;
                    else openWide[x, y] = length;
                start = end + 1;
            }
        }

        for (var x = 0; x < w; x++)
        {
            var start = 0;
            while (start < h)
            {
                var isSolid = solid(x0 + x, y0 + start);
                var end = start;
                while (end + 1 < h && solid(x0 + x, y0 + end + 1) == isSolid) end++;
                var length = end - start + 1;
                for (var y = start; y <= end; y++)
                    if (isSolid) rockTall[x, y] = length;
                    else openTall[x, y] = length;
                start = end + 1;
            }
        }

        for (var x = 0; x < w; x++)
        for (var y = 0; y < h; y++)
        {
            var cx = x0 + x;
            var cy = y0 + y;
            if (solid(cx, cy))
            {
                // A slab is thin when it is thin in BOTH axes: a long 4-cell-thick platform is fine
                // (tall run 4), a tall 4-cell-wide pillar is fine (wide run 4), a 2x2 nub is not.
                var thickness = Math.Min(rockWide[x, y], rockTall[x, y]);
                if (thickness < lim.MinSolidRun)
                    report.Add(new DesignViolation("thin", cx, cy, thickness, lim.MinSolidRun), maxSamplesPerRule);
                continue;
            }

            // An open cell hemmed in vertically or horizontally. Runs clipped by the rect edge are
            // skipped: a room's own check must not fail on the passage its doorway will become.
            var tall = openTall[x, y];
            if (tall < lim.MinOpenHeight && !TouchesEdge(y, tall, h, openTall, x, vertical: true))
                report.Add(new DesignViolation("squeeze", cx, cy, tall, lim.MinOpenHeight), maxSamplesPerRule);

            var wide = openWide[x, y];
            if (wide < lim.MinOpenWidth && !TouchesEdge(x, wide, w, openWide, y, vertical: false))
                report.Add(new DesignViolation("aisle", cx, cy, wide, lim.MinOpenWidth), maxSamplesPerRule);
        }

        // Surfaces: headroom over each standable cell, and how long a run of them is.
        for (var y = 0; y < h; y++)
        {
            var run = 0;
            for (var x = 0; x <= w; x++)
            {
                var standable = x < w && JumpReachability.IsStandable(solid, x0 + x, y0 + y, cellSize, moves);
                if (standable)
                {
                    run++;
                    var headroom = openTall[x, y];
                    if (headroom < lim.MinHeadroom)
                        report.Add(new DesignViolation("headroom", x0 + x, y0 + y, headroom, lim.MinHeadroom),
                            maxSamplesPerRule);
                    continue;
                }
                if (run > 0 && run < lim.MinStandRun)
                    report.Add(new DesignViolation("perch", x0 + x - run, y0 + y, run, lim.MinStandRun),
                        maxSamplesPerRule);
                run = 0;
            }
        }

        return report;
    }

    /// <summary>Whether an open run runs into the checked rect's edge — the run's real length is
    /// unknown there (it continues into the corridor the generator will cut), so it is not judged.</summary>
    private static bool TouchesEdge(int index, int length, int extent, int[,] runs, int other, bool vertical)
    {
        // The run through `index` spans [index - k, index - k + length); it touches an edge when it
        // reaches 0 or extent - 1. Walk back to the run's start using the equal run lengths.
        var start = index;
        while (start > 0 && (vertical ? runs[other, start - 1] : runs[start - 1, other]) == length) start--;
        return start == 0 || start + length >= extent;
    }

    /// <summary>Whether a rect of cells could take a platform without crowding what is already
    /// there: <paramref name="limits"/>' headroom above it and open height below it, both clear.
    /// The generator asks this BEFORE painting a climbing ledge — the check that stops a repair
    /// ladder from landing three cells over a room's own terrace.</summary>
    public static bool CanPlacePlatform(
        Func<int, int, bool> solid, int x0, int y0, int x1, int y1, DesignLimits? limits = null)
    {
        var lim = limits ?? DesignLimits.Default;

        for (var x = x0; x <= x1; x++)
        {
            // Above: the ledge's own surface needs headroom, so nothing solid within MinHeadroom.
            for (var y = y0 - lim.MinHeadroom; y < y0; y++)
                if (solid(x, y)) return false;

            // Below: whatever is under the ledge has to stay somewhere a player can USE — so the test
            // is the headroom this slab would leave, not merely whether a body fits under it. Rock
            // directly beneath is fine (the slab merges into a mass); a surface five cells down is
            // exactly the crowded pair this whole check exists to prevent, seen from above.
            var gap = 0;
            for (var y = y1 + 1; y <= y1 + lim.MinHeadroom; y++)
            {
                if (solid(x, y)) break;
                gap++;
            }
            if (gap is > 0 && gap < lim.MinHeadroom) return false;
        }
        return true;
    }
}
