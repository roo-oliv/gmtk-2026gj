using System;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The prototype's flat-color palette — every entity is a tinted white-pixel quad for now, so this
/// is the single place the game's look lives. The level generator bakes the same values into the
/// scene file; runtime systems reference these constants so authored and runtime colors stay in
/// sync. Translucent tints must be PREMULTIPLIED (rgb scaled by a/255): the sprite path blends
/// with premultiplied alpha, so straight-alpha values render near-additive.
/// </summary>
public static class Palette
{
    /// <summary>The void behind the world. Deliberately DARKER than the adve pack's rock-interior
    /// fill (~14,7,27): in a carved world most of the screen is either rock or nothing, and if the
    /// background is the lighter of the two the shapes read inside-out. Same hue family as the rock,
    /// so the two never look like different materials.</summary>
    public static readonly Color Background = new(8, 7, 13);

    public static readonly Color Solid = new(96, 112, 144);
    public static readonly Color Thorn = new(198, 60, 74);
    public static readonly Color Gate = new(168, 118, 186);
    public static readonly Color GateOpen = new(52, 40, 58, 120);

    public static readonly Color Goal = new(101, 184, 131, 210);
    public static readonly Color SpawnMarker = new(40, 40, 40, 40);

    public static readonly Color Player = new(240, 240, 245);
    public static readonly Color PlayerHurt = new(235, 90, 90);
    public static readonly Color Slash = new(210, 210, 220, 220);
    /// <summary>Fallback tint for a shed LIFE FIRE when its art is missing (the real drop is the
    /// red_fire strip — see FireSprites). Warm ember, so a quad still reads as fire.</summary>
    public static readonly Color LifeFire = new(243, 86, 29);

    // Enemies.
    // Quad fallbacks, used only when an enemy's art fails to resolve (EnemySprites) — one per kind so
    // a missing PNG still tells you what you are fighting.
    public static readonly Color QuadSkeleton = new(196, 126, 78);
    public static readonly Color QuadSkull = new(168, 142, 224);
    public static readonly Color Boss = new(224, 62, 96);
    public static readonly Color EnemyHurt = new(250, 240, 240);

    /// <summary>The tint of an enemy that has survived <paramref name="tier"/> countdown cycles:
    /// white at tier 0 (the low-level spawn), then hotter each cycle so a 2.2x-hardened survivor
    /// reads at a glance. Clamped at the last entry.</summary>
    public static Color EnemyTier(int tier) => tier <= 0 ? Color.White : TierTints[Math.Min(tier - 1, TierTints.Length - 1)];

    private static readonly Color[] TierTints =
    {
        new(255, 226, 150), // 1 — warm
        new(255, 170, 90),  // 2 — amber
        new(255, 110, 80),  // 3 — ember
        new(240, 70, 120),  // 4 — hot
        new(196, 92, 220),  // 5+ — violet
    };
    public static readonly Color EnemyWindup = new(250, 214, 120);

    // Chests & item tiers (dropped items reuse the tier color).
    public static readonly Color ChestHigh = new(240, 200, 90);
    public static readonly Color ChestMedium = new(110, 160, 220);
    public static readonly Color ChestLow = new(150, 152, 164);
    public static readonly Color ChestOpened = new(74, 76, 86);

    // HUD. The life meter's lit fires are the art's own colors (drawn white-tinted); only the SPENT
    // slot is a palette decision — a dim ash ghost that keeps the row's full width readable.
    // Premultiplied (see the class note): (120,130,150) at a/255 = 70/255.
    public static readonly Color LifeSpent = new(33, 36, 41, 70);

    /// <summary>Quad fallback for a coin when its art is missing (see <c>CoinSprites</c>) — the gold the
    /// artist used, so a coin still reads as a coin.</summary>
    public static readonly Color CoinPickup = new(251, 195, 54);
    public static readonly Color TimerCalm = new(235, 235, 240);
    public static readonly Color TimerUrgent = new(240, 90, 90);
    public static readonly Color StatsText = new(190, 195, 205);
    public static readonly Color MenuText = new(235, 235, 240);
    public static readonly Color StatusText = new(245, 245, 245);
    public static readonly Color HintText = new(150, 155, 165);
}
