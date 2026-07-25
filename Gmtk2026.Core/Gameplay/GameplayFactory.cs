using DefaultEcs;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.Component.Physics;
using MonoDreams.State;

namespace Gmtk2026.Gameplay;

/// <summary>
/// Builders for the code-built (never scene-serialized) gameplay entities: the player body, the
/// sword-slash flash, and the controls hint. Everything is a tinted white-pixel quad for the
/// prototype. Layer depths (higher draws on top): solids 0.45 &lt; thorns 0.5 &lt; chests 0.55 &lt;
/// gate 0.6 &lt; enemies 0.68 &lt; player 0.7 &lt; slash 0.75; HUD text 0.95+.
/// </summary>
public static class GameplayFactory
{
    /// <summary>The player: the witch atlas sprite over a small centered collider (leg-to-leg
    /// wide, feet-to-hat-lace tall — the sprite origin anchors her feet to the collider bottom),
    /// active on every sensor layer, camera-followed, carrying the controller + health + loadout
    /// + world clock. A missing atlas falls back to a collider-sized quad, loud in the log.</summary>
    public static Entity CreatePlayer(World world, Vector2 spawn, Texture2D pixel, PlayerTuning tuning,
        Texture2D witchAtlas = null)
    {
        var player = world.CreateEntity();
        player.Set(new EntityInfoComponent("Player"));
        player.Set(new TransformComponent(spawn));
        player.Set(new VelocityComponent());
        player.Set(new BoxColliderComponent(
            tuning.ColliderSize,
            [CollisionLayers.Solid, CollisionLayers.Hazard, CollisionLayers.Goal, CollisionLayers.Enemy]));
        if (witchAtlas != null)
        {
            player.Set(new SpriteInfoComponent
            {
                SpriteSheet = witchAtlas,
                AssetKey = WitchSprites.AtlasKey,
                Source = WitchSprites.CellRect(0, facingLeft: false),
                Size = new Vector2(WitchSprites.CellWidth, WitchSprites.CellHeight),
                Origin = WitchSprites.OriginRight,
                Color = Palette.Player, // near-white; the hurt-blink tint reddens the sprite
                Target = RenderTargetID.Main,
                LayerDepth = 0.7f,
            });
            player.Set(new SpriteAnimationComponent
            {
                Frames = WitchSprites.Clip(WitchSprites.ClipIdle, facingLeft: false),
            });
        }
        else
        {
            Logger.Warning($"Witch atlas missing ({WitchSprites.AtlasKey}) — player renders as a quad.");
            player.Set(new SpriteInfoComponent
            {
                SpriteSheet = pixel,
                Source = new Rectangle(0, 0, 1, 1),
                Size = tuning.ColliderSize,
                Origin = new Vector2(0.5f, 0.5f),
                Color = Palette.Player,
                Target = RenderTargetID.Main,
                LayerDepth = 0.7f,
            });
        }
        player.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        player.Set(new CameraFollowTargetComponent
        {
            DampingX = tuning.CameraDampingX,
            DampingY = tuning.CameraDampingY,
            MaxDistanceX = tuning.CameraMaxDistanceX,
            MaxDistanceY = tuning.CameraMaxDistanceY,
        });
        player.Set(new PlayerStateComponent { LastSafePosition = spawn });
        player.Set(new HealthComponent(tuning.PlayerMaxHealth));
        player.Set(new PlayerLoadoutComponent());
        player.Set(new WorldClockComponent(tuning.CycleSeconds));
        return player;
    }

    /// <summary>The detached forward-slash effect (crescent + trail off the witch FX sheet), one
    /// per world: frame-stepped by <c>AttackSystem</c> through each swing with the direction
    /// locked at the press, transparent between swings. Transform-parented to the player (matrix
    /// link only — lifecycle stays standalone), and sharing the atlas cell geometry and origins,
    /// so it follows without lag and recomposes the original combined frames exactly.</summary>
    public static Entity CreateSlashFx(World world, Texture2D fxSheet, Entity player)
    {
        var fx = world.CreateEntity();
        fx.Set(new EntityInfoComponent("SlashFx"));
        fx.Set(new TransformComponent(Vector2.Zero) { Parent = player.Get<TransformComponent>() });
        fx.Set(new SpriteInfoComponent
        {
            SpriteSheet = fxSheet,
            AssetKey = WitchSprites.FxKey,
            Source = WitchSprites.CellRect(WitchSprites.FxCrescentColumn, facingLeft: false),
            Size = new Vector2(WitchSprites.CellWidth, WitchSprites.CellHeight),
            Origin = WitchSprites.OriginRight,
            Color = Color.Transparent,
            Target = RenderTargetID.Main,
            LayerDepth = 0.75f,
        });
        fx.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        fx.Set(new SlashFxComponent());
        return fx;
    }

    /// <summary>The sword-slash flash: one quad, posed and faded by <c>AttackSystem</c> per swing.</summary>
    public static Entity CreateSlashFlash(World world, Texture2D pixel)
    {
        var flash = world.CreateEntity();
        flash.Set(new EntityInfoComponent("SlashFlash"));
        flash.Set(new TransformComponent(Vector2.Zero));
        flash.Set(new SpriteInfoComponent
        {
            SpriteSheet = pixel,
            Source = new Rectangle(0, 0, 1, 1),
            Size = Vector2.Zero,
            Origin = new Vector2(0.5f, 0.5f),
            Color = Color.Transparent,
            Target = RenderTargetID.Main,
            LayerDepth = 0.75f,
        });
        flash.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        flash.Set(new SlashFlashComponent());
        return flash;
    }

    /// <summary>Static controls hint, bottom-left of the HUD.</summary>
    public static void CreateControlsHint(World world, BitmapFont font)
    {
        var hint = world.CreateEntity();
        hint.Set(new EntityInfoComponent("ControlsHint"));
        hint.Set(new TransformComponent(new Vector2(28, 688)));
        hint.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = 0.95f,
            TextContent = "A/D MOVE  SPACE JUMP  J/CLICK ATTACK  E OPEN CHEST  TAB INVENTORY  R RESET",
            Font = font,
            Color = Palette.HintText,
            Scale = 0.26f,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        hint.Set<VisibleComponent>();
    }
}
