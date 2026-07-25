namespace Gmtk2026.Gameplay.Component;

/// <summary>Rose-bush thorns: touching them costs health and rewinds the player to the last
/// stable ground. Pairs with a passive <c>BoxCollider</c> on <c>CollisionLayers.Hazard</c>.
/// Scene-authored (<c>gmtk.Hazard</c>).</summary>
public sealed class HazardComponent;

/// <summary>The run's starting point — the player entity is spawned at this entity's Transform and
/// runs reset here. Exactly one per world, at one edge. Scene-authored (<c>gmtk.PlayerSpawn</c>).</summary>
public sealed class PlayerSpawnComponent;

/// <summary>The world's exit: touching it banks the remaining clock and clears the world. Sits at
/// the edge opposite the spawn. Pairs with a passive <c>BoxCollider</c> on
/// <c>CollisionLayers.Goal</c>. Scene-authored (<c>gmtk.Goal</c>).</summary>
public sealed class GoalComponent;

/// <summary>An enemy spawn point: <c>EnemySpawnSystem</c> creates a live enemy of
/// <see cref="Kind"/> here at world start and on every reset. Scene-authored
/// (<c>gmtk.EnemySpawn</c>).</summary>
public sealed class EnemySpawnComponent
{
    /// <summary>A bestiary name — "skeleton" | "skull" (see <c>EnemyKind</c>). Unknown names spawn a
    /// skeleton and are reported, so a scene authored against an older bestiary still plays.</summary>
    public string Kind = "skeleton";
}

/// <summary>A chest CANDIDATE spot: at world start (and each reset) <c>ChestSystem</c> deals the
/// world's chest tiers across these spots semi-randomly — 3 high, 5 medium, 10 low. Scene-authored
/// (<c>gmtk.ChestSpawn</c>).</summary>
public sealed class ChestSpawnComponent;

/// <summary>The runtime chest state a spot carries once a tier lands on it ('H'/'M'/'L'): the
/// opening cost and whether it has been opened this run. Runtime-only.</summary>
public sealed class ChestComponent(char tier, int cost)
{
    public char Tier = tier;
    public int Cost = cost;
    public bool Opened;
}

/// <summary>The mid-world gate the boss guards: a solid wall that opens (collider disabled,
/// sprite dimmed) when the boss dies, and closes again on reset. Scene-authored
/// (<c>gmtk.Gate</c>).</summary>
public sealed class GateComponent
{
    public bool Open;
}

/// <summary>An item lying in the world (dropped from the inventory): walk over it to pick it back
/// up after a short delay. Runtime-only.</summary>
public sealed class DroppedItemComponent(ItemDef item, float pickupAt)
{
    public ItemDef Item = item;
    public float PickupAt = pickupAt;
}
