using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// The bestiary. Two for now, both hand-drawn (<c>EnemySprites</c>) — more will land here, and each
/// one is a value plus a branch in <c>EnemyBehaviorSystem</c>, a row in <c>EnemySpawnSystem</c>'s
/// stat table, a weight in each <c>BiomeSpec</c>'s table, and a palette card in
/// <c>GameplayLayers.TriggerTypes</c>.
/// </summary>
public enum EnemyKind
{
    /// <summary>Walking skeleton: patrols its platform, turns at walls and ledges, and walks the
    /// player down when one comes near. No jump, no flight — the ground is all it has.</summary>
    Skeleton,

    /// <summary>Flying skull: drifts around its post on a float bob, homes in on a nearby player.
    /// The bob is deliberate — it is also what keeps it from wedging itself against geometry.</summary>
    Skull,
}

public enum EnemyState
{
    Idle,
    Move,
    Windup,
    Lunge,
    Recover,
    Hurt,
}

/// <summary>Enemy brain + combat data, driven by <c>EnemyBehaviorSystem</c>. Spawned at
/// scene-authored spawn points by <c>EnemySpawnSystem</c>. Runtime-only, never serialized.</summary>
public sealed class EnemyComponent(EnemyKind kind)
{
    public EnemyKind Kind = kind;
    public EnemyState State = EnemyState.Idle;
    public float StateTimer;
    public Vector2 Home;
    public int Dir = 1;
    public float ContactDamage;

    /// <summary>Coins shaken loose by EVERY connecting hit, not by the kill — so chipping away at
    /// something tough pays as you go. Scales with the enemy's strength; the weakest gives one.</summary>
    public int CoinsPerHit = 1;

    public float MoveSpeed;
    public bool UsesGravity;

    /// <summary>Per-enemy phase for anything that oscillates (the skull's float), so a crowd of them
    /// never moves in lockstep. Seeded from the spawn position: deterministic, and free.</summary>
    public float Phase;

    /// <summary>How many countdown cycles this enemy has SURVIVED (0 = the low-level spawn). Each
    /// cycle multiplies its damage and health by <c>PlayerTuning.CyclePowerStep</c>; the tier also
    /// drives its tint so a hardened survivor reads at a glance.</summary>
    public int Tier;
}
