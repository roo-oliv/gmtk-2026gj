using DefaultEcs;
using Microsoft.Xna.Framework;
using MonoDreams.Component;
using MonoDreams.Component.Physics;

namespace Gmtk2026.Gameplay;

/// <summary>Shared player plumbing for the respawn/reset paths.</summary>
public static class PlayerOps
{
    /// <summary>
    /// Teleports the player: position set AND committed (so the next frame's swept collision sees a
    /// zero delta instead of sweeping the whole death→respawn line), velocity zeroed.
    /// </summary>
    public static void Teleport(Entity player, Vector2 position)
    {
        var transform = player.Get<TransformComponent>();
        transform.Position = position;
        transform.CommitPosition();

        var velocity = player.Get<VelocityComponent>();
        velocity.Current = Vector2.Zero;
        velocity.Last = Vector2.Zero;
    }
}
