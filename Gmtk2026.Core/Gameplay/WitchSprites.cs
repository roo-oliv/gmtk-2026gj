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

    // ------------------------------------------------------- the VERTICAL attacks (up and down)
    //
    // Both live on their own sheets, with their own cell size, because an up-slash reaches ~60px ABOVE her
    // feet and a down-slash ~60px BELOW them while the atlas cell is 40 tall — sized for a body. Growing
    // the atlas would have re-cut all 32 existing cells and every source rect here for two animations; a
    // sheet each costs two textures and two origins. Same conventions as the atlas otherwise: 3 columns
    // (windup / swing / recover), row 0 right and row 1 the baked mirror, feet-anchored frames, and the
    // effect aligned to the body pose it was drawn over.
    public const string UpAttackKey = "file:Art/Characters/witch-attack-up.png";
    public const string UpAttackFxKey = "file:Art/Characters/witch-attack-up-fx.png";
    public const string DownAttackKey = "file:Art/Characters/witch-attack-down.png";
    public const string DownAttackFxKey = "file:Art/Characters/witch-attack-down-fx.png";

    // ------------------------------------------------------------------------------ the HEALING effect
    //
    // Green sparkles that play at her feet while she burns flames into a heart (FlameHealSystem). Its own
    // 32x32 grid rather than an atlas row: the atlas cell is 96 wide for a slash that reaches out front,
    // and this effect is square, small, and belongs under her rather than beside her.
    //
    // NOTE THE INK SITS LOW IN THE CELL (rows 25..31 of 32) — the artist drew it as something rising off
    // the FLOOR, which is also why healing requires standing on ground. Anchoring the cell's CENTRE on the
    // player's transform therefore lands the sparkles at her feet, because her transform is her body
    // centre and the collider is 18 tall: +9..+15 from centre is exactly her boots and just below.
    public const string HealFxKey = "file:Art/Characters/witch-healing-fx.png";

    public const int HealFxCell = 32;
    public const int HealFxFrames = 5;

    /// <summary>Seconds per sparkle frame — a shimmer, faster than the life fires' 0.11s flicker.</summary>
    public const float HealFxFrameSeconds = 0.08f;

    /// <summary>The row the sparkles' BASE sits on within the cell — the ink fills rows 25..31, so its
    /// bottom edge is the cell's own bottom edge.</summary>
    public const int HealFxBaseRow = HealFxCell;

    /// <summary>
    /// Anchored so the effect's BASE lands on her FEET, following the same rule as the atlas origins: the
    /// art's ground line minus the collider's half-height, because the player's transform is her body
    /// centre and the collider is 18 tall (see <see cref="OriginRight"/>, which is <c>FeetRow + 1 - 9</c>).
    ///
    /// <para>The cell centre (16) was wrong and visibly so: it put the ink at +9..+16 from her transform
    /// while her feet are at +9, so the whole effect sat in the 7px BELOW her boots and read as something
    /// on the floor in front of her rather than something rising off her.</para>
    /// </summary>
    public static readonly Vector2 HealFxOrigin = new(HealFxCell / 2f, HealFxBaseRow - 9);

    public static Rectangle HealFxCellRect(int frame) =>
        new(frame * HealFxCell, 0, HealFxCell, HealFxCell);

    private static readonly SpriteAnimationFrame[] HealFxClipFrames = BuildHealFxClip();

    /// <summary>The looping sparkle clip.</summary>
    public static SpriteAnimationFrame[] HealFxClip => HealFxClipFrames;

    private static SpriteAnimationFrame[] BuildHealFxClip()
    {
        var clip = new SpriteAnimationFrame[HealFxFrames];
        for (var i = 0; i < HealFxFrames; i++)
            clip[i] = new SpriteAnimationFrame
            {
                AssetKey = HealFxKey,
                Source = HealFxCellRect(i),
                Duration = HealFxFrameSeconds,
            };
        return clip;
    }

    public const int VertCellWidth = 48;
    public const int VertCellHeight = 96;

    /// <summary>Where her feet sit inside the taller cell, per direction — the ONLY thing that differs
    /// between the two sheets, and the whole point of them: up needs the room above her, down below.
    /// Mirrors tools/build-witch-atlas.py's UP_FEET_ROW / DOWN_FEET_ROW.</summary>
    public const int UpFeetRow = 88;
    public const int DownFeetRow = 31;

    /// <summary>
    /// Her legs' x inside the vertical cell — <b>23, not the atlas's 16</b>.
    ///
    /// <para>The atlas's 16 is the centre of a 32px source frame. These cells are 48 wide (room for the
    /// slash above or below rather than out front) and the artist places her 7px further right in them, so
    /// reusing 16 anchors the sprite off her own legs and her body jumps sideways the instant an attack
    /// starts. Measured, not assumed: aligning her standing lower body against the idle frame gives the
    /// same dx = -7 on all six vertical frames, and the bake tool prints the value it measures so a new
    /// sheet cannot quietly disagree with this constant.</para>
    /// </summary>
    public const int VertLegsX = 23;

    /// <summary>Columns of both sheets in a pair, by swing phase. The FX sheets share the layout, and their
    /// windup column is empty by construction (the windup shows the body only).</summary>
    public const int VertWindupColumn = 0;
    public const int VertSwingColumn = 1;
    public const int VertRecoverColumn = 2;

    public static readonly Vector2 UpOriginRight = new(VertLegsX, UpFeetRow + 1 - 9);
    public static readonly Vector2 UpOriginLeft = new(VertCellWidth - 1 - VertLegsX, UpFeetRow + 1 - 9);
    public static readonly Vector2 DownOriginRight = new(VertLegsX, DownFeetRow + 1 - 9);
    public static readonly Vector2 DownOriginLeft = new(VertCellWidth - 1 - VertLegsX, DownFeetRow + 1 - 9);

    public static Rectangle VertCellRect(int column, bool facingLeft) =>
        new(column * VertCellWidth, facingLeft ? VertCellHeight : 0, VertCellWidth, VertCellHeight);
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

    // The upward swing's three poses. They live on a DIFFERENT sheet with a different cell size, so the
    // animation frames carry UpAttackKey and the up rects — and anything switching to one of these must
    // also switch the sprite's Origin (see IsUpAttackClip).
    public const int ClipUpAttackWindup = 12;
    public const int ClipUpAttackSwing = 13;
    public const int ClipUpAttackRecover = 14;
    public const int ClipDownAttackWindup = 15;
    public const int ClipDownAttackSwing = 16;
    public const int ClipDownAttackRecover = 17;
    private const int ClipCount = 18;

    /// <summary>Whether a clip index draws from the UP sheet, and therefore needs
    /// <see cref="UpOriginRight"/>/<see cref="UpOriginLeft"/> rather than the atlas origins. Getting this
    /// wrong puts her feet 48px off, so it is a named question rather than an inline comparison.</summary>
    public static bool IsUpAttackClip(int clip) =>
        clip is ClipUpAttackWindup or ClipUpAttackSwing or ClipUpAttackRecover;

    public static bool IsDownAttackClip(int clip) =>
        clip is ClipDownAttackWindup or ClipDownAttackSwing or ClipDownAttackRecover;

    /// <summary>Whether a clip draws from EITHER vertical sheet — the question the animation system asks
    /// before it picks a cell size, since both differ from the atlas.</summary>
    public static bool IsVerticalAttackClip(int clip) => IsUpAttackClip(clip) || IsDownAttackClip(clip);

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
        clips[ClipUpAttackWindup] = VertStrip(facingLeft, UpAttackKey, VertWindupColumn);
        clips[ClipUpAttackSwing] = VertStrip(facingLeft, UpAttackKey, VertSwingColumn);
        clips[ClipUpAttackRecover] = VertStrip(facingLeft, UpAttackKey, VertRecoverColumn);
        clips[ClipDownAttackWindup] = VertStrip(facingLeft, DownAttackKey, VertWindupColumn);
        clips[ClipDownAttackSwing] = VertStrip(facingLeft, DownAttackKey, VertSwingColumn);
        clips[ClipDownAttackRecover] = VertStrip(facingLeft, DownAttackKey, VertRecoverColumn);
        return clips;
    }

    /// <summary>
    /// Frames over the ATLAS. The asset key is set explicitly, not left null.
    ///
    /// <para>A null <c>AssetKey</c> means "keep whatever texture the sprite already has" — fine while every
    /// clip lived on one sheet, and a trap the moment one does not: coming back from an up-attack clip, the
    /// atlas rects would have been sampled out of the UP sheet, drawing 96x40 crops of a 48x96 image.
    /// Naming the sheet on every frame makes a clip self-contained.</para>
    /// </summary>
    private static SpriteAnimationFrame[] Strip(bool facingLeft, float duration, params int[] columns)
    {
        var frames = new SpriteAnimationFrame[columns.Length];
        for (var i = 0; i < columns.Length; i++)
            frames[i] = new SpriteAnimationFrame
            {
                AssetKey = AtlasKey,
                Source = CellRect(columns[i], facingLeft),
                Duration = duration,
            };
        return frames;
    }

    /// <summary>One pose from a VERTICAL sheet — held (duration 0), like the forward attack poses: the
    /// swing clock drives which pose shows, never a timer of the animation's own.</summary>
    private static SpriteAnimationFrame[] VertStrip(bool facingLeft, string sheet, int column) =>
    [
        new SpriteAnimationFrame
        {
            AssetKey = sheet,
            Source = VertCellRect(column, facingLeft),
            Duration = 0f,
        },
    ];
}
