namespace Gmtk2026.Gameplay.Message;

/// <summary>"The player just made contact with terrain after being airborne" — on the floor, or against a
/// wall (<paramref name="OnWall"/>). Published by <c>PlayerAnimationSystem</c>, which already tracks the
/// airborne→grounded edge for its own clip changes, and answered by <c>SoundEffectsSystem</c>.</summary>
public readonly record struct PlayerLanded(bool OnWall);
