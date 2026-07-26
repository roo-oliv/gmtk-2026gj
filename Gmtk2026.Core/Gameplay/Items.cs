using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay;

/// <summary>
/// What an item does. One stat per item, deliberately: a tooltip you can read at a glance beats a build you
/// need a spreadsheet for, and the depth is meant to come from stacking rather than from breadth per item.
/// </summary>
public enum ItemStat
{
    /// <summary>Sword damage. Multiplicative.</summary>
    AttackDamage,

    /// <summary>Swings per second — shortens the cooldown. Multiplicative.</summary>
    AttackSpeed,

    /// <summary>Chance for a blow to crit. <b>ADDITIVE and saturating</b> — see <see cref="Items"/>.</summary>
    CritChance,

    /// <summary>What a crit multiplies damage by (base 2x). Multiplicative.</summary>
    CritDamage,

    /// <summary>Run speed. Multiplicative.</summary>
    MoveSpeed,

    /// <summary>How fast a flame burns into a heart — shortens the per-flame window. Multiplicative.</summary>
    HealSpeed,

    /// <summary>Coins per kill. Multiplicative.</summary>
    CoinGain,

    /// <summary>Extra hearts. <b>FLAT</b> — hearts are whole icons in a row.</summary>
    MaxHearts,

    /// <summary>Extra flame capacity. <b>FLAT</b>, same reason.</summary>
    MaxFlames,

    /// <summary>Multiplies max hearts. The product is rounded UP, so there is never half a heart to draw —
    /// which is also why these are rare and the flat +1 items are cheap: a multiplier on a pool of five is a
    /// much bigger swing than one more icon.</summary>
    HeartsMult,

    /// <summary>Multiplies flame capacity, rounded up for the same reason.</summary>
    FlamesMult,

    /// <summary>Fires in the ring turning around her (<c>SpellSystem</c>). <b>FLAT</b> — a fire is a whole
    /// object in a circle, and there is no 1.4 of one to place.</summary>
    OrbitFire,

    /// <summary>Fires per automatic volley. <b>FLAT</b>, same reason — and the count is deliberately the
    /// thing that stacks rather than the volley's rate; see <c>SpellSystem</c>.</summary>
    Seeker,

    /// <summary>Damage of the ATTACK SPELLS (the ring and the seekers), never of the sword. Multiplicative,
    /// like every other continuous stat — which is what makes a spell build a build rather than a
    /// garnish.</summary>
    SpellDamage,

    /// <summary>Saves from a fatal blow, one per world, paid for in blue flames (<c>RunFlowSystem</c>).
    /// <b>FLAT</b>: copies are CHARGES, so two of them is two saves in the same world rather than a
    /// percentage of a save.</summary>
    DeathWard,
}

/// <summary>
/// How rare an item is, and how much it is worth. Eight ranks rather than six letters: the words carry the
/// feeling a letter cannot, and the COLOUR does the work at a glance in the tooltip.
/// </summary>
public enum ItemRank
{
    Basic,
    Common,
    Uncommon,
    Unusual,
    Rare,
    VeryRare,
    Epic,
    Legendary,
}

/// <summary>An item instance in the inventory (or lying on the ground). Pure data.</summary>
public readonly record struct ItemDef(string Name, ItemRank Rank, ItemStat Stat, float Magnitude);

/// <summary>
/// The item table and the stacking math — Risk of Rain 2's shape: many small items whose copies COMPOUND, so
/// a long run turns into a god build rather than a slightly better one.
///
/// <para><b>Multiplicative where it compounds, flat where it cannot.</b> Continuous stats (damage, speed,
/// crit damage, coin gain, heal speed) stack as <c>Π(1 + magnitude)</c>, so five +25% items give x3.05 and
/// not x2.25 — that curve IS the fantasy. But hearts and flame capacity are whole icons in a row: there is no
/// such thing as 1.4 hearts, so those add flatly. And crit CHANCE is additive and clamped at 100%, because a
/// probability that compounds multiplicatively never actually reaches certainty, and a build holding "+15%
/// crit" five times should read 75% rather than 99.7%.</para>
///
/// <para>Chest tiers roll from fixed pools: high → A with a shot at S, medium → B/C, low → D/E.</para>
/// </summary>
public static class Items
{
    /// <summary>What a crit multiplies by before any item touches it.</summary>
    public const float BaseCritDamage = 2f;

