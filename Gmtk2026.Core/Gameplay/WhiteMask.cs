using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoDreams.State;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Builds a WHITE SILHOUETTE of a sprite sheet: same size, same layout, every pixel turned white and
/// every alpha kept. Swapping a sprite's sheet to one of these flashes it white without touching the
/// art it is flashing.
///
/// <para><b>Why this exists at all.</b> <c>SpriteInfoComponent.Color</c> is a MULTIPLY tint, so it can
/// only ever darken: there is no value that makes a blue flame read white. The meter needs exactly that —
/// a flame blinks white while it is being burned, hearts blink white when one is won — so the whitening
/// has to come from a different texture rather than a different colour. Deriving it at runtime beats
/// authoring a second strip per icon: it cannot fall out of sync with the art, and it costs one 64x8
/// texture.</para>
///
/// <para><b>Why the swap survives the animator.</b> <c>SpriteAnimationSystem</c> only reassigns
/// <c>SpriteSheet</c> when a frame's <c>AssetKey</c> DIFFERS from the sprite's current one; it always
/// writes <c>Source</c>. So a caller that swaps the sheet and leaves <c>AssetKey</c> alone keeps its
/// swap while the clip goes on stepping source rects — the icon flickers through its normal frames, in
/// white. That is the whole mechanism, and it depends on that guard being on the KEY and not the
/// texture.</para>
/// </summary>
public static class WhiteMask
{
    /// <summary>A white-silhouette twin of <paramref name="source"/>, or null if there is nothing to
    /// copy. The caller owns the returned texture.</summary>
    public static Texture2D Build(GraphicsDevice device, Texture2D source, string label)
    {
        if (device == null || source == null) return null;

        var pixels = new Color[source.Width * source.Height];
        source.GetData(pixels);

        // Straight or PREMULTIPLIED alpha? The same art reaches us both ways: the content pipeline
        // premultiplies (PremultiplyAlpha=True in Content.mgcb) but the desktop `file:` loader reads the
        // PNG as-is. Premultiplied can never have a channel above its own alpha, so one pixel that does
        // proves the sheet is straight — and getting this backwards is not subtle: white premultiplied
        // as if it were straight draws an opaque white BLOCK over the icon's transparent margin.
        var straight = false;
        foreach (var pixel in pixels)
            if (pixel.R > pixel.A || pixel.G > pixel.A || pixel.B > pixel.A) { straight = true; break; }

        for (var i = 0; i < pixels.Length; i++)
        {
            var alpha = pixels[i].A;
            pixels[i] = straight ? new Color((byte)255, (byte)255, (byte)255, alpha)
                                 : new Color(alpha, alpha, alpha, alpha);
        }

        var mask = new Texture2D(device, source.Width, source.Height);
        mask.SetData(pixels);
        Logger.Debug($"White mask built for {label} ({source.Width}x{source.Height}, " +
                     $"{(straight ? "straight" : "premultiplied")} alpha).");
        return mask;
    }
}
