using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Message;

/// <summary>"A coin was just picked up" — at the moment of PICKUP, not when its flight to the HUD counter
/// lands. The sound belongs to the moment the player touches it (that is the feedback they asked for by
/// walking into it); the wallet credit deliberately waits for the coin to arrive (see
/// <c>CoinFlightComponent</c>).</summary>
public readonly record struct CoinCollected(Vector2 Position, int Value);
