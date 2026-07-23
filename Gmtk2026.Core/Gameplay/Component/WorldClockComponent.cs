namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// THE countdown: the world's clock, ticking down on the HUD's top-right corner. Reach the exit
/// before it hits zero or the run ends; leftover time is the bonus banked for the next world
/// (single-world prototype: it's reported on clear). The inventory menu freezes it (strategic
/// pause); <c>Frozen</c> also holds it during the clear celebration; <c>DebugPaused</c> is the
/// T toggle for feel-testing. Lives on the player entity — runtime-only, never serialized.
/// </summary>
public sealed class WorldClockComponent(float worldSeconds)
{
    public float Remaining = worldSeconds;
    public bool Frozen;      // system-driven (goal celebration)
    public bool DebugPaused; // T toggle
}
