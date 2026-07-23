namespace Gmtk2026.Gameplay.Message;

public enum RunResetReason
{
    /// <summary>The countdown ran out (last petal fell).</summary>
    OutOfTime,
    /// <summary>A thorn hit emptied the last flower.</summary>
    Death,
    /// <summary>Manual reset (R).</summary>
    Manual,
    /// <summary>The goal was reached (reset after the celebration beat).</summary>
    Cleared,
}

/// <summary>Requests a full run reset — everything resets each run: player back at spawn, petals
/// refilled, checkpoints re-armed. Consumed by <c>RunFlowSystem</c>.</summary>
public readonly record struct RunReset(RunResetReason Reason);
