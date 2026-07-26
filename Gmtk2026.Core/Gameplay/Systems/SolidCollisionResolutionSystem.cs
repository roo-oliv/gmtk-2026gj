using DefaultEcs;
using Gmtk2026.Gameplay;
using MonoDreams.Message;
using MonoDreams.System.Collision;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The engine's kinematic collision resolution, filtered to the physical layers —
/// <see cref="CollisionLayers.Solid"/> (player vs terrain), <see cref="CollisionLayers.EnemySolid"/>
/// (enemies vs terrain and each other), and <see cref="CollisionLayers.OneWay"/> conditionally. Hazard,
/// goal, and enemy-touch overlaps are sensor-style messages consumed by their own systems and must never
/// produce a positional correction (a thorn is not a wall; an enemy is not a platform).
///
/// <para><b>ONE-WAY platforms are a filter, not a shape.</b> A contact on the one-way layer is resolved only
/// when the body is FALLING and its centre is above the platform's — so she lands on it from above and
/// passes straight through it from below. Deciding it here rather than in the engine's resolver keeps the
/// engine's collision code ignorant of a game rule, and costs one comparison on a layer almost nothing is
/// active on.</para>
///
/// <para>The one-way test itself lives in <see cref="OneWayRules"/>, because <c>PlayerContactSystem</c> has
/// to reach the SAME verdict about whether the contact was a landing — if it does not, she stands on a plate
/// that never counts as ground and cannot jump off it.</para>
/// </summary>
public sealed class SolidCollisionResolutionSystem(World world)
    : TransformCollisionResolutionSystem<CollisionMessage>(world)
{
    protected override void On(in CollisionMessage message)
    {
        switch (message.Layer)
        {
            case CollisionLayers.Solid:
            case CollisionLayers.EnemySolid:
                base.On(in message);
                return;
            case CollisionLayers.OneWay when OneWayRules.LandingFromAbove(message):
                base.On(in message);
                return;
        }
    }

}
