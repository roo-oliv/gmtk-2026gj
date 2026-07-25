using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay;

/// <summary>An item instance in the inventory (or lying on the ground). Pure data.</summary>
public readonly record struct ItemDef(string Name, char Tier, float Power);

/// <summary>
/// The item table and the carry math: every carried item boosts power —
/// damage multiplier = 1 + Σpower. Carrying is NOT taxed; a loadout only ever makes you stronger.
/// Chest tiers roll from fixed pools: high → A/S, medium → B/C, low → D/E.
/// </summary>
public static class Items
{
    private static readonly Dictionary<char, (float Power, string[] Names)> Tiers = new()
    {
        ['S'] = (1.00f, new[] { "Worldsplitter", "Sunfang" }),
        ['A'] = (0.60f, new[] { "Riven Edge", "Storm Core", "Gravemaker" }),
        ['B'] = (0.40f, new[] { "Honed Talon", "Iron Resolve", "Warden's Chain" }),
        ['C'] = (0.25f, new[] { "Keen Shard", "Traveler's Band", "Bristle Hook" }),
        ['D'] = (0.15f, new[] { "Chipped Fang", "Old Buckle", "Bent Spur" }),
        ['E'] = (0.08f, new[] { "Rusty Trinket", "Pebble Charm", "Frayed Knot" }),
    };

    public static ItemDef Roll(char chestTier, Random rng)
    {
        // high chests: A with a shot at S · medium: B/C · low: D/E.
        var tier = chestTier switch
        {
            'H' => rng.NextDouble() < 0.30 ? 'S' : 'A',
            'M' => rng.NextDouble() < 0.45 ? 'B' : 'C',
            _ => rng.NextDouble() < 0.45 ? 'D' : 'E',
        };
        var (power, names) = Tiers[tier];
        return new ItemDef(names[rng.Next(names.Length)], tier, power);
    }

    public static Color TierColor(char tier) => tier switch
    {
        'S' or 'A' => Palette.ChestHigh,
        'B' or 'C' => Palette.ChestMedium,
        _ => Palette.ChestLow,
    };

    public static float DamageMultiplier(float powerSum) => 1f + powerSum;
}
