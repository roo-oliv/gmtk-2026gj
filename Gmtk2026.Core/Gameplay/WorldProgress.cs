using DefaultEcs;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Which WORLD the run is in, and what that costs the player — shared state in the manner of
/// <c>TutorialGate</c>, <c>PauseGate</c> and <c>HudAnchors</c>, for the several systems that scale with it.
///
/// <para><b>A run is now a ladder of worlds, not one arena.</b> Beating the Necromancer regenerates
/// everything and drops her back in the tutorial band a world deeper, keeping her items and multipliers.
/// The scaling is deliberately lopsided: a few more bodies (<see cref="CountScale"/>), noticeably harder
/// ones (<see cref="StrengthScale"/>), and much tougher ones (<see cref="HealthScale"/>). Health climbs
/// fastest because it is the stat her own items answer most directly — damage stacks multiplicatively, so
/// without an enemy pool that grows faster than linearly, world three is easier than world one.</para>
///
/// <para><b>Compounding, not additive.</b> Each is raised to the power of the world index, so the curve is
/// the same shape as the player's own item stacking, which is what keeps the two in a conversation.</para>
/// </summary>
public sealed class WorldProgress
{
    /// <summary>0 for the first world. Every Necromancer defeat adds one.</summary>
    public int Index;

    /// <summary>Human-facing world number, from 1.</summary>
    public int Number => Index + 1;

    /// <summary>Whether the COUNTDOWN SPELL dialog still owes her an appearance in this world. Set on
    /// entering a world, cleared when she dismisses it — so it shows once per world and the later casts in
    /// the same world play silently.</summary>
    public bool DialogPending = true;

    /// <summary>Whether the tutorial band should hold her at the heal gate. Only the FIRST world does: by
    /// world two she has demonstrably healed, and a wall repeating a lesson she has passed is a wall.</summary>
    public bool HealGateArmed => Index == 0;

    private const float CountBase = 1.1f;
    private const float StrengthBase = 1.2f;
    private const float HealthBase = 1.3f;

    public float CountScale => Pow(CountBase, Index);
    public float StrengthScale => Pow(StrengthBase, Index);
    public float HealthScale => Pow(HealthBase, Index);

    /// <summary>How much better this world's chests roll. Small and additive, unlike the enemy dials: a
    /// steep loot curve would outrun the difficulty it is supposed to answer.</summary>
    public float LootBonus => Index * 0.06f;

    public void Reset()
    {
        Index = 0;
        DialogPending = true;
    }

    public void Advance()
    {
        Index++;
        DialogPending = true;
    }

    private static float Pow(float b, int n)
    {
        var v = 1f;
        for (var i = 0; i < n; i++) v *= b;
        return v;
    }
}

/// <summary>
/// Where the Necromancer is and what the fight is doing — read by the camera, the music and the HUD.
///
/// <para>A plain shared object rather than a query, because "is she in his range" is asked by three systems
/// every frame and answered by one, and because the camera needs a target even on the frames when he is
/// mid-death and his entity is about to go.</para>
/// </summary>
public sealed class BossState
{
    /// <summary>The living Necromancer, or a dead entity handle when there is none.</summary>
    public Entity Boss;

    /// <summary>She is close enough to see the lifebar — which is also exactly when the battle music
    /// plays. One condition, so the two can never disagree about whether a fight is happening.</summary>
    public bool InRange;

    /// <summary>The COUNTDOWN SPELL ceremony is running: the world is frozen and the camera is on him.</summary>
    public bool Ceremony;

    public bool Alive => Boss.IsAlive && Boss.Has<Component.NecromancerComponent>()
                         && !Boss.Get<Component.NecromancerComponent>().Defeated;

    public void Reset()
    {
        Boss = default;
        InRange = false;
        Ceremony = false;
    }
}
