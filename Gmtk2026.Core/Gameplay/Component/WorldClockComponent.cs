namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// THE countdown — now a CYCLE clock. It ticks one 100-second cycle down on the HUD's top-right
/// corner; at zero, half the world's enemies die and the survivors harden
/// (<c>WorldCycleSystem</c>), the multiplier steps, and the clock resets for the next cycle. When
/// only ONE enemy is left the cycle is over and the clock rests at zero. The inventory menu
/// freezes it (strategic pause); <c>Frozen</c> also holds it during a celebration; <c>DebugPaused</c>
/// is the T toggle for feel-testing. Lives on the player entity — runtime-only, never serialized.
/// </summary>
public sealed class WorldClockComponent(float cycleSeconds)
{
    public float Remaining = cycleSeconds;
    public bool Frozen;      // system-driven (goal celebration)
    public bool DebugPaused; // T toggle

    /// <summary>Cycles completed so far (0 on a fresh run) — the enemy tier the survivors are at.</summary>
    public int Cycle;

    /// <summary>The survivors' accumulated damage/health multiplier (1.0 on a fresh run).</summary>
    public float Multiplier = 1f;
}
