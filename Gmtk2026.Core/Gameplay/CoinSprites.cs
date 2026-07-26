using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The coin art contract: the tumbling coin it is while airborne and the resting coin that glints on
/// the ground (<c>Content/Art/Characters/{falling,idle}_coin.png</c>, 32x32 frames in one row, 7 each).
/// Drawn at 1:1 like all art here — one art pixel is one world pixel.
///
/// <para><b>The falling clip has a direction.</b> The artist drew the tumble travelling LEFT TO RIGHT,
/// so a coin thrown the other way sets <c>SpriteInfoComponent.FlipHorizontally</c>. The resting clip is
/// a flat coin with a shine sweeping over it and needs no mirror.</para>
///
/// <para><b>Both origins are the coin's BOTTOM edge</b> (the tumbling body sits at y13-18, the resting
/// one at y14-15 of the cell), so a coin's transform position IS the point it rests on. Landing then
/// snaps that position to the surface, and the sprite swap between clips never moves it.</para>
/// </summary>
public static class CoinSprites
{
    public const string FallingKey = "file:Art/Characters/falling_coin.png";
    public const string IdleKey = "file:Art/Characters/idle_coin.png";

    public const int Cell = 32;

    /// <summary>The coin's actual INK inside the cell — 6x6 at the centre, measured off the sheet. The
    /// cell is mostly transparent margin, so anything laying a coin out beside text (the HUD counter, the
    /// chest balloon) must size against this rather than against <see cref="Cell"/>.</summary>
    public const int InkSize = 6;
    public const int Frames = 7;

    /// <summary>Fast while tumbling (it is a spin), slower at rest (it is a glint). The tumble runs at
    /// 0.06s / 1.75 — 75% faster than the first pass, which read as a lazy wobble rather than a spin.
    /// The same clip drives the coin in the HUD counter and in the chest balloon, so they speed up with
    /// it, which is what keeps a coin looking like one coin wherever it appears.</summary>
    public const float FallingFrameSeconds = 0.0343f;
    public const float IdleFrameSeconds = 0.14f;

    /// <summary>Bottom-edge origins inside the cell — see the class doc.</summary>
    public static readonly Vector2 FallingOrigin = new(16, 19);
    public static readonly Vector2 IdleOrigin = new(16, 16);

    public static Rectangle CellRect(int frame) => new(frame * Cell, 0, Cell, Cell);

    public static readonly SpriteAnimationFrame[] Falling =
        BuildClip(FallingKey, FallingFrameSeconds);

    public static readonly SpriteAnimationFrame[] Idle =
        BuildClip(IdleKey, IdleFrameSeconds);

    private static SpriteAnimationFrame[] BuildClip(string assetKey, float seconds)
    {
        var clip = new SpriteAnimationFrame[Frames];
        for (var i = 0; i < Frames; i++)
            clip[i] = new SpriteAnimationFrame
            {
                AssetKey = assetKey,
                Source = CellRect(i),
                Duration = seconds,
            };
        return clip;
    }
}
