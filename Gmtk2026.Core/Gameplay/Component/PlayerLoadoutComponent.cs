using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Component;

/// <summary>
/// The run's economy state on the player: coins, the carried flames, and the carried ITEMS — plus the stat
/// block those items derive, recomputed by <see cref="Recompute"/> whenever the inventory changes.
///
/// <para>Carrying costs nothing: a loadout only ever makes you stronger, so the decision an item poses is
/// "is this the one I want more of?" rather than "can I afford to hold it?". See <c>Items</c> for why some
/// stats compound and others add.</para>
///
/// <para>Runtime-only, never serialized.</para>
/// </summary>
public sealed class PlayerLoadoutComponent
{
    public int Coins;

    /// <summary>Blue flames carried, capped at <c>PlayerTuning.MaxFlames</c>.
    ///
    /// <para><b>Flames are no longer health — they are the CURRENCY health is bought with.</b> Damage
    /// takes hearts (<c>HealthComponent</c>); a flame picked up off a kill lands here, and
    /// <c>FlameHealSystem</c> burns <c>PlayerTuning.FlamesPerHeart</c> of them to give a heart back. That
    /// is why they live in the loadout beside the coins now: they are something you spend.</para></summary>
    public int Flames;

    /// <summary>Flames collected but still flying to the HUD (<c>FlameFlightSystem</c>).
    ///
    /// <para>They are NOT spendable yet — the whole point of the flight is that the row lighting up is the
    /// end of the animation. But they must still be counted against <c>PlayerTuning.MaxFlames</c> when
    /// deciding whether to pick another one up, or a player standing in a pile of fires would collect past
    /// the cap and the surplus would land on nothing.</para></summary>
    public int FlamesInFlight;

    /// <summary>The effective flame-slot count — <c>PlayerTuning.MaxFlames</c> plus item bonuses, pushed here
    /// by <c>PlayerStatsSystem</c>. Everything that needs the cap reads THIS rather than tuning, so an item
    /// that widens the row does not have to be remembered at five separate call sites.</summary>
    public int FlameCapacity = 5;

    public readonly List<ItemDef> Carried = [];

    // ------------------------------------------------------------------------- the derived stat block
    //
    // Recomputed by Recompute() whenever Carried changes, and read by whichever system owns each stat. It is
    // cached rather than computed on demand because several systems read it every frame and the inventory
    // changes a few times a run.

    /// <summary>Sword damage multiplier.</summary>
    public float DamageMultiplier { get; private set; } = 1f;

    /// <summary>Swing rate multiplier — the attack cooldown is DIVIDED by this.</summary>
    public float AttackSpeedMultiplier { get; private set; } = 1f;

    /// <summary>Chance in [0,1] for a blow to crit.</summary>
    public float CritChance { get; private set; }

    /// <summary>What a crit multiplies damage by (starts at <see cref="Items.BaseCritDamage"/>).</summary>
    public float CritDamage { get; private set; } = Items.BaseCritDamage;

    /// <summary>Run speed multiplier.</summary>
    public float MoveSpeedMultiplier { get; private set; } = 1f;

    /// <summary>Heal rate multiplier — the per-flame burn window is DIVIDED by this.</summary>
    public float HealSpeedMultiplier { get; private set; } = 1f;

    /// <summary>Coins-per-kill multiplier.</summary>
    public float CoinMultiplier { get; private set; } = 1f;

    /// <summary>Extra hearts on top of <c>PlayerTuning.PlayerMaxHealth</c>.</summary>
    public int BonusHearts { get; private set; }

    /// <summary>Extra flame slots on top of <c>PlayerTuning.MaxFlames</c>.</summary>
    public int BonusFlames { get; private set; }

    /// <summary>Multiplier applied to max hearts AFTER the flat bonus. The product is rounded UP, so a pool
    /// is always a whole number of icons and "half a heart" never has to be drawn or reasoned about.</summary>
    public float HeartMultiplier { get; private set; } = 1f;

    /// <summary>Same for flame capacity.</summary>
    public float FlameMultiplier { get; private set; } = 1f;

    /// <summary>Fires in the ring turning around her, reconciled into existence by <c>SpellSystem</c>.</summary>
    public int OrbitFires { get; private set; }

