namespace Gmtk2026.Gameplay.Component;

/// <summary>Tags the healing sparkle sprite (one per world), positioned and shown by
/// <c>FlameHealSystem</c> while flames are going in and transparent the rest of the time. Runtime-only,
/// never serialized — the same shape as <c>SlashFxComponent</c>, and for the same reason: one long-lived
/// entity is cheaper and steadier than spawning an effect per heal.</summary>
public sealed class HealFxComponent;
