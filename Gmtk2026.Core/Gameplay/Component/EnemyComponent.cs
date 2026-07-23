using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

public enum EnemyKind
{
    /// <summary>Patrols its platform, turns at edges and walls. Contact damage.</summary>
    Walker,
    /// <summary>Hovers with a bob; drifts toward the player in range, home otherwise.</summary>
    Flyer,
    /// <summary>Waits; telegraphed windup, then a fast horizontal lunge. Hits hard.</summary>
    Lunger,
    /// <summary>The world boss: a heavier, leashed lunger guarding the mid-world gate.</summary>
    Boss,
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
    public int Bounty;
    public float MoveSpeed;
    public bool UsesGravity;
}