    /// <summary>Headroom for the flame row's anchor table: the most slots items could plausibly add. The HUD
    /// allocates anchors for this many extra so a widened row always has somewhere for a flame to land, which
    /// is cheaper and steadier than rebuilding the anchor table whenever the loadout changes.</summary>
    public const int MaxFlameBonus = 12;

    /// <summary>The whole table. The names lean on this game's tone rather than RoR2's, but the effects and
    /// the tiering are that game's idea: trinkets you hold six of, and rares worth a detour.</summary>
    private static readonly ItemDef[] Table =
    [
        // BASIC — you will be holding several of these before you hold anything good.
        new("Rusty Syringe",     ItemRank.Basic,     ItemStat.AttackSpeed,  0.06f),
        new("Chipped Lens",      ItemRank.Basic,     ItemStat.CritChance,   0.03f),
        new("Old Buckle",        ItemRank.Basic,     ItemStat.MoveSpeed,    0.05f),
        new("Pebble Charm",      ItemRank.Basic,     ItemStat.CoinGain,     0.08f),

        // COMMON — the cheap ADDITIVE pool items live down here on purpose: "+1 heart" is easy to find and
        // easy to understand, and it is the floor the rare multipliers later multiply.
        new("Frayed Knot",       ItemRank.Common,    ItemStat.MaxFlames,    1f),
        new("Crowbar Shard",     ItemRank.Common,    ItemStat.AttackDamage, 0.10f),
        new("Bent Spur",         ItemRank.Common,    ItemStat.MoveSpeed,    0.09f),
        new("Tallow Wick",       ItemRank.Common,    ItemStat.HealSpeed,    0.12f),
        new("Witch's Thimble",   ItemRank.Common,    ItemStat.SpellDamage,  0.12f),

        // UNCOMMON
        new("Iron Resolve",      ItemRank.Uncommon,  ItemStat.MaxHearts,    1f),
        new("Honed Talon",       ItemRank.Uncommon,  ItemStat.AttackDamage, 0.16f),
        new("Keen Shard",        ItemRank.Uncommon,  ItemStat.CritChance,   0.06f),
        new("Bristle Hook",      ItemRank.Uncommon,  ItemStat.CoinGain,     0.18f),

        // UNUSUAL
        new("Traveler's Band",   ItemRank.Unusual,   ItemStat.MoveSpeed,    0.14f),
        new("Quickstep Boot",    ItemRank.Unusual,   ItemStat.AttackSpeed,  0.15f),
        new("Warden's Chain",    ItemRank.Unusual,   ItemStat.HealSpeed,    0.26f),
        new("Tin Reliquary",     ItemRank.Unusual,   ItemStat.MaxFlames,    2f),
        new("Hunting Spark",     ItemRank.Unusual,   ItemStat.Seeker,       1f),

        // RARE
        new("Glass Eye",         ItemRank.Rare,      ItemStat.CritChance,   0.09f),
        new("Gravemaker",        ItemRank.Rare,      ItemStat.AttackDamage, 0.26f),
        new("Storm Core",        ItemRank.Rare,      ItemStat.AttackSpeed,  0.22f),
        new("Second Heart",      ItemRank.Rare,      ItemStat.MaxHearts,    2f),
        // The ring's entry point sits mid-ladder on purpose: it is the most VISIBLE item in the game (it is
        // drawn on her, permanently), so finding one should be a medium chest's good day rather than a
        // legendary's, and the copies after it are what make it a build.
        new("Cinder Halo",       ItemRank.Rare,      ItemStat.OrbitFire,    1f),
        new("Emberglass Focus",  ItemRank.Rare,      ItemStat.SpellDamage,  0.28f),

        // VERY RARE
        new("Riven Edge",        ItemRank.VeryRare,  ItemStat.CritDamage,   0.32f),
        new("Hollow Lantern",    ItemRank.VeryRare,  ItemStat.FlamesMult,   0.25f),
        new("Coinpurse Rune",    ItemRank.VeryRare,  ItemStat.CoinGain,     0.40f),
        new("Wisp Quiver",       ItemRank.VeryRare,  ItemStat.Seeker,       2f),

        // EPIC
        new("Worldsplitter",     ItemRank.Epic,      ItemStat.AttackDamage, 0.50f),
        new("Sunfang",           ItemRank.Epic,      ItemStat.CritDamage,   0.60f),
        new("Heart of the Deep", ItemRank.Epic,      ItemStat.HeartsMult,   0.30f),
        new("Wheel of Ash",      ItemRank.Epic,      ItemStat.OrbitFire,    2f),
        new("Pyre Sigil",        ItemRank.Epic,      ItemStat.SpellDamage,  0.55f),

        // LEGENDARY — a run-defining find.
        new("Crown of Embers",   ItemRank.Legendary, ItemStat.HeartsMult,   0.60f),
        new("Everburning Wick",  ItemRank.Legendary, ItemStat.FlamesMult,   0.60f),
        new("Godsplitter",       ItemRank.Legendary, ItemStat.AttackDamage, 1.00f),
        // The DEATH WARD is legendary because of what it removes rather than what it adds: every other item
        // makes a run better and this one makes a run continue. One save per world, paid in flames, so it is
        // still an economy decision and not an immunity.
        new("Ashen Covenant",    ItemRank.Legendary, ItemStat.DeathWard,    1f),
    ];

