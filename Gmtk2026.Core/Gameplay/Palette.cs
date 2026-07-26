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

    /// <summary>A MISSING heart: the heart strip's rest frame, dimmed to a dark ghost. The row keeps its
    /// width so the pool stays countable, and the colour is the only thing saying the heart is gone —
    /// the same trick the fire row used for a spent slot before it went red.</summary>
    public static readonly Color HeartMissing = new(38, 28, 34, 105);

    /// <summary>Quad fallback for a coin when its art is missing (see <c>CoinSprites</c>) — the gold the
    /// artist used, so a coin still reads as a coin.</summary>
    public static readonly Color CoinPickup = new(251, 195, 54);
    public static readonly Color TimerCalm = new(235, 235, 240);
    public static readonly Color TimerUrgent = new(240, 90, 90);
    public static readonly Color StatsText = new(190, 195, 205);
    public static readonly Color MenuText = new(235, 235, 240);
    public static readonly Color StatusText = new(245, 245, 245);
    public static readonly Color HintText = new(150, 155, 165);

    // ---------------------------------------------------------------- the pause menu (MenuOverlaySystem)
    // The panel and tabs are OPAQUE on purpose. Meshes blend premultiplied here too (the mesh pass
    // sets BlendState.AlphaBlend, which is MonoGame's premultiplied state), and an opaque surface
    // cannot be got wrong; the dimmer supplies the depth instead. The dimmer is pure black, where
    // premultiplying is the identity, so it is the one translucent value here that is safe by
    // construction.
    public static readonly Color MenuDim = new(0, 0, 0, 168);

    /// <summary>The panel surface — LIGHTER than <see cref="Background"/>, so it reads as something
    /// laid over the world rather than a hole cut through it.</summary>
    public static readonly Color MenuPanel = new(26, 28, 38);

    /// <summary>An idle tab has to be visibly a TAB against the panel it sits on — the first value here
    /// was four points off <see cref="MenuPanel"/> and the two inactive tabs read as bare text.</summary>
    public static readonly Color MenuTabIdle = new(48, 52, 68);
    public static readonly Color MenuTabActive = new(72, 84, 112);
    public static readonly Color MenuTabLabelIdle = new(150, 155, 168);
    public static readonly Color MenuTabLabelActive = new(240, 242, 248);

    // ------------------------------------------------------- the inventory grid (InventoryMenuSystem)

    /// <summary>An item slot's well — darker than the panel so the grid reads as recessed holes rather than
    /// as tiles sitting on top of it.</summary>
    public static readonly Color InventorySlot = new(18, 19, 26);
    public static readonly Color InventorySlotHover = new(34, 38, 52);

    /// <summary>The tooltip and confirm-prompt fill: as close to plain black as the panel allows, which is
    /// what makes it read as floating ABOVE the menu rather than as another region of it.</summary>
    public static readonly Color TooltipFill = new(8, 8, 11);

    /// <summary>The discard button. The only red in the menu, because it is the only irreversible thing in
    /// it.</summary>
    public static readonly Color InventoryDiscard = new(122, 40, 46);

    /// <summary>The tutorial room's one-way ceiling plate. Visible on purpose — a platform you can pass
    /// through in one direction has to LOOK different from the rock around it, or its behaviour reads as a
    /// collision bug.</summary>
    public static readonly Color OneWayPlate = new(120, 200, 150, 220);

    // ------------------------------------------------------ the tutorial signs (TutorialSignSystem)

    /// <summary>A key cap drawn on the tutorial wall: white face, grey border, black glyph — a picture of the
    /// key on the player's desk rather than a sentence about it.</summary>
    public static readonly Color TutorialKeyFace = new(238, 238, 242);
    public static readonly Color TutorialKeyBorder = new(126, 130, 140);
    public static readonly Color TutorialKeyGlyph = new(16, 16, 20);
    public static readonly Color TutorialCaption = new(206, 212, 226);

    /// <summary>What a key cap flashes to while its lesson is being demanded of the player.
    ///
    /// <para>The rest of the game answers "look here" by blinking WHITE, and that is unavailable here for the
    /// obvious reason: the cap is already white, so a white flash is no flash. It goes the other way instead —
    /// the face takes the blue fire's own colour, which is also the thing she is being told to spend.</para>
    /// </summary>
    public static readonly Color TutorialKeyPressed = new(96, 176, 232);

    /// <summary>The heal gate: the dashed line across the tutorial that will not let her leave until she has
    /// healed. DASHED rather than solid because it has to read as a rule of the tutorial and not as a wall of
    /// the world — nothing else in the game is drawn broken like this.</summary>
    public static readonly Color TutorialGateDash = new(232, 96, 112, 230);

    // -------------------------------------------------------------- the Necromancer (NecromancerSystem)

    /// <summary>His lifebar: the blue flame's own light blue for what is left, a desaturated blue-grey for
    /// what has been taken off. Reusing the flame's blue is the point — the bar is made of the same stuff
    /// the player spends on her own hearts, so full and empty read the same way on both.</summary>
    public static readonly Color BossHealth = new(96, 176, 232);
    public static readonly Color BossHealthLost = new(58, 68, 86);
    public static readonly Color BossHealthRim = new(12, 14, 20, 220);

    /// <summary>The purple flame's own colour, sampled from <c>purple_fire.png</c> — what its sparks are
    /// made of when a pattern ends, the same way a smashed body throws its own bone colour.</summary>
    public static readonly Color BossFireSpark = new(178, 104, 226);

    /// <summary>The menu's CLOSE button: pale red, so the one control that leaves is the one control that is
    /// not the same colour as the tabs beside it.</summary>
    public static readonly Color MenuCloseButton = new(150, 68, 78);
    public static readonly Color MenuCloseButtonHover = new(184, 86, 96);

    /// <summary>The enemy counter flashing as something dies.</summary>
    public static readonly Color EnemyCountFlash = new(226, 78, 78);

    /// <summary>The spark a connecting blow throws off: the blue fire's own light blue, sampled from
    /// <c>blue_fire.png</c>.
    ///
    /// <para>It was white first, and white was the reason nobody could see it — the slash FX is a big white
    /// crescent at the same instant and the same place, so the specks were camouflaged by the effect that
    /// caused them. Blue separates the two, and ties the spark to the magic the witch is already made of.</para>
    /// </summary>
    public static readonly Color HitSpark = new(139, 221, 239);

    // ---------------------------------------------------------------- the chest balloon
    /// <summary>The price tag over a reachable chest: a white card with a black rim, deliberately the only
    /// bright-on-dark UI inside the world so it reads as an interface element rather than as scenery.</summary>
    public static readonly Color BalloonBody = new(245, 245, 240);
    public static readonly Color BalloonOutline = new(12, 10, 16);

    /// <summary>The cost: black when the wallet covers it, red when it does not — the answer to "can I
    /// afford this" delivered as a colour instead of a subtraction.</summary>
    public static readonly Color BalloonCostAffordable = new(16, 14, 20);
    public static readonly Color BalloonCostShort = new(198, 44, 44);

    // ---------------------------------------------------------------- the map (MapViewSystem)
    /// <summary>The map's empty space — open air the player can move through. Darker than the panel it
    /// sits on, so carved space reads as the negative of the rock around it, exactly as in the world.</summary>
    public static readonly Color MapVoid = new(14, 15, 22);

    /// <summary>Dots. The player is the one thing that must never be lost on a busy map, so it gets the
    /// brightest value here; chests are the gold they pay out, enemies the red they cost.</summary>
    public static readonly Color MapPlayer = new(255, 255, 255);

    /// <summary>The off-phase of the player dot's blink — the witch's OWN hat blue, sampled from
    /// <c>witch-atlas.png</c>, so the marker is recognisably her rather than a generic cursor.</summary>
    public static readonly Color MapPlayerBlink = new(58, 68, 102);

    /// <summary>The minimap's player dot: flat black, no blink. The minimap is always on and always
    /// centred on the player, so there is nothing to search for — the blink exists on the full map to
    /// find yourself among 300 enemy pixels, and here it would just be a flicker in the corner of the eye.</summary>
    public static readonly Color MiniMapPlayer = new(0, 0, 0);

    /// <summary>The minimap's backdrop is the SAME dark surface the map page draws on
    /// (<see cref="MenuPanel"/>), so the two views read as one map at two zooms rather than as two
    /// different widgets. Its rim is darker still, to separate it from whatever it overlaps.</summary>
    public static readonly Color MiniMapBackdrop = MenuPanel;
    public static readonly Color MiniMapBorder = new(10, 10, 15);

    /// <summary>A pale ring behind the minimap's black player dot. On the light backdrop the first version
    /// used, a black dot needed nothing; against the dark one asked for it would vanish into the panel and
    /// into every unpainted room. The dot itself is still black — this is the one pixel of contrast that
    /// keeps it findable, and removing it is a one-line change if the dot should read purely as black.</summary>
    public static readonly Color MiniMapPlayerRing = new(240, 240, 245);
    public static readonly Color MapEnemy = new(226, 74, 74);
    public static readonly Color MapChest = new(251, 195, 54);
    public static readonly Color MapExit = new(101, 184, 131);
}
