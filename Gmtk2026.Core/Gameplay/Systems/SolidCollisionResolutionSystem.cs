using DefaultEcs;
using Gmtk2026.Gameplay;
using MonoDreams.Message;
using MonoDreams.System.Collision;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The engine's kinematic collision resolution, filtered to the two physical layers —
/// <see cref="CollisionLayers.Solid"/> (player vs terrain) and
/// <see cref="CollisionLayers.EnemySolid"/> (enemies vs terrain and each other). Hazard, goal,
/// and enemy-touch overlaps are sensor-style messages consumed by their own systems and must
/// never produce a positional correction (a thorn is not a wall; an enemy is not a platform).
/// </summary>
public sealed class SolidCollisionResolutionSystem(World world)
    : TransformCollisionResolutionSystem<CollisionMessage>(world)
{
    protected override void On(in CollisionMessage message)
    {
        if (message.Layer is CollisionLayers.Solid or CollisionLayers.EnemySolid) base.On(in message);
    }
}
