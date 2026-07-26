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
    /// The camera zoom the game runs at — and therefore the ONLY scale factor in the game.
    ///
    /// <para><b>Every art pixel is the same size on screen, everywhere.</b> World art is drawn 1:1 (an
    /// 8px terrain tile is 8 world px, a 32px enemy cell is 32) and the camera magnifies all of it by
    /// this, so one art pixel is exactly this many screen pixels. HUD art therefore has to be drawn at
    /// <see cref="HudPixelScale"/> to match: an 8px flame in the life meter is 24px on the HUD target,
    /// the same size as the identical flame lying on the ground. At this zoom the view is 427x240 world
    /// pixels — sprites read big and you see less of the room, which is the trade. Nothing anywhere is drawn at a
    /// fractional or mismatched scale — mixed pixel sizes read as fake pixels, and once one thing does
    /// it the whole screen looks wrong.</para>
    /// </summary>
    public const float CameraZoom = 3f;

    /// <summary>Integer scale for HUD art, so a HUD pixel matches a world pixel (see
    /// <see cref="CameraZoom"/>). It has to move WITH the zoom, or the meter stops matching the world.</summary>
    public const int HudPixelScale = 3;

    /// <summary>
    /// The game font: PixelOperator8, an <b>8 pixel</b> face (baked from its TTF by
    /// <c>tools/build-bitmap-font.py</c> — drop a .ttf, run it, and the pipeline builds the pair).
    ///
    /// <para><b>Text obeys the pixel rule too, and it did not before.</b> The previous font was a 72px
    /// face drawn at scales like 0.24 and 0.3 — a fractional downsample, which is precisely the fake-pixel
    /// blur <see cref="CameraZoom"/> exists to prevent, applied to every glyph on screen. An 8px face scaled by
    /// a WHOLE number cannot blur: <see cref="HudTextScale"/> is <see cref="HudPixelScale"/> itself, so a
    /// glyph pixel is exactly as big as a terrain pixel.</para>
    ///
    /// <para><b>Bold is the emphasis mechanism, not a bigger size.</b> With one pixel size available,
    /// hierarchy comes from weight and colour rather than from scaling text to fractional sizes; the one
    /// exception is the countdown (<see cref="HeadlineTextScale"/>), which is the run and is allowed to
    /// dominate at a larger WHOLE multiple.</para>
    /// </summary>
    public const string FontKey = "Fonts/PixelOperator8-fnt";
    public const string BoldFontKey = "Fonts/PixelOperator8-Bold-fnt";

    /// <summary>HUD text scale — the same integer as <see cref="HudPixelScale"/>, so text and HUD art
    /// share one pixel size.</summary>
    public const int HudTextScale = HudPixelScale;

    /// <summary>Menu body text. Denser than the HUD because a panel holds paragraphs, and still a whole
    /// multiple; there is no art inside the panel for it to disagree with.</summary>
    public const int MenuTextScale = 2;

    /// <summary>The countdown only. Twice the HUD, still exact.</summary>
    public const int HeadlineTextScale = HudPixelScale * 2;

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
            // The bestiary, one card each (EnemyKind). Marker size = the creature's own hitbox, so what
            // you place in the editor is the space it will occupy.
            new TriggerType("EnemySpawn", "Skeleton", EnemySprites.Collider)
                { ActiveLayers = none, Configure = e => e.Set(new EnemySpawnComponent { Kind = "skeleton" }) },
            new TriggerType("EnemySpawn", "Skull", EnemySprites.Collider)
                { ActiveLayers = none, Configure = e => e.Set(new EnemySpawnComponent { Kind = "skull" }) },
        };
    }

    /// <summary>The art drop folder under the source content root (committed — it is the game's
    /// own art, not a third-party pack) and the key root <c>file:</c> keys are rooted at.</summary>
    public const string ArtFolderName = "Art";

    /// <summary>
    /// The 16-case exposure rules (mask bits: U=1 R=2 D=4 L=8, SET = same neighbor) for one adve
    /// terrain block whose 5x5 frame sits at sheet cell (<paramref name="cx"/>,<paramref name="cy"/>)
    /// (8px cells, 24 columns — see <c>tools/build-adve-sheets.py</c>). Corners/edges/interiors map
    /// from the frame's geometry; the pack's own idiom covers the thin cases (1-tall shelves reuse
    /// the top row, 1-wide columns the left column, caps the corners). Block bases: dirt (1,1),
    /// stone (9,1), moss (1,8), dark (9,8), snow (1,15), copper (9,15).
    /// </summary>
    public static string BlockRules(int cx, int cy)
    {
        string Cell(int dc, int dr) => $"{cx + dc},{cy + dr}";
        return
            $"0:{Cell(0, 0)} 1:{Cell(0, 4)} 2:{Cell(0, 0)} 3:{Cell(0, 4)} 4:{Cell(0, 0)} " +
            $"5:{Cell(0, 1)}|{Cell(0, 2)}|{Cell(0, 3)} 6:{Cell(0, 0)} " +
            $"7:{Cell(0, 1)}|{Cell(0, 2)}|{Cell(0, 3)} 8:{Cell(4, 0)} 9:{Cell(4, 4)} " +
            $"10:{Cell(1, 0)}|{Cell(2, 0)}|{Cell(3, 0)} " +
            $"11:{Cell(1, 4)}|{Cell(2, 4)}|{Cell(3, 4)} 12:{Cell(4, 0)} " +
            $"13:{Cell(4, 1)}|{Cell(4, 2)}|{Cell(4, 3)} " +
            $"14:{Cell(1, 0)}|{Cell(2, 0)}|{Cell(3, 0)} " +
            $"15:{Cell(1, 1)}|{Cell(2, 1)}|{Cell(3, 1)}|{Cell(1, 2)}|{Cell(2, 2)}|{Cell(3, 2)}|" +
            $"{Cell(1, 3)}|{Cell(2, 3)}|{Cell(3, 3)}";
    }

    /// <summary>
    /// The paint grid this game creates on first paint (the editor's Paint tab + the brush): six
    /// adve terrain flavors (autotiled, merged Solid colliders), plus <b>Lava</b> (surface tiles +
    /// merged Hazard colliders carrying <c>gmtk.Hazard</c> via <see cref="ConfigureTileCollider"/>)
    /// and <b>Water</b> (pure visual, no colliders). One cell = one 8px editor grid step (the adve
    /// tile size; the player collider is 1 cell wide, ~2.25 tall — jump apex ~13 cells).
    /// </summary>
    public static TileGridComponent CreateTileGrid()
    {
        var map = CreateMap();
        var terrainDepth = map.GetDepth(GameLayer.Terrain);
        var grid = new TileGridComponent { CellSize = 8f };

        var flavors = new (byte Id, string Name, Microsoft.Xna.Framework.Color Color, int Cx, int Cy)[]
        {
            (1, "Dirt", new Microsoft.Xna.Framework.Color(139, 87, 54), 1, 1),
            (2, "Moss", new Microsoft.Xna.Framework.Color(75, 125, 64), 1, 8),
            (3, "Stone", new Microsoft.Xna.Framework.Color(130, 140, 160), 9, 1),
            (4, "Dark", new Microsoft.Xna.Framework.Color(70, 75, 95), 9, 8),
            (5, "Snow", new Microsoft.Xna.Framework.Color(225, 230, 240), 1, 15),
            (6, "Copper", new Microsoft.Xna.Framework.Color(190, 105, 50), 9, 15),
        };
        foreach (var f in flavors)
        {
            grid.Values.Add(new TilePaintValue
            {
                Id = f.Id,
                Name = f.Name,
                Color = f.Color,
                ActiveLayers = new[] { CollisionLayers.Solid, CollisionLayers.EnemySolid },
                Passive = true,
                EntityType = "Solid",
                TilesetKey = AdveSprites.SheetKey,
                TileSize = 8,
                AutotileRules = BlockRules(f.Cx, f.Cy),
                LayerDepth = terrainDepth,
            });
        }
        grid.Values.Add(new TilePaintValue
        {
            Id = 7,
            Name = "Lava",
            Color = new Microsoft.Xna.Framework.Color(230, 90, 40),
            ActiveLayers = new[] { CollisionLayers.Hazard },
            Passive = true,
            EntityType = "Thorn",
            TilesetKey = AdveSprites.SheetKey,
            TileSize = 8,
            AutotileRules = "15:19,1|20,1", // the lava surface caps; every mask falls back to 15
            LayerDepth = map.GetDepth(GameLayer.Decor),
        });
        grid.Values.Add(new TilePaintValue
        {
            Id = 8,
            Name = "Water",
            Color = new Microsoft.Xna.Framework.Color(60, 130, 220),
            ActiveLayers = Array.Empty<int>(), // pure visual — no colliders
            Passive = true,
            EntityType = "Water",
            TilesetKey = AdveSprites.SheetKey,
            TileSize = 8,
            AutotileRules = "15:17,1|18,1", // the water surface caps
            LayerDepth = map.GetDepth(GameLayer.Decor),
        });
        return grid;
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
