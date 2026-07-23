namespace Gmtk2026.Gameplay;

/// <summary>
/// The game's collision-layer ids (the engine filters collider pairs by shared layer, and each
/// <c>CollisionMessage</c> carries the layer it fired on). Who collides with whom:
/// <list type="bullet">
///   <item>Player collider: active on {Solid, Hazard, Goal, Enemy}.</item>
///   <item>Terrain: passive on {Solid, EnemySolid} — both player and enemies stand on it, but
///   they resolve on DIFFERENT layers so player↔enemy contact is never a physical push.</item>
///   <item>Enemies: active on {Enemy, EnemySolid} — EnemySolid resolves them against terrain
///   (and separates enemy↔enemy); Enemy-layer contacts with the player are pure sensor messages
///   consumed by <c>EnemyContactSystem</c> (touch damage).</item>
///   <item>Thorns: passive {Hazard}; the exit zone: passive {Goal} — sensors only.</item>
/// </list>
/// The physical resolution honors <see cref="Solid"/> and <see cref="EnemySolid"/> messages only.
/// </summary>
public static class CollisionLayers
{
    public const int Solid = 0;
    public const int Hazard = 1;
    public const int Goal = 2;
    public const int Enemy = 3;
    public const int EnemySolid = 4;
}
