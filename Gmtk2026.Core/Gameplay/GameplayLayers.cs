#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component.Level;
using MonoDreams.Draw;
using MonoDreams.LevelEditor.Assets;
using MonoDreams.LevelEditor.Composition;
using MonoDreams.State;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The game's authoring surface, shared by <c>GameplayScreen</c> and <c>EditorScreen</c> so what
/// the editor writes is exactly what the game reads:
/// <list type="bullet">
///   <item><see cref="GameLayer"/> + <see cref="CreateMap"/> — the engine-facing draw-layer map
///   (Y-sort/selection banding for LEGACY non-layered content). Designer-facing draw order now
///   lives on SCENE LAYERS (<c>core.SceneLayer</c> entities the editor creates/reorders); this
///   enum is no longer an authoring surface.</item>
///   <item><see cref="TriggerTypes"/> — the gameplay markers as one-click palette placements
///   (collision boxes, hazards, gate, exit, spawns, chest spots), matching
///   <c>tools/gen_proto_level.py</c>'s conventions byte-for-byte so authored and generated
///   markers are indistinguishable to the game systems.</item>
///   <item><see cref="ResolveSourceContentRoot"/> / <see cref="CreateFileTextureLoader"/> /
///   <see cref="CreateTextureResolver"/> — <c>file:</c> asset keys resolve against the SOURCE
///   content tree in a dev run (drop a PNG, press Refresh, place it — no rebuild) and fall back
///   to the bundled content dir in a shipped build.</item>
/// </list>
/// </summary>
public static class GameplayLayers
{
    /// <summary>Named draw bands, front (1.0) to back (0.0), evenly spaced by
    /// <see cref="DrawLayerMap.FromEnum{TEnum}"/> (step 0.125). Gameplay sprites keep their
    /// existing explicit depths — they fall INSIDE these bands (player 0.7 ∈ Characters,
    /// solids 0.45 ∈ Markers/Decor boundary, etc.); the bands matter for palette placement,
    /// within-band ordering, and selection.</summary>
    public enum GameLayer
    {
        Cursor,      // 1.0    HUD cursor band
        Foreground,  // 0.875  art in front of everything (front palms, vignettes)
        Effects,     // 0.75   slash flash, particles
        Characters,  // 0.625  player / enemies
        Markers,     // 0.5    gameplay markers + gate/chest visuals
        Decor,       // 0.375  props in front of terrain, behind actors
        Terrain,     // 0.25   tiles / platforms art
        BackDecor,   // 0.125  props behind terrain (back palms)
        Background,  // 0.0    sky / far scenery
    }

    /// <summary>The one draw-layer map both screens build (see <see cref="GameLayer"/>).</summary>
    public static DrawLayerMap CreateMap() => DrawLayerMap.FromEnum<GameLayer>();

