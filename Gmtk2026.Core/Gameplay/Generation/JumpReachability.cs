using System;
using System.Collections.Generic;

namespace Gmtk2026.Gameplay.Generation;

/// <summary>
/// Can the player actually GET there? A flood fill over open space says "these cells are connected";
/// it cannot say "that ledge is 14 cells up, which is four cells past the jump". This answers the
/// second question, by simulating the real jump with the real numbers.
///
/// <para><b>How.</b> Standable cells (open, rock underfoot, headroom for the body) are the graph's
/// nodes. Edges come from SIMULATING the player: walk a step, or jump with
/// <see cref="MoveSet.JumpSpeed"/> held for <see cref="MoveSet.VarJumpSeconds"/> then falling under
/// gravity, at the game's own fixed 60Hz step, sweeping the body box against the cells and recording
/// where it lands. Three horizontal intents per jump (left / neutral / right) and a plain walk-off
/// fall cover the moves the controller actually offers. The simulation is deliberately CONSERVATIVE —
/// no wall-jumps, no pogo, no mid-air turn — so "reachable" is a promise, and anything it rejects is
/// something a player might also fail to do.</para>
///
/// <para>Used twice: a room template is rejected at build time if any of its floor is unreachable
/// from its entrances (that is what catches a ceiling passage nobody can enter), and the assembled
/// world is checked spawn → exit → every room before it ships to the player.</para>
/// </summary>
public static class JumpReachability
{
    /// <summary>The movement numbers reachability depends on, in the units the simulation uses
    /// (pixels and seconds — mirror them from <c>PlayerTuning</c>).</summary>
    public readonly record struct MoveSet(
        float JumpSpeed,        // negative: vy at takeoff
        float VarJumpSeconds,   // how long the takeoff speed is sustained while held
        float Gravity,
        float MaxFall,
        float RunSpeed,
        float BodyWidth,
        float BodyHeight)
    {
        /// <summary>The player as the game tunes it (see <c>PlayerTuning</c>), with the run speed the
        /// generator should design for: item-free, because a loaded-down player is the player's own
        /// choice and levels must not require dropping items to be traversable.</summary>
        public static MoveSet Default => new(
            JumpSpeed: -285f, VarJumpSeconds: 0.21f, Gravity: 1950f, MaxFall: 530f,
            RunSpeed: 144f, BodyWidth: 8f, BodyHeight: 18f);
    }

    private const float Step = 1f / 60f;      // the game's fixed timestep — same arc the player flies
    private const float MaxFlightSeconds = 2f; // a jump or fall that has not landed by then is a pit