    private static readonly Dictionary<ItemRank, List<ItemDef>> ByRank = BuildRanks();

    private static Dictionary<ItemRank, List<ItemDef>> BuildRanks()
    {
        var map = new Dictionary<ItemRank, List<ItemDef>>();
        foreach (var item in Table)
        {
            if (!map.TryGetValue(item.Rank, out var list)) map[item.Rank] = list = [];
            list.Add(item);
        }
        return map;
    }

    /// <summary>Every item in the game — for the icon table, and for anything that wants to enumerate.</summary>
    public static IReadOnlyList<ItemDef> All => Table;

    /// <summary>
    /// Rolls an item for a chest tier ('H'/'M'/'L'). Each chest tier spans three ranks with a weighted lean,
    /// so a diamond chest is usually great and occasionally astonishing.
    ///
    /// <para><paramref name="luck"/> shifts the roll TOWARD ZERO, and every table below is written best-rank
    /// first — so a world's depth bonus (<c>WorldProgress.LootBonus</c>) widens the good band at each
    /// threshold at once, without a second table per world and without touching what any chest tier means.
    /// It is deliberately small and additive where the enemy dials compound: a loot curve that outran the
    /// difficulty it answers would make the ladder easier the deeper it went.</para>
    /// </summary>
    public static ItemDef Roll(char chestTier, Random rng, float luck = 0f)
    {
        var roll = Math.Max(0.0, rng.NextDouble() - luck);
        var rank = chestTier switch
        {
            'H' => roll < 0.12 ? ItemRank.Legendary : roll < 0.50 ? ItemRank.Epic : ItemRank.VeryRare,
            'M' => roll < 0.20 ? ItemRank.VeryRare : roll < 0.60 ? ItemRank.Rare : ItemRank.Unusual,
            _ => roll < 0.18 ? ItemRank.Uncommon : roll < 0.60 ? ItemRank.Common : ItemRank.Basic,
        };
        var pool = ByRank[rank];
        return pool[rng.Next(pool.Count)];
    }

    /// <summary>The rank's name, as the tooltip shows it.</summary>
    public static string RankName(ItemRank rank) => rank switch
    {
        ItemRank.Basic => "BASIC",
        ItemRank.Common => "COMMON",
        ItemRank.Uncommon => "UNCOMMON",
        ItemRank.Unusual => "UNUSUAL",
        ItemRank.Rare => "RARE",
        ItemRank.VeryRare => "VERY RARE",
        ItemRank.Epic => "EPIC",
        _ => "LEGENDARY",
    };