    /// <summary>
    /// The gameplay markers as palette trigger types — the Tiled-style "colliders and gameplay on
    /// their own layer, separate from art" workflow. Prefixes REUSE the generator's
    /// <c>EntityInfo.Type</c> strings; colliders reuse its layers; the <c>Configure</c> hook
    /// attaches the same <c>gmtk.*</c> component the generator writes. A marker with no gameplay
    /// collision uses an EMPTY layer set: selectable in the editor (border-pick + Edit-only
    /// outline), inert in play.
    /// </summary>
    public static IReadOnlyList<TriggerType> TriggerTypes()
    {
        int[] solidLayers = { CollisionLayers.Solid, CollisionLayers.EnemySolid };
        int[] none = Array.Empty<int>();
        return new[]
        {
            // Collision geometry (art stays on the art bands; these are the invisible boxes).
            new TriggerType("Solid", "Solid Box", new Microsoft.Xna.Framework.Vector2(64, 64))
                { ActiveLayers = solidLayers },
            new TriggerType("Thorn", "Thorns", new Microsoft.Xna.Framework.Vector2(48, 24))
                { ActiveLayers = new[] { CollisionLayers.Hazard }, Configure = e => e.Set(new HazardComponent()) },
            new TriggerType("BossGate", "Boss Gate", new Microsoft.Xna.Framework.Vector2(48, 192))
                { ActiveLayers = solidLayers, Configure = e => e.Set(new GateComponent()) },
            new TriggerType("Exit", "Exit", new Microsoft.Xna.Framework.Vector2(64, 96))
                { ActiveLayers = new[] { CollisionLayers.Goal }, Configure = e => e.Set(new GoalComponent()) },

            // Pure markers (no collision; the run systems read the gmtk.* component + position).
            new TriggerType("PlayerSpawn", "Player Spawn", new Microsoft.Xna.Framework.Vector2(26, 36))
                { ActiveLayers = none, Configure = e => e.Set(new PlayerSpawnComponent()) },
            new TriggerType("ChestSpot", "Chest Spot", new Microsoft.Xna.Framework.Vector2(26, 22))
                { ActiveLayers = none, Configure = e => e.Set(new ChestSpawnComponent()) },
            new TriggerType("EnemySpawn", "Walker", new Microsoft.Xna.Framework.Vector2(24, 24))
                { ActiveLayers = none, Configure = e => e.Set(new EnemySpawnComponent { Kind = "walker" }) },
            new TriggerType("EnemySpawn", "Flyer", new Microsoft.Xna.Framework.Vector2(24, 24))
                { ActiveLayers = none, Configure = e => e.Set(new EnemySpawnComponent { Kind = "flyer" }) },
            new TriggerType("EnemySpawn", "Lunger", new Microsoft.Xna.Framework.Vector2(28, 28))
                { ActiveLayers = none, Configure = e => e.Set(new EnemySpawnComponent { Kind = "lunger" }) },
            new TriggerType("EnemySpawn", "Boss", new Microsoft.Xna.Framework.Vector2(48, 48))
                { ActiveLayers = none, Configure = e => e.Set(new EnemySpawnComponent { Kind = "boss" }) },
        };
    }

    /// <summary>The art drop folder under the source content root (committed — it is the game's
    /// own art, not a third-party pack) and the key root <c>file:</c> keys are rooted at.</summary>
    public const string ArtFolderName = "Art";

    /// <summary>
    /// The 16-case exposure mapping of the Treasure Hunters <c>Terrain (32x32)</c> sheet
    /// (mask bits: U=1 R=2 D=4 L=8, SET = same neighbor): the 3×3 island block at cells (0..2,0..2),
    /// the 1-wide column at (4,0..2), the 1-tall row caps at (0..2,4), the isolated block at (4,4),
    /// with top-edge and interior variants as random alternates. The reference DSL for any future
    /// sheet — swap the cell indices, keep the masks.
    /// </summary>
    public const string TerrainAutotileRules =
        "0:4,4 1:4,2 2:0,4 3:0,2 4:4,0 5:4,1 6:0,0 7:0,1 8:2,4 9:2,2 10:1,4 11:1,2 12:2,0 13:2,1 " +
        "14:1,0|13,0 15:1,1|6,0|7,0";

    /// <summary>
    /// The paint grid this game creates on first paint (the editor's Paint tab + the brush): paint
    /// <b>Wall</b> and the bake derives autotiled terrain art (Terrain band) + merged Solid
    /// colliders; paint <b>Spikes</b> and it derives spike sprites + merged Hazard colliders
    /// carrying <c>gmtk.Hazard</c> (via <see cref="ConfigureTileCollider"/>). One cell = one 32px
    /// editor grid step.
    /// </summary>
    public static TileGridComponent CreateTileGrid()
    {
        var map = CreateMap();
        return new TileGridComponent
        {
            CellSize = 32f,
            Values =
            {
                new TilePaintValue
                {
                    Id = 1,
                    Name = "Wall",
                    Color = new Microsoft.Xna.Framework.Color(96, 112, 144),
                    ActiveLayers = new[] { CollisionLayers.Solid, CollisionLayers.EnemySolid },
                    Passive = true,
                    EntityType = "Solid",
                    TilesetKey = "file:Art/Terrain/Terrain (32x32).png",
                    TileSize = 32,
                    AutotileRules = TerrainAutotileRules,
                    LayerDepth = map.GetDepth(GameLayer.Terrain),
                },
                new TilePaintValue
                {
                    Id = 2,
                    Name = "Spikes",
                    Color = new Microsoft.Xna.Framework.Color(198, 60, 74),
                    ActiveLayers = new[] { CollisionLayers.Hazard },
                    Passive = true,
                    EntityType = "Thorn",
                    TilesetKey = "file:Art/Props/Spikes.png",
                    TileSize = 32,
                    AutotileRules = null, // single-tile sheet — every cell renders cell (0,0)
                    LayerDepth = map.GetDepth(GameLayer.Decor),
                },
            },
        };
    }