    /// <summary>
    /// Standable cells reachable from <paramref name="starts"/>, by walking, jumping and falling.
    /// <paramref name="solid"/> answers "does this cell block the body" (out-of-bounds should read as
    /// solid or the simulation walks off the map).
    /// </summary>
    public static HashSet<(int X, int Y)> Reachable(
        Func<int, int, bool> solid, IEnumerable<(int X, int Y)> starts, float cellSize, MoveSet moves)
    {
        var reached = new HashSet<(int X, int Y)>();
        var queue = new Queue<(int X, int Y)>();
        foreach (var start in starts)
            if (reached.Add(start)) queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();

            // Walking: the neighbour cell, and one step up or down (a 1-cell rise is a step, not a jump).
            for (var dx = -1; dx <= 1; dx += 2)
            for (var dy = -1; dy <= 1; dy++)
            {
                var (nx, ny) = (x + dx, y + dy);
                if (!IsStandable(solid, nx, ny, cellSize, moves)) continue;
                if (dy == -1 && solid(x, y - 1)) continue;    // no headroom to step up
                if (reached.Add((nx, ny))) queue.Enqueue((nx, ny));
            }

            // Jumps and walk-off falls: simulate, collect landings.
            foreach (var landing in Flights(solid, x, y, cellSize, moves))
                if (reached.Add(landing)) queue.Enqueue(landing);
        }
        return reached;
    }

    /// <summary>Where the player can LAND starting from standing on (<paramref name="x"/>,
    /// <paramref name="y"/>): a full-hold jump drifting left / straight / right, and stepping off the
    /// edge each way.</summary>
    private static IEnumerable<(int X, int Y)> Flights(
        Func<int, int, bool> solid, int x, int y, float cellSize, MoveSet moves)
    {
        for (var intent = -1; intent <= 1; intent++)
        {
            var jump = Simulate(solid, x, y, intent, jumping: true, cellSize, moves);
            if (jump.HasValue) yield return jump.Value;
        }
        for (var intent = -1; intent <= 1; intent += 2)
        {
            var fall = Simulate(solid, x, y, intent, jumping: false, cellSize, moves);
            if (fall.HasValue) yield return fall.Value;
        }
    }

    /// <summary>
    /// One flight, stepped at the game's own timestep: takeoff (or a walk-off), gravity, a swept body
    /// box against the cells, and the cell it comes to rest on. Null when it never lands (a pit, or it
    /// leaves the region) — which is itself the answer to "is that gap crossable".
    /// </summary>
    private static (int X, int Y)? Simulate(
        Func<int, int, bool> solid, int startX, int startY, int intent, bool jumping,
        float cellSize, MoveSet moves)
    {
        // Body centred horizontally on the start cell, feet on the cell's bottom edge.
        var px = (startX + 0.5f) * cellSize;
        var py = (startY + 1f) * cellSize - moves.BodyHeight / 2f;
        var vy = jumping ? moves.JumpSpeed : 0f;
        var vx = intent * moves.RunSpeed;
        var held = 0f;

        for (var t = 0f; t < MaxFlightSeconds; t += Step)
        {
            // Vertical: the takeoff speed is sustained while "held", then gravity takes over.
            if (jumping && held < moves.VarJumpSeconds)
            {
                held += Step;
                vy = moves.JumpSpeed;
            }
            else
            {
                vy = MathF.Min(vy + moves.Gravity * Step, moves.MaxFall);
            }

            // Horizontal sweep first, then vertical — the order the game's own resolution uses.
            var nextX = px + vx * Step;
            if (!BodyFits(solid, nextX, py, cellSize, moves)) vx = 0f;
            else px = nextX;

            var nextY = py + vy * Step;
            if (BodyFits(solid, px, nextY, cellSize, moves))
            {
                py = nextY;
                continue;
            }

            // Blocked vertically: landing if we were falling, else a bonked ceiling (keep rising/falling).
            if (vy > 0)
            {
                var cellX = (int)MathF.Floor(px / cellSize);
                var cellY = (int)MathF.Floor((py + moves.BodyHeight / 2f - 0.01f) / cellSize);
                return IsStandable(solid, cellX, cellY, cellSize, moves) ? (cellX, cellY) : null;
            }
            vy = 0f;
            held = moves.VarJumpSeconds; // a bumped head ends the sustain, as in the controller
        }
        return null;
    }

    /// <summary>Whether the body box centred at (<paramref name="px"/>, <paramref name="py"/>) is
    /// clear of solid cells.</summary>
    private static bool BodyFits(Func<int, int, bool> solid, float px, float py, float cellSize, MoveSet moves)
    {
        var left = px - moves.BodyWidth / 2f + 0.01f;
        var right = px + moves.BodyWidth / 2f - 0.01f;
        var top = py - moves.BodyHeight / 2f + 0.01f;
        var bottom = py + moves.BodyHeight / 2f - 0.01f;

        var x0 = (int)MathF.Floor(left / cellSize);
        var x1 = (int)MathF.Floor(right / cellSize);
        var y0 = (int)MathF.Floor(top / cellSize);
        var y1 = (int)MathF.Floor(bottom / cellSize);

        for (var cx = x0; cx <= x1; cx++)
        for (var cy = y0; cy <= y1; cy++)
            if (solid(cx, cy)) return false;
        return true;
    }

    /// <summary>Whether the player can STAND on cell (<paramref name="x"/>, <paramref name="y"/>):
    /// rock directly below, and the body's worth of clear space above.</summary>
    public static bool IsStandable(Func<int, int, bool> solid, int x, int y, float cellSize, MoveSet moves)
    {
        if (solid(x, y) || !solid(x, y + 1)) return false;
        var px = (x + 0.5f) * cellSize;
        var py = (y + 1f) * cellSize - moves.BodyHeight / 2f;
        return BodyFits(solid, px, py, cellSize, moves);
    }

    /// <summary>Every standable cell in a rect — the candidate set a check runs over.</summary>
    public static List<(int X, int Y)> StandableCells(
        Func<int, int, bool> solid, int x0, int y0, int x1, int y1, float cellSize, MoveSet moves)
    {
        var cells = new List<(int X, int Y)>();
        for (var x = x0; x <= x1; x++)
        for (var y = y0; y <= y1; y++)
            if (IsStandable(solid, x, y, cellSize, moves)) cells.Add((x, y));
        return cells;
    }
}
