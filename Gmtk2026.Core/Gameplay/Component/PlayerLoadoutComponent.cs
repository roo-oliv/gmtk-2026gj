using System.Collections.Generic;

namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// The run's economy state on the player: coins (from kills) and the carried items. Derived
/// stats are cached here and recomputed by <see cref="Recompute"/> whenever the inventory
/// changes — every item boosts power (damage multiplier) and cripples speed inversely
/// proportionally (see <c>Items</c>). Runtime-only, never serialized.
/// </summary>
public sealed class PlayerLoadoutComponent
{
    public int Coins;
    public readonly List<ItemDef> Carried = [];

    public float PowerSum { get; private set; }
    public float DamageMultiplier { get; private set; } = 1f;
    public float SpeedFactor { get; private set; } = 1f;

    public void Recompute()
    {
        var sum = 0f;
        foreach (var item in Carried) sum += item.Power;
        PowerSum = sum;
        DamageMultiplier = Items.DamageMultiplier(sum);
        SpeedFactor = Items.SpeedFactor(sum);
    }
}
