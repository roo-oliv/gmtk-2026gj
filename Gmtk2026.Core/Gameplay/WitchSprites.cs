using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The witch atlas contract — the code half of <c>tools/build-witch-atlas.py</c>'s layout (16
/// columns x 2 rows of 96x40 cells; row 0 faces right, row 1 is the baked mirror). The cell is 96
/// wide for the REWORKED forward slash, whose crescent reaches 60px past her centre (it was 46);
/// she herself needs ~31px of it and the rest is room for the effect she casts. Every frame has
/// the witch's feet on the cell's bottom pixel row with her legs centered on x=16 (x=47 mirrored),
/// so one origin per facing anchors the sprite's feet to the collider's bottom-center for every
/// clip. The slash FX sheet (<see cref="FxKey"/> — crescent + trail, drawn by <c>AttackSystem</c>
/// on a separate entity) shares the same cell geometry and origins, so both sprites anchored at
/// the player's position compose exactly like the original combined attack frames.
///
/// <para>Jump clips are single frames chosen by vertical velocity (<c>PlayerAnimationSystem</c>) —
/// the arc the artist drew into witch_jump.png is stripped at bake time; physics owns the arc.
/// The swing poses (columns 13-15: windup / swing / recover, witch-only) are likewise selected by
/// the swing-phase clock, facing locked to the swing's direction, Hollow-Knight-style.</para>
/// </summary>
public static class WitchSprites
{
    public const string AtlasKey = "file:Art/Characters/witch-atlas.png";
    public const string FxKey = "file:Art/Characters/witch-slash-fx.png";
    public const int CellWidth = 96;
    public const int CellHeight = 40;

    // Slash FX sheet columns (same cell size/origins as the atlas; row 1 mirrored).
    public const int FxCrescentColumn = 0;
    public const int FxTrailColumn = 1;

    /// <summary>The row her FEET stand on in every baked cell (see tools/build-witch-atlas.py).
    /// The rows under it are slack for the broom, which dangles below her boots while she is
    /// rising.</summary>
    public const int FeetRow = 35;

    // The collider's centre within a cell: legs span x[13,20) around x=16, and the feet edge is
    // the bottom of FeetRow (y=36). The collider is 8x18 (leg-to-leg wide, feet-to-hat-lace tall),
    // so its centre sits 9px above that edge — which is what makes the collider bottomed exactly
    // at her feet in EVERY frame, since every frame is baked to the same feet row.
    public static readonly Vector2 OriginRight = new(16, FeetRow + 1 - 9);
    public static readonly Vector2 OriginLeft = new(CellWidth - 1 - 16, FeetRow + 1 - 9);

    public const int ClipIdle = 0;
    public const int ClipWalk = 1;
    public const int ClipJumpTakeoff = 2;
    public const int ClipJumpRise = 3;
    public const int ClipJumpRiseLate = 4;
    public const int ClipJumpApex = 5;
    public const int ClipJumpFall = 6;
    public const int ClipJumpFallFast = 7;
    public const int ClipJumpLand = 8;
    // Swing poses: single frames selected by the swing-phase clock (PlayerAnimationSystem reads
    // PlayerStateComponent.SwingTimer), so body, effect, and damage share one clock.
    public const int ClipAttackWindup = 9;
    public const int ClipAttackSwing = 10;
    public const int ClipAttackRecover = 11;
    private const int ClipCount = 12;

    public const float TakeoffSeconds = 0.07f;
    public const float LandSeconds = 0.09f;
    public const float WalkSpeedThreshold = 20f;

    private static readonly SpriteAnimationFrame[][] RightClips = BuildClips(facingLeft: false);
    private static readonly SpriteAnimationFrame[][] LeftClips = BuildClips(facingLeft: true);

    public static SpriteAnimationFrame[] Clip(int clip, bool facingLeft) =>
        (facingLeft ? LeftClips : RightClips)[clip];

    /// <summary>A cell rect, valid for the atlas AND the FX sheet (same geometry).</summary>
    public static Rectangle CellRect(int column, bool facingLeft) =>
        new(column * CellWidth, facingLeft ? CellHeight : 0, CellWidth, CellHeight);

    private static SpriteAnimationFrame[][] BuildClips(bool facingLeft)
    {
        var clips = new SpriteAnimationFrame[ClipCount][];
        clips[ClipIdle] = Strip(facingLeft, 0.18f, 0, 1, 2, 3); // authored as a bob cycle (frames 1 and 3 match)
        clips[ClipWalk] = Strip(facingLeft, 0.10f, 4, 5);
        clips[ClipJumpTakeoff] = Strip(facingLeft, 0f, 6);
        clips[ClipJumpRise] = Strip(facingLeft, 0f, 7);
        clips[ClipJumpRiseLate] = Strip(facingLeft, 0f, 8);
        clips[ClipJumpApex] = Strip(facingLeft, 0f, 9);
        clips[ClipJumpFall] = Strip(facingLeft, 0f, 10);
        clips[ClipJumpFallFast] = Strip(facingLeft, 0f, 11);
        clips[ClipJumpLand] = Strip(facingLeft, 0f, 12);
        clips[ClipAttackWindup] = Strip(facingLeft, 0f, 13);
        clips[ClipAttackSwing] = Strip(facingLeft, 0f, 14);
        clips[ClipAttackRecover] = Strip(facingLeft, 0f, 15);
        return clips;
    }

    private static SpriteAnimationFrame[] Strip(bool facingLeft, float duration, params int[] columns)
    {
        var frames = new SpriteAnimationFrame[columns.Length];
        for (var i = 0; i < columns.Length; i++)
            frames[i] = new SpriteAnimationFrame { Source = CellRect(columns[i], facingLeft), Duration = duration };
        return frames;
    }
}