    /// <summary>
    /// The rank's colour — the thing that makes a grid of twenty items scannable without reading a word.
    ///
    /// <para><b>"Common" is the darkest legible grey rather than literal black.</b> The tooltip fill is
    /// (8,8,11): black text on it is not dark, it is INVISIBLE. So the intent is kept (Basic dull, Common
    /// duller) with the floor set where the font still reads.</para>
    /// </summary>
    public static Color RankColor(ItemRank rank) => rank switch
    {
        ItemRank.Basic => new Color(158, 162, 170),      // grey
        ItemRank.Common => new Color(104, 106, 114),     // "black" — the darkest that still reads
        ItemRank.Uncommon => new Color(88, 140, 236),    // blue
        ItemRank.Unusual => new Color(64, 208, 178),     // water-green
        ItemRank.Rare => new Color(86, 208, 92),         // green
        ItemRank.VeryRare => new Color(38, 138, 70),     // dark green
        ItemRank.Epic => new Color(168, 96, 224),        // purple
        _ => new Color(226, 66, 62),                     // legendary red
    };

    /// <summary>Kept for the icon and drop tint, which want the rank's colour.</summary>
    public static Color TierColor(ItemRank rank) => RankColor(rank);

    /// <summary>Whether copies MULTIPLY (a percentage of something continuous) or ADD (whole icons, and
    /// probability).</summary>
    public static bool IsMultiplicative(ItemStat stat) => stat switch
    {
        ItemStat.MaxHearts or ItemStat.MaxFlames or ItemStat.CritChance => false,
        // The spell counts are whole objects too — a fire in a ring, a fire in a volley, a charge on the
        // ward — so they add for exactly the reason hearts do.
        ItemStat.OrbitFire or ItemStat.Seeker or ItemStat.DeathWard => false,
        _ => true,
    };

    /// <summary>One line of effect text, e.g. "+18% SWORD DAMAGE" or "+1 MAX HEART".</summary>
    public static string Describe(ItemDef item) => item.Stat switch
    {
        ItemStat.AttackDamage => $"+{item.Magnitude * 100:0}% SWORD DAMAGE",
        ItemStat.AttackSpeed => $"+{item.Magnitude * 100:0}% ATTACK SPEED",
        ItemStat.CritChance => $"+{item.Magnitude * 100:0}% CRIT CHANCE",
        ItemStat.CritDamage => $"+{item.Magnitude * 100:0}% CRIT DAMAGE",
        ItemStat.MoveSpeed => $"+{item.Magnitude * 100:0}% MOVE SPEED",
        ItemStat.HealSpeed => $"+{item.Magnitude * 100:0}% HEAL SPEED",
        ItemStat.CoinGain => $"+{item.Magnitude * 100:0}% COINS",
        ItemStat.MaxHearts => $"+{item.Magnitude:0} MAX HEART{(item.Magnitude > 1 ? "S" : "")}",
        ItemStat.MaxFlames => $"+{item.Magnitude:0} FLAME SLOT{(item.Magnitude > 1 ? "S" : "")}",
        ItemStat.HeartsMult => $"+{item.Magnitude * 100:0}% MAX HEARTS",
        ItemStat.FlamesMult => $"+{item.Magnitude * 100:0}% FLAME SLOTS",
        ItemStat.OrbitFire => $"+{item.Magnitude:0} ORBITING FIRE{(item.Magnitude > 1 ? "S" : "")}",
        ItemStat.Seeker => $"+{item.Magnitude:0} SEEKING FIRE{(item.Magnitude > 1 ? "S" : "")}",
        ItemStat.SpellDamage => $"+{item.Magnitude * 100:0}% SPELL DAMAGE",
        ItemStat.DeathWard => $"+{item.Magnitude:0} DEATH WARD{(item.Magnitude > 1 ? "S" : "")}",
        _ => "",
    };

    /// <summary>
    /// How copies combine, for the tooltip's second line — and, for the two stats whose rule is not
    /// self-evident, WHAT THE THING DOES. The ward especially: "copies add" tells a player nothing about an
    /// item that has never fired, and the one fact she needs before the moment arrives is that it costs
    /// flames.
    /// </summary>
    public static string StackNote(ItemStat stat) => stat switch
    {
        ItemStat.CritChance => "COPIES ADD, CAPS AT 100%",
        ItemStat.DeathWard => "BURNS FLAMES TO CHEAT DEATH, 1 PER WORLD",
        ItemStat.Seeker => "FIRES ON ITS OWN, COPIES ADD",
        _ => IsMultiplicative(stat) ? "COPIES MULTIPLY" : "COPIES ADD",
    };
}
