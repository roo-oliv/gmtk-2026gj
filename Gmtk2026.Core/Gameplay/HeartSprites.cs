using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The HEART art contract — the player's HP, one heart per hit she can take
/// (<c>Content/Art/HUD/heart.png</c>, six 8x8 frames in one row).
///
/// <para><b>Frame 0 does double duty</b>, which is why the strip has no separate empty-heart art: it is
/// both the resting pose the beat returns to AND the still image a MISSING heart shows, distinguished
/// only by colour (<see cref="Palette.HeartMissing"/>) — exactly the trick the fire meter uses for a
/// spent slot. A missing heart therefore also holds still: <c>LifeHudSystem</c> stops its animation
/// rather than letting a dim heart keep pulsing, since a beating empty heart would read as alive.</para>
///
/// <para><b>The beat is in the frame DURATIONS, not in the frame count.</b> Frame 0 holds
/// <see cref="RestFrames"/>x the base and frame 3 holds <see cref="SquashFrames"/>x, so the heart sits
/// still for most of a cycle, snaps through the pulse, and hangs a moment at the extreme — a heartbeat
/// rather than a six-frame loop running at a constant rate. The engine's
/// <c>SpriteAnimationFrame.Duration</c> is per frame, so this needs no special-casing anywhere: the
/// clip carries its own rhythm.</para>
/// </summary>
public static class HeartSprites
{
    public const string Key = "file:Art/HUD/heart.png";

    /// <summary>Frame cell size (square) — the pack's 8px grid, same as the fires and the terrain.</summary>
    public const int Cell = 8;

    public const int Frames = 6;

    /// <summary>The still frame: the resting pose, and the missing-heart image when re-tinted.</summary>
    public const int RestFrame = 0;

    /// <summary>Seconds for a BASE frame. The two held frames below are multiples of it, so the whole
    /// beat is `(RestFrames + 4 + SquashFrames)` base frames long — 13 of them, ~1.17s per beat.</summary>
    public const float FrameSeconds = 0.09f;

    /// <summary>Frame 0 holds this many base frames — the long rest between beats.</summary>
    public const int RestFrames = 6;

    /// <summary>Frame 3 holds this many — the hang at the far end of the pulse.</summary>
    public const int SquashFrames = 3;

    public static Rectangle CellRect(int frame) => new(frame * Cell, 0, Cell, Cell);

    private static readonly SpriteAnimationFrame[] BeatClip = BuildBeat();

    /// <summary>The beating clip for a FULL heart.</summary>
    public static SpriteAnimationFrame[] Beat => BeatClip;

    private static SpriteAnimationFrame[] BuildBeat()
    {
        var clip = new SpriteAnimationFrame[Frames];
        for (var i = 0; i < Frames; i++)
        {
            var held = i switch
            {
                0 => RestFrames,
                3 => SquashFrames,
                _ => 1,
            };
            clip[i] = new SpriteAnimationFrame
            {
                AssetKey = Key,
                Source = CellRect(i),
                Duration = FrameSeconds * held,
            };
        }
        return clip;
    }
}