    /// <summary>Fires per automatic volley.</summary>
    public int Seekers { get; private set; }

    /// <summary>Multiplier on ATTACK SPELL damage — the ring and the seekers, never the sword.</summary>
    public float SpellMultiplier { get; private set; } = 1f;

    /// <summary>Fatal blows the loadout can refuse, one charge per copy.</summary>
    public int DeathWards { get; private set; }

    /// <summary>Charges already burnt in THIS world. Not derived and not recomputed: it is run state, like
    /// the coins, and <c>RunFlowSystem</c> is the one thing that clears it — a ward recharges by going one
    /// world deeper, which is what stops a single Legendary from making the ladder unlosable.</summary>
    public int DeathWardsSpent;

    /// <summary>Saves left in this world. Clamped at zero rather than trusted, because dropping the item
    /// after spending it would otherwise leave the counter above the charges it counts against.</summary>
    public int DeathWardsLeft => Math.Max(0, DeathWards - DeathWardsSpent);

    public void Recompute()
    {
        DamageMultiplier = 1f;
        AttackSpeedMultiplier = 1f;
        CritChance = 0f;
        CritDamage = Items.BaseCritDamage;
        MoveSpeedMultiplier = 1f;
        HealSpeedMultiplier = 1f;
        CoinMultiplier = 1f;
        BonusHearts = 0;
        BonusFlames = 0;
        HeartMultiplier = 1f;
        FlameMultiplier = 1f;
        OrbitFires = 0;
        Seekers = 0;
        SpellMultiplier = 1f;
        DeathWards = 0;

        foreach (var item in Carried)
        {
            // Multiplicative stats compound: *= (1 + magnitude) per copy, which is what turns a long run
            // into a god build instead of a linear one.
            switch (item.Stat)
            {
                case ItemStat.AttackDamage: DamageMultiplier *= 1f + item.Magnitude; break;
                case ItemStat.AttackSpeed: AttackSpeedMultiplier *= 1f + item.Magnitude; break;
                case ItemStat.CritDamage: CritDamage *= 1f + item.Magnitude; break;
                case ItemStat.MoveSpeed: MoveSpeedMultiplier *= 1f + item.Magnitude; break;
                case ItemStat.HealSpeed: HealSpeedMultiplier *= 1f + item.Magnitude; break;
                case ItemStat.CoinGain: CoinMultiplier *= 1f + item.Magnitude; break;

                // Additive, and clamped below: a compounding probability never reaches certainty.
                case ItemStat.CritChance: CritChance += item.Magnitude; break;

                // Whole icons in a row — there is no fractional heart to draw.
                case ItemStat.MaxHearts: BonusHearts += (int)item.Magnitude; break;
                case ItemStat.MaxFlames: BonusFlames += (int)item.Magnitude; break;

                // Pools CAN be multiplied — the product is ceiled where it is applied. The cheap additive
                // items above are the floor these multiply, which is why they sit at low ranks and these
                // sit at high ones: x1.6 on a pool of seven is worth far more than one more icon.
                case ItemStat.HeartsMult: HeartMultiplier *= 1f + item.Magnitude; break;
                case ItemStat.FlamesMult: FlameMultiplier *= 1f + item.Magnitude; break;

                // The SPELLS. The two counts are whole objects in the world and the ward's are charges, so
                // all three add; only the damage compounds — which is what makes a spell build a build.
                case ItemStat.OrbitFire: OrbitFires += (int)item.Magnitude; break;
                case ItemStat.Seeker: Seekers += (int)item.Magnitude; break;
                case ItemStat.SpellDamage: SpellMultiplier *= 1f + item.Magnitude; break;
                case ItemStat.DeathWard: DeathWards += (int)item.Magnitude; break;
            }
        }

        CritChance = MathHelper.Clamp(CritChance, 0f, 1f);
    }

    /// <summary>How many copies of <paramref name="item"/> are carried — the inventory grid stacks them.</summary>
    public int CountOf(ItemDef item)
    {
        var n = 0;
        foreach (var carried in Carried)
            if (carried.Name == item.Name) n++;
        return n;
    }
}
