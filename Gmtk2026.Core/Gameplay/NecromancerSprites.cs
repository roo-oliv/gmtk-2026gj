using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The NECROMANCER's art contract: two 32x32 strips — <c>necromancer_idle.png</c> (4 frames) and
/// <c>necromancer_spellcasting.png</c> (3 frames) — plus the two flames his fight is fought with.
///
/// <para><b>He is drawn on the same 32px cell as the bestiary but he is not one of them.</b> The cell is
/// shared so his feet anchor exactly the way a skeleton's do; everything else about him (health, the
/// lifebar, staying put, the flame patterns) is his own.</para>
///
/// <para><b>The origin follows the atlas rule</b> — the art's ground line minus the collider's half-height,
/// so his transform is his collider CENTRE and his boots land on the surface. His ink fills rows 15..31 of
/// the idle cell and 11..31 of the spellcast one, both bottomed in the cell, so both strips share one
/// ground line at row 32 and a clip swap cannot make him hop.</para>
///
/// <para><b>The spellcast strip does double duty</b>: it is the COUNTDOWN SPELL ceremony (played at the
/// camera, world frozen) and it is also what he wears for the whole fight. That is deliberate — the thing
/// he is doing to the world and the thing he is doing to the player are the same act.</para>
/// </summary>
public static class NecromancerSprites
{
    public const string IdleKey = "file:Art/Characters/necromancer_idle.png";
    public const string CastKey = "file:Art/Characters/necromancer_spellcasting.png";

    /// <summary>Frame cell, square — the bestiary's own 32px grid.</summary>
    public const int Cell = 32;

    public const int IdleFrames = 4;
    public const int CastFrames = 3;

    /// <summary>Seconds per frame. The cast is quicker than the idle: a spell should look like effort.</summary>
    public const float IdleFrameSeconds = 0.16f;
    public const float CastFrameSeconds = 0.11f;

    /// <summary>His BODY box, which is not his art cell. Wider and taller than a skeleton's 8x14 because he
    /// is a boss and should feel like one to swing at, but nothing like the 32px cell — his robe and the
    /// glow around his hands reach well outside anything that should be hittable.</summary>
    public static readonly Vector2 Collider = new(14, 20);

    /// <summary>Half his collider, as a compile-time constant — the offset from his transform down to his
    /// feet, which is what anything drawn "under him" (the lifebar) has to measure from.</summary>
    public const float ColliderHalfHeight = 10f;

    /// <summary>The art's ground line: ink is bottomed in the cell, so the surface is the cell's own base.
    /// The origin is that minus half the collider, the same rule the witch atlas uses.</summary>
    public const int FeetRow = Cell;
    public static readonly Vector2 Origin = new(Cell / 2f, FeetRow - ColliderHalfHeight);

    public static Rectangle CellRect(int frame) => new(frame * Cell, 0, Cell, Cell);

    public static readonly SpriteAnimationFrame[] Idle = BuildClip(IdleKey, IdleFrames, IdleFrameSeconds);
    public static readonly SpriteAnimationFrame[] Cast = BuildClip(CastKey, CastFrames, CastFrameSeconds);

    /// <summary>How long one pass of the cast strip takes — what the ceremony's 1s hold is measured
    /// against, so the animation and the pause cannot drift apart.</summary>
    public static float CastLoopSeconds => CastFrames * CastFrameSeconds;

    private static SpriteAnimationFrame[] BuildClip(string assetKey, int frames, float seconds)
    {
        var clip = new SpriteAnimationFrame[frames];
        for (var i = 0; i < frames; i++)
            clip[i] = new SpriteAnimationFrame
            {
                AssetKey = assetKey,
                Source = CellRect(i),
                Duration = seconds,
            };
        return clip;
    }
}

/// <summary>
/// The two flames the Necromancer fights with: the PURPLE one that hurts (<c>purple_fire.png</c>, 8 frames
/// of 8x8) and the WHITE one that only warns (<c>white_flame.png</c>, 5 frames of 8x8).
///
/// <para><b>The white flame is the whole fairness of the fight.</b> Every purple flame is preceded by
/// <see cref="TelegraphSeconds"/> of a white one burning in the exact spot it will occupy, and the white
/// one cannot damage. A pattern the player can read is a pattern the player can beat; without the tell,
/// orbiting projectiles on a 3x-zoomed screen are just an unavoidable tax.</para>
///
/// <para><b>The hitbox is 4x4, not the 8x8 cell</b> — centred horizontally and sitting on the sprite's
/// BASE, because the art draws a flame whose upper half is flicker and taper. Being clipped by the wisp at
/// the top of a flame reads as a bug; being burned by its body does not.</para>
/// </summary>
public static class BossFireSprites
{
    public const string PurpleKey = "file:Art/Characters/purple_fire.png";
    public const string WhiteKey = "file:Art/Characters/white_flame.png";

    public const int Cell = 8;
    public const int PurpleFrames = 8;
    public const int WhiteFrames = 5;
    public const float FrameSeconds = 0.09f;

    /// <summary>How long the white flame burns before the purple one replaces it.</summary>
    public const float TelegraphSeconds = 0.5f;

    /// <summary>Damage box, in pixels: centred horizontally on the sprite, bottomed vertically.</summary>
    public static readonly Vector2 Hitbox = new(4, 4);

    /// <summary>Sprite origin — cell centre horizontally, cell BASE vertically, so a flame's position IS
    /// the point it stands on and the hitbox derives from the same anchor.</summary>
    public static readonly Vector2 Origin = new(Cell / 2f, Cell);

    /// <summary>The hitbox's centre, relative to the flame's position (its base).</summary>
    public static readonly Vector2 HitboxCentre = new(0, -Hitbox.Y / 2f);

    public static Rectangle CellRect(int frame) => new(frame * Cell, 0, Cell, Cell);

    public static readonly SpriteAnimationFrame[] Purple = BuildClip(PurpleKey, PurpleFrames);
    public static readonly SpriteAnimationFrame[] White = BuildClip(WhiteKey, WhiteFrames);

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
