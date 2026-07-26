using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Message;

/// <summary>"A blue fire was just walked into." Published by <c>LifeFireSystem</c> at the moment of
/// contact — the sound belongs here, but the FLAME DOES NOT COUNT YET: it is credited by
/// <c>FlameFlightSystem</c> when its particles reach the HUD slot, so the row lighting up is the end of
/// the animation rather than the start of it.</summary>
/// <param name="WorldPosition">Where it was collected, in world space — the flight converts it.</param>
/// <param name="SlotIndex">Which flame slot this one will light, decided at pickup so several in flight
/// at once each land on their own slot.</param>
public readonly record struct FlameCollected(Vector2 WorldPosition, int SlotIndex);
