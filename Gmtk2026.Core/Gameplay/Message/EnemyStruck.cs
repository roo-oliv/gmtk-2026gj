using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;

namespace Gmtk2026.Gameplay.Message;

/// <summary>
/// A slash CONNECTED with an enemy (it may or may not have killed it). <c>DebrisSystem</c> answers by
/// shaking <see cref="Coins"/> coins loose along <see cref="HitDirection"/>.
///
/// <para>Published by <c>AttackSystem</c> per enemy per damage window. The drop is a consequence of the
/// hit, not of the kill, so chipping away at something tough pays as you go.</para>
/// </summary>
public readonly record struct EnemyStruck(Vector2 Position, Vector2 HitDirection, int Coins);
