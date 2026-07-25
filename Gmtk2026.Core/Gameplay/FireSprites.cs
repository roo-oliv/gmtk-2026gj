using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The LIFE FIRE art contract — the flame strip the life meter and the dropped life pickups share
/// (<c>Content/Art/HUD/blue_fire.png</c>, 8x8 frames laid out left-to-right in one row).
///
/// <para>The fires ARE the health model, not a decoration of it: <b>one blue fire is one life
/// point</b> (see <see cref="PlayerTuning.LifePointsPerFire"/>), the player carries six, and every
/// damage number in the game is a small whole count of them. Enemies shed the same blue fire as a
/// world pickup when they die, so what drops is visibly the thing that lands in the meter.</para>
///
/// <para><b>The two strips are different lengths, and that matters.</b> Blue flickers over 8 frames
/// and red over 5, so a clip is only ever valid against ITS OWN texture — pairing the 8-frame blue
/// clip with the red strip samples three frames off the end of the image, and a pickup that vanishes
/// for three frames of every eight is what "the souls are blinking" looks like. Each frame therefore
/// carries an explicit <c>AssetKey</c>, and <c>SpriteAnimationSystem</c> resolves it through the
/// screen's shared <c>file:</c> resolver.</para>
///
/// <para><see cref="RedKey"/> and its clip are kept for the half-life state the meter no longer
/// uses — nothing in the game reads them today.</para>
/// </summary>
public static class FireSprites
{
    public const string BlueKey = "file:Art/HUD/blue_fire.png";
    public const string RedKey = "file:Art/HUD/red_fire.png";

    /// <summary>Frame cell size (square) — the pack's own 8px grid, same as the terrain.</summary>
    public const int Cell = 8;

    public const int BlueFrames = 8;
    public const int RedFrames = 5;

    /// <summary>Seconds per flicker frame. Fast enough to read as fire, slow enough not to strobe.</summary>
    public const float FrameSeconds = 0.11f;

    /// <summary>A frame's source rect within its strip (one row, frames left to right).</summary>
    public static Rectangle CellRect(int frame) => new(frame * Cell, 0, Cell, Cell);

    private static readonly SpriteAnimationFrame[] BlueFrameSet = BuildClip(BlueKey, BlueFrames);
    private static readonly SpriteAnimationFrame[] RedFrameSet = BuildClip(RedKey, RedFrames);

    /// <summary>The flicker clip for a full (blue) or half (red) fire.</summary>
    public static SpriteAnimationFrame[] Clip(bool blue) => blue ? BlueFrameSet : RedFrameSet;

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
