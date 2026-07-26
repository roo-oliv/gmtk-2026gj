using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Message;

/// <summary>"A chest was just unlocked" — published by <c>ChestSystem</c> as the unlock animation starts,
/// so the sound lands with the lock breaking rather than with the menu that follows it.</summary>
public readonly record struct ChestOpened(Vector2 Position, char Tier);
