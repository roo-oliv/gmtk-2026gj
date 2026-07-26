using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Message;

/// <summary>"The player started a swing" — whether or not it connects. Distinct from
/// <c>EnemyStruck</c>: the whiff and the hit are different sounds, and hearing only the hit makes the
/// attack feel unresponsive when you miss.</summary>
public readonly record struct AttackSwung(Vector2 Position);
