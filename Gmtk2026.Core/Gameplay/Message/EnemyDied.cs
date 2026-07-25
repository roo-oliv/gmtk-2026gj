using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;

namespace Gmtk2026.Gameplay.Message;

/// <summary>
/// An enemy is gone. <c>DebrisSystem</c> answers by leaving its BODY behind — arcing off along
/// <see cref="HitDirection"/> with the momentum of the blow, landing, and staying there as decoration —
/// and, when <see cref="Rewards"/> is set, by shedding the one blue life fire a kill is worth.
///
/// <para><see cref="Rewards"/> is what separates a kill from a CULL: when the countdown cycles it takes
/// half the world's enemies with it (<c>WorldCycleSystem</c>), and those deaths are not the player's
/// doing — the bodies pile up, but no life and no coins come out of them. Killing things yourself is the
/// only thing that pays.</para>
/// </summary>
public readonly record struct EnemyDied(EnemyKind Kind, Vector2 Position, Vector2 HitDirection, bool Rewards);
