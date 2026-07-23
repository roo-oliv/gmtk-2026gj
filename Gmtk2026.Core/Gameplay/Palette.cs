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
    public static readonly Color Background = new(24, 26, 34);

    public static readonly Color Solid = new(96, 112, 144);
    public static readonly Color Thorn = new(198, 60, 74);
    public static readonly Color Gate = new(168, 118, 186);
    public static readonly Color GateOpen = new(52, 40, 58, 120);

    public static readonly Color Goal = new(101, 184, 131, 210);
    public static readonly Color SpawnMarker = new(40, 40, 40, 40);

    public static readonly Color Player = new(240, 240, 245);
    public static readonly Color PlayerHurt = new(235, 90, 90);
    public static readonly Color Slash = new(210, 210, 220, 220);
    public static readonly Color HealBlob = new(150, 235, 160);

    // Enemies.
    public static readonly Color Walker = new(196, 126, 78);
    public static readonly Color Flyer = new(168, 142, 224);
    public static readonly Color Lunger = new(212, 92, 54);
    public static readonly Color Boss = new(224, 62, 96);
    public static readonly Color EnemyHurt = new(250, 240, 240);
    public static readonly Color EnemyWindup = new(250, 214, 120);

    // Chests & item tiers (dropped items reuse the tier color).
    public static readonly Color ChestHigh = new(240, 200, 90);
    public static readonly Color ChestMedium = new(110, 160, 220);
    public static readonly Color ChestLow = new(150, 152, 164);
    public static readonly Color ChestOpened = new(74, 76, 86);

    // HUD.
    public static readonly Color TimerCalm = new(235, 235, 240);
    public static readonly Color TimerUrgent = new(240, 90, 90);
    public static readonly Color StatsText = new(190, 195, 205);
    public static readonly Color MenuText = new(235, 235, 240);
    public static readonly Color StatusText = new(245, 245, 245);
    public static readonly Color HintText = new(150, 155, 165);
}
