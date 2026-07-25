namespace Gmtk2026.Gameplay.Component;

/// <summary>Tags the sword-slash flash quad (one per world), posed by <c>AttackSystem</c> for a
/// few frames per swing — vertical slashes only, until they get drawn effects. Runtime-only,
/// never serialized.</summary>
public sealed class SlashFlashComponent;

/// <summary>Tags the detached forward-slash effect sprite (one per world): the crescent + trail
/// from the witch FX sheet, frame-stepped and repositioned by <c>AttackSystem</c> each frame of a
/// swing with the direction locked at the press. Runtime-only, never serialized.</summary>
public sealed class SlashFxComponent;
