namespace Gmtk2026.Gameplay.Message;

/// <summary>
/// The countdown reached zero: <c>WorldCycleSystem</c> should cull half the world's enemies and
/// harden the survivors, then restart the clock. Published by <c>WorldClockSystem</c> once per
/// expiry (never while only one enemy remains — that is the end of the cycle chain).
/// </summary>
public readonly record struct CycleAdvance;