    /// <summary>The game half of the tile bake: attaches the gameplay component a baked collider's
    /// paint value calls for (the same components the marker triggers attach).</summary>
    public static void ConfigureTileCollider(DefaultEcs.Entity collider, TilePaintValue value)
    {
        if (string.Equals(value.EntityType, "Thorn", StringComparison.OrdinalIgnoreCase))
            collider.Set(new HazardComponent());
    }

    /// <summary>
    /// The SOURCE content root (the directory holding <c>game.mdproj</c>, e.g.
    /// <c>…/Gmtk2026.Core/Content</c>) when it resolves — any desktop dev run, editor or not —
    /// else null (a shipped build, web). Defensive: platform services without file-system
    /// support resolve to null rather than throwing.
    /// </summary>
    public static string? ResolveSourceContentRoot() =>
        TryResolveProjectContext() is { Resolved: true } context ? context.ProjectRoot : null;

    /// <summary>The resolved project context (source tree anchor), or null when resolution is
    /// unavailable (a shipped build, web) — never throws. Dev game runs use it so prefabs and
    /// <c>file:</c> art read source-first, exactly as fresh as the editor sees them.</summary>
    public static EditorProjectContext? TryResolveProjectContext()
    {
        try
        {
            var context = EditorProjectContext.Resolve("Gmtk2026.Core");
            return context.Resolved ? context : null;
        }
        catch (Exception ex)
        {
            Logger.Debug($"Project context not resolved ({ex.Message}) — using bundled content.");
            return null;
        }
    }

    /// <summary>
    /// The <c>file:</c>-key texture loader both screens share: rooted at the SOURCE content tree
    /// when it resolves (live iteration — a PNG dropped in <c>Content/Art</c> loads without a
    /// rebuild), else at the bundled content dir (<c>Content/Art/**</c> is copied to the build
    /// output; on web, missing files show the loud magenta placeholder until keys graduate to
    /// MGCB content).
    /// </summary>
    public static FileAssetTextureLoader CreateFileTextureLoader(GraphicsDevice graphicsDevice, ContentManager content) =>
        new(graphicsDevice, ResolveSourceContentRoot() ?? content.RootDirectory,
            resolveContentKey: ContentKeyResolver(content));

    /// <summary>A guarded MGCB-content-key loader (load failures are loud nulls, never crashes) —
    /// the non-<c>file:</c> half of every texture-resolution seam.</summary>
    public static Func<string, Texture2D?> ContentKeyResolver(ContentManager content) =>
        key =>
        {
            try
            {
                return content.Load<Texture2D>(key);
            }
            catch (Exception ex)
            {
                Logger.Warning($"Texture '{key}' failed to load: {ex.Message}");
                return null;
            }
        };

    /// <summary>The one texture resolver (content keys via <paramref name="content"/>, <c>file:</c>
    /// keys via <paramref name="fileTextures"/>) shared by the scene reader's rehydration and
    /// <c>SpriteAnimationSystem</c>. Load failures are loud nulls, never crashes.</summary>
    public static Func<string, Texture2D?> CreateTextureResolver(ContentManager content, FileAssetTextureLoader fileTextures)
    {
        var contentKeys = ContentKeyResolver(content);
        return key => FileAssetKey.TryParse(key, out _, out _) ? fileTextures.Load(key) : contentKeys(key);
    }
}
