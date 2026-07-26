using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;

namespace Gmtk2026.Gameplay.Message;

/// <summary>"Put a collectable blue flame here." Published by <c>WorldGenSystem</c> for the tutorial room's
/// laid-out flames and answered by <c>DebrisSystem</c>, which owns life-fire entities.
///
/// <para>A message rather than a direct build, because the flame's art, drift and bob all live in
/// <c>DebrisSystem</c> — duplicating that here would be a second kind of blue flame with its own bugs.</para>
/// </summary>
public readonly record struct TutorialFlameRequest(Vector2 Position);

/// <summary>"Draw the tutorial sign for legend entry <paramref name="Index"/> here." Answered by
/// <c>TutorialSignSystem</c>.</summary>
public readonly record struct TutorialSignRequest(Vector2 Position, int Index);

/// <summary>"Lay a body of this kind on the floor here", <see cref="Position"/> being the SURFACE it rests
/// on. Answered by <c>DebrisSystem</c>, which owns what a corpse looks like.
///
/// <para>Placed rather than dropped: it arrives already at rest and with no <c>DebrisComponent</c> at all,
/// which is not a shortcut but the correct state. A body only needs the debris simulation to FIND the floor,
/// and the level already knows where the floor is — and, decisively, <c>DebrisSystem</c> clears every piece
/// of live debris on a run reset, so a placed body that carried the component would be swept away by the very
/// reset that built the room it belongs to. Landed-and-componentless is also exactly what
/// <c>AttackSystem.SmashCorpsesIn</c> treats as settled, so these are smashable from the first frame.</para>
///
/// <para><see cref="Facing"/> is the direction the blow that felled it would have been travelling, and exists
/// only to pick the mirror: the remains are drawn lying on their left, so a row of bodies all facing the same
/// way reads as a queue rather than a pile.</para>
/// </summary>
public readonly record struct TutorialCorpseRequest(Vector2 Position, EnemyKind Kind, Vector2 Facing);

/// <summary>"Put the heal gate here", <see cref="Top"/> being the top-centre of the line and
/// <see cref="Height"/> its span down to the floor. Answered by <c>HealGateSystem</c>.</summary>
public readonly record struct HealGateRequest(Vector2 Top, float Height);

/// <summary>"Demand legend entry <see cref="Index"/> of the player": its caption judders sideways and its key
/// cap flashes. Answered by <c>TutorialSignSystem</c>.
///
/// <para>A message rather than a method call so the thing doing the demanding — currently the heal gate — does
/// not have to hold a reference to the system that owns the signs. Published every frame while the demand
/// stands; the sign system keeps its own timers, so repeats are free.</para>
/// </summary>
public readonly record struct TutorialSignNudge(int Index);
