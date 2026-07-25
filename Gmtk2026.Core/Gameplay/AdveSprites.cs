using Gmtk2026.Gameplay.Component;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The adve sheet contract — the code half of <c>tools/build-adve-sheets.py</c>'s layout: the 8px
/// tileset (24 columns, rows 0-20: terrain blocks, props, streams). Terrain autotile rules address
/// rows 0-20 (see <c>GameplayLayers.BlockRules</c>) and the generator's decoration pass addresses the
/// prop cells by (column, row) through <c>BiomeSpec</c>.
///
/// <para>The sheet also carries two APPENDED rows of pack critters (21-22) that used to skin the
/// enemies. Nothing reads them now — the bestiary is hand-drawn (<see cref="EnemySprites"/>) — but
/// they are left in the bake so the terrain rows keep their coordinates.</para>
/// </summary>
public static class AdveSprites
{
    public const string SheetKey = "file:Art/Terrain/Adve.png";
    public const int Tile = 8;
}
