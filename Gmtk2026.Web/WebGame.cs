using Microsoft.Xna.Framework;

namespace Gmtk2026.Web
{
    /// <summary>
    /// The BlazorGL host's Game. Gmtk2026.Core's <see cref="Gmtk2026.GameRoot"/> already
    /// gates GraphicsProfile/window setup for the web backend (MONODREAMS_WEB); this subclass exists
    /// only so the Blazor page has a web-named type to construct. Grow Gmtk2026.GameRoot, not this.
    /// </summary>
    public class WebGame : Gmtk2026.GameRoot
    {
    }
}
