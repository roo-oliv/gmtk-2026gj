using Microsoft.Xna.Framework;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The hand-drawn enemy art contract: the walking skeleton, the flying skull, and the body each
/// leaves behind (<c>Content/Art/Characters/</c>, 32x32 frames in one row).
///
/// <para><b>Drawn at 1:1, like everything else.</b> One art pixel is one world pixel — the same pixel
/// as a terrain tile and as the witch. The old enemies were 8px sheet cells stretched to 24px, which
/// put three different pixel sizes on screen at once; nothing here scales.</para>
///
/// <para><b>The hitbox is the BODY, not the sprite.</b> Both enemies wear a blue flame (eyes and a
/// wisp that drifts outside the body's silhouette) — that is FX and no part of the collider, so the
/// boxes below are measured from the non-flame pixels only: the skeleton is 10x15 at x11-20, y17-31
/// (feet on the cell's bottom row) and the skull 9x16 at x12-20, y11-27 (its 1px float bob is drawn
/// into the frames). Each collider is 8x14 — the player's own width, inset a pixel from the art — and
/// its ORIGIN is the collider's centre inside the cell, which is what anchors sprite to body.</para>
///
/// <para><b>Facing is a FLIP.</b> The art faces right; <c>SpriteInfoComponent.FlipHorizontally</c>
/// mirrors it for left. Both bodies are centred on the cell's midline, so one origin serves both
/// facings.</para>
/// </summary>
public static class EnemySprites
{
    public const string SkeletonKey = "file:Art/Characters/skeleton.png";
    public const string SkullKey = "file:Art/Characters/skull.png";
    public const string SkeletonDeadKey = "file:Art/Characters/skeleton_dead.png";
    public const string SkullDeadKey = "file:Art/Characters/skull_dead.png";

    /// <summary>Frame cell size (square) for every clip here, alive or dead.</summary>
    public const int Cell = 32;

    public const int Frames = 8;

    /// <summary>Seconds per frame. Both clips are idle/locomotion loops the artist drew as a single
    /// cycle, so one rate covers walking, floating and flickering.</summary>
    public const float FrameSeconds = 0.12f;

    /// <summary>The body box — the player's width, so a slash that looks like it connects does.</summary>
    public static readonly Vector2 Collider = new(8, 14);

    /// <summary>Collider centre inside the 32x32 cell, per kind (see the class doc's measurements).</summary>
    public static readonly Vector2 SkeletonOrigin = new(16, 25);
    public static readonly Vector2 SkullOrigin = new(16, 19);

    /// <summary>A corpse's origin is its own BOTTOM edge, so it lies on the ground line it landed on
    /// (the artist drew both remains around the cell's middle, not on its bottom row).</summary>
    public static readonly Vector2 SkeletonDeadOrigin = new(16, 16);
    public static readonly Vector2 SkullDeadOrigin = new(16, 18);

    /// <summary>The box a slash has to overlap to smash a BODY, and how far above the corpse's
    /// bottom-centre transform it sits. Generous on purpose: breaking bones is a toy, not a test of
    /// aim, and both remains are small (the skeleton's 10x7, the skull's 16x9).</summary>
    public static readonly Vector2 CorpseHitbox = new(18, 14);
    public const float CorpseHitboxRise = 7f;

    /// <summary>The bone grey both remains are drawn in — what a smashed body throws off, so the burst
    /// reads as that body coming apart rather than as a generic puff.</summary>
    public static readonly Microsoft.Xna.Framework.Color BoneColor = new(178, 183, 189);

    public static Rectangle CellRect(int frame) => new(frame * Cell, 0, Cell, Cell);

    /// <summary>The whole 32x32 frame, for the single-frame corpses.</summary>
    public static Rectangle FullCell => new(0, 0, Cell, Cell);

    private static readonly SpriteAnimationFrame[] SkeletonClip = BuildClip(SkeletonKey);
    private static readonly SpriteAnimationFrame[] SkullClip = BuildClip(SkullKey);

    public static string Key(EnemyKind kind) => kind == EnemyKind.Skull ? SkullKey : SkeletonKey;
    public static string DeadKey(EnemyKind kind) => kind == EnemyKind.Skull ? SkullDeadKey : SkeletonDeadKey;

    public static Vector2 Origin(EnemyKind kind) => kind == EnemyKind.Skull ? SkullOrigin : SkeletonOrigin;

    public static Vector2 DeadOrigin(EnemyKind kind) =>
        kind == EnemyKind.Skull ? SkullDeadOrigin : SkeletonDeadOrigin;

    public static SpriteAnimationFrame[] Clip(EnemyKind kind) =>
        kind == EnemyKind.Skull ? SkullClip : SkeletonClip;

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
