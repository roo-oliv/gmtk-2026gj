using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The HUD's ENEMY-COUNT icon: <c>Content/Art/HUD/skull_icon.png</c>, 8 frames on a 32x32 grid.
///
/// <para><b>The cell is 32px but the skull is ten pixels across.</b> The artist drew it small inside a big
/// frame, ink filling roughly x11..21, y11..20 — so drawing the whole cell at <c>HudPixelScale</c> would
/// reserve 96 screen pixels for something that occupies thirty of them, and the number beside it would sit
/// a finger's width away. <see cref="Ink"/> is that measured bounding box, and every placement is done
/// against it rather than against the cell: the icon's visual left edge lands where the layout says it
/// should, and the transparent margin stops being the thing positioning it.</para>
///
/// <para>The frames are a slow idle jitter (the jaw shifts a pixel), not a loop with a beat, so it reads as
/// something alive sitting next to a number rather than as an animation demanding attention.</para>
/// </summary>
public static class SkullIconSprites
{
    public const string Key = "file:Art/HUD/skull_icon.png";

    public const int Cell = 32;
    public const int Frames = 8;
    public const float FrameSeconds = 0.14f;

    /// <summary>The measured ink bounds inside a cell, in art pixels. Every frame's ink falls inside this;
    /// frame 5 is the tallest (it reaches a pixel higher) and frames 4-5 the widest.</summary>
    public static readonly Rectangle Ink = new(11, 11, 11, 10);

    public static Rectangle CellRect(int frame) => new(frame * Cell, 0, Cell, Cell);

    /// <summary>Origin placing the INK's left edge and vertical centre at the sprite's position, so the
    /// counter can lay the icon out against the digits without compensating for the empty cell.</summary>
    public static readonly Vector2 Origin = new(Ink.Left, Ink.Center.Y);

    public static readonly SpriteAnimationFrame[] Idle = Build();

    private static SpriteAnimationFrame[] Build()
    {
        var clip = new SpriteAnimationFrame[Frames];
        for (var i = 0; i < Frames; i++)
            clip[i] = new SpriteAnimationFrame
            {
                AssetKey = Key,
                Source = CellRect(i),
                Duration = FrameSeconds,
            };
        return clip;
    }
}
