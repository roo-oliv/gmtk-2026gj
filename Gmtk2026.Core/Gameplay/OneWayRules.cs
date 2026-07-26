using DefaultEcs;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Physics;
using MonoDreams.Message;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The ONE definition of "is this body landing on a one-way platform from above?".
///
/// <para>It lives here because TWO systems have to agree about it, and they were not going to by accident.
/// <c>SolidCollisionResolutionSystem</c> uses it to decide whether to correct the body, and
/// <c>PlayerContactSystem</c> uses it to decide whether the contact counts as GROUND. Getting only the first
/// one right is exactly the bug this file was written for: she stood on the plate, nothing set
/// <see cref="PlayerStateComponent.Grounded"/> because that system only listened for the Solid layer, her
/// coyote time ran out, and she could not jump off a platform she was visibly standing on.</para>
///
/// <para><b>Velocity AND position, not the contact normal.</b> Velocity alone lets her catch the lip on the
/// way up if she is already cresting; position alone lets a correction from below shove her up through it.
/// The normal would work too, but its sign convention is the engine's business and this test does not need
/// to know it.</para>
/// </summary>
public static class OneWayRules
{
    /// <summary>Slack, in world pixels, for a body that has already sunk a pixel or two into the lip on the
    /// frame it is caught — without it, a fast fall clips through the plate it should have landed on.</summary>
    private const float Slack = 6f;

    public static bool LandingFromAbove(in CollisionMessage message)
    {
        var body = message.BodyA;
        var platform = message.ColliderB;
        if (!body.IsAlive || !platform.IsAlive) return false;
        if (!body.Has<VelocityComponent>() || !body.Has<TransformComponent>()) return false;
        if (!platform.Has<TransformComponent>()) return false;

        // Falling? Screen Y grows downward, so a positive Y velocity is a fall.
        if (body.Get<VelocityComponent>().Current.Y < 0f) return false;

        // Above it? Measured at the body's FEET against the platform's TOP, so a tall body whose centre is
        // below the lip still counts as landing rather than as clipping through.
        var feet = body.Get<TransformComponent>().Position.Y + (body.Has<BoxColliderComponent>()
            ? body.Get<BoxColliderComponent>().Size.Y / 2f
            : 0f);
        var top = platform.Get<TransformComponent>().Position.Y - (platform.Has<BoxColliderComponent>()
            ? platform.Get<BoxColliderComponent>().Size.Y / 2f
            : 0f);
        return feet <= top + Slack;
    }
}
