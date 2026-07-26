using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The hand-drawn chests (<c>Content/Art/Props/{gold,silver,diamond}_chest.png</c>): one 7-frame strip
/// per tier that IS the unlock, read three ways.
///
/// <list type="bullet">
///   <item><b>Frame 0 — locked.</b> Lid shut with the padlock still hanging on the front.</item>
///   <item><b>The whole strip — unlocking.</b> The lock breaks off and rises out of frame while the lid
///   swings open. Played ONCE (<c>SpriteAnimationComponent.Loop = false</c>, which holds the final frame
///   and clears <c>Playing</c>), so a chest that has been opened simply stays opened with no extra
///   state to track.</item>
///   <item><b>Frame 6 — opened.</b> What a chest shows for the rest of the run, and what one already
///   opened shows immediately after a reload.</item>
/// </list>
///
/// <para><b>Geometry.</b> Cells are 32 wide and 64 TALL — the extra height is headroom for the padlock
/// to fly up through, not chest. The chest body is the same 22x16..20 in every frame, at x5..26, with its
/// base on the cell's bottom row. <see cref="Origin"/> is therefore (16, 53) rather than the cell centre:
/// a chest marker's transform sits 11px above the floor it was placed on (<c>WorldGenSystem</c> puts it
/// at <c>surfaceY - 11</c> for a 22px-tall marker), so anchoring 11px above the art's base lands the
/// chest on exactly the surface the old placeholder quad stood on.</para>
///
/// <para><b>Tiers.</b> The chest budget deals 'H'/'M'/'L' (3/5/10 per world, costing 25/12/5 coins) and
/// they read in that order by material: diamond, gold, silver.</para>
/// </summary>
public static class ChestSprites
{
    public const string GoldKey = "file:Art/Props/gold_chest.png";
    public const string SilverKey = "file:Art/Props/silver_chest.png";
    public const string DiamondKey = "file:Art/Props/diamond_chest.png";

    public const int CellWidth = 32;
    public const int CellHeight = 64;
    public const int Frames = 7;

    /// <summary>Frame 0 is the locked chest; the last frame is the opened one.</summary>
    public const int LockedFrame = 0;
    public const int OpenedFrame = Frames - 1;

    /// <summary>The frame the unlock SOUND starts on (0-based, so this is the third frame) — the point in
    /// the strip where the lid is actually moving rather than the lock still breaking, which is why it
    /// trails the payment sound instead of stacking on it.
    ///
    /// <para>It lives here because the STRIP is the authority on this animation's timing:
    /// <c>SoundEffectsSystem</c> waits for the sprite's real <c>FrameIndex</c> to reach it rather than
    /// running a timer of its own, so retiming <see cref="FrameSeconds"/> or re-cutting the sheet moves
    /// the sound with the art and nothing has to be kept in sync.</para></summary>
    public const int OpenSoundFrame = 2;

    /// <summary>Seconds per frame of the unlock. 7 frames at this rate is ~0.6s — long enough to read as
    /// a lock breaking off, short enough that it is over before the inventory menu it triggers opens.</summary>
    public const float FrameSeconds = 0.085f;

    /// <summary>See the class doc: 11px above the art's base, matching the marker the chests replaced.</summary>
    public static readonly Vector2 Origin = new(16, 53);

    /// <summary>How far BELOW a chest's transform its base sits — the floor it stands on. The activation
    /// region is anchored here rather than at the transform, so the region is centred on the chest
    /// horizontally but starts at its bottom vertically: standing beside a chest reaches it, and hanging
    /// well above one does not.</summary>
    public const float BaseOffset = 11f;

    /// <summary>Total length of the unlock animation. The world freezes for this long before the inventory
    /// appears, so the lid finishes swinging in view instead of behind a panel.</summary>
    public const float UnlockSeconds = Frames * FrameSeconds;

    public static Rectangle CellRect(int frame) => new(frame * CellWidth, 0, CellWidth, CellHeight);

    /// <summary>The sheet for a dealt tier ('H'/'M'/'L').</summary>
    public static string Key(char tier) => tier switch
    {
        'H' => DiamondKey,
        'M' => GoldKey,
        _ => SilverKey,
    };

    /// <summary>The unlock clip for a tier — every frame of its own sheet, in order.</summary>
    public static SpriteAnimationFrame[] Clip(char tier) => tier switch
    {
        'H' => DiamondClip,
        'M' => GoldClip,
        _ => SilverClip,
    };

    private static readonly SpriteAnimationFrame[] GoldClip = BuildClip(GoldKey);
    private static readonly SpriteAnimationFrame[] SilverClip = BuildClip(SilverKey);
    private static readonly SpriteAnimationFrame[] DiamondClip = BuildClip(DiamondKey);

    private static SpriteAnimationFrame[] BuildClip(string assetKey)
    {
        var clip = new SpriteAnimationFrame[Frames];
        for (var i = 0; i < Frames; i++)
            clip[i] = new SpriteAnimationFrame
            {
                AssetKey = assetKey,
                Source = CellRect(i),
                Duration = FrameSeconds,
            };
        return clip;
    }
}
