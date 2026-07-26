using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The LIFE FIRE art contract — the flame strip the life meter and the dropped life pickups share
/// (<c>Content/Art/HUD/blue_fire.png</c>, 8x8 frames laid out left-to-right in one row).
///
/// <para><b>Fires are the CURRENCY for health, not health itself.</b> Hearts are the pool
/// (<c>HeartSprites</c>); a blue fire is one unit of the stock the player carries (capped at
/// <c>PlayerTuning.MaxFlames</c>), and holding the heal key burns <c>PlayerTuning.FlamesPerHeart</c> of
/// them to buy one heart back. Enemies shed the same blue fire as a world pickup when they die, so what
/// drops is visibly the thing that lands in the row.</para>
///
/// <para><b>The two strips are different lengths, and that matters.</b> Blue flickers over 8 frames
/// and red over 5, so a clip is only ever valid against ITS OWN texture — pairing the 8-frame blue
/// clip with the red strip samples three frames off the end of the image, and a pickup that vanishes
/// for three frames of every eight is what "the souls are blinking" looks like. Each frame therefore
/// carries an explicit <c>AssetKey</c>, and <c>SpriteAnimationSystem</c> resolves it through the
/// screen's shared <c>file:</c> resolver.</para>
///
/// <para><b><see cref="RedKey"/> is what an EMPTY slot draws.</b> A spent flame is a red fire at full
/// brightness rather than a dimmed blue ghost, so "spent" is a different thing rather than a faded copy
/// of the same thing — and the row keeps its width either way, which is what makes the stock countable
/// at a glance.</para>
/// </summary>
public static class FireSprites
{
    public const string BlueKey = "file:Art/HUD/blue_fire.png";
    public const string RedKey = "file:Art/HUD/red_fire.png";

    /// <summary>A flame already burned toward the CURRENT heart, but not yet committed. Green is the
    /// "in escrow" state: it is spent as far as the heal is concerned, yet nothing has been bought with it
    /// until the fourth one lands, so it must not look like an empty slot. It shares the healing sparkles'
    /// palette exactly, which is what ties the row to the effect at her feet.</summary>
    public const string GreenKey = "file:Art/HUD/green_fire.png";

    /// <summary>Frame cell size (square) — the pack's own 8px grid, same as the terrain.</summary>
    public const int Cell = 8;

    public const int BlueFrames = 8;
    public const int RedFrames = 5;
    public const int GreenFrames = 8;

    /// <summary>Seconds per flicker frame. Fast enough to read as fire, slow enough not to strobe.</summary>
    public const float FrameSeconds = 0.11f;

    /// <summary>A frame's source rect within its strip (one row, frames left to right).</summary>
    public static Rectangle CellRect(int frame) => new(frame * Cell, 0, Cell, Cell);

    private static readonly SpriteAnimationFrame[] BlueFrameSet = BuildClip(BlueKey, BlueFrames);
    private static readonly SpriteAnimationFrame[] RedFrameSet = BuildClip(RedKey, RedFrames);
    private static readonly SpriteAnimationFrame[] GreenFrameSet = BuildClip(GreenKey, GreenFrames);

    /// <summary>What a flame slot is showing. Three states, not two: green is the one that made the heal
    /// legible — a flame you have spent on a heart you have not finished buying.</summary>
    public enum Flame { Carried, Burning, Spent }

    /// <summary>The flicker clip for a slot's state. Strip LENGTHS differ (8 blue, 8 green, 5 red), so a
    /// clip is only ever valid against its own texture.</summary>
    public static SpriteAnimationFrame[] Clip(Flame state) => state switch
    {
        Flame.Carried => BlueFrameSet,
        Flame.Burning => GreenFrameSet,
        _ => RedFrameSet,
    };

    /// <summary>The asset key for a slot's state.</summary>
    public static string Key(Flame state) => state switch
    {
        Flame.Carried => BlueKey,
        Flame.Burning => GreenKey,
        _ => RedKey,
    };

    private static SpriteAnimationFrame[] BuildClip(string assetKey, int frames)
    {
        var clip = new SpriteAnimationFrame[frames];
        for (var i = 0; i < frames; i++)
            clip[i] = new SpriteAnimationFrame
            {
                AssetKey = assetKey,
                Source = CellRect(i),
                Duration = FrameSeconds,
            };
        return clip;
    }
}
