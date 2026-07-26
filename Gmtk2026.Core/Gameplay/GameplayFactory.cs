using System;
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
            [CollisionLayers.Solid, CollisionLayers.Hazard, CollisionLayers.Goal, CollisionLayers.Enemy,
             CollisionLayers.OneWay]));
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
        // One heart down and no flames: the tutorial room's four flames are the lesson, and a player who
        // starts full has no reason to learn it.
        player.Set(new HealthComponent(tuning.PlayerMaxHealth)
        {
            Current = MathF.Max(1f, tuning.PlayerMaxHealth - tuning.StartingHeartsMissing),
        });
        player.Set(new PlayerLoadoutComponent
        {
            Flames = tuning.StartWithEmptyFlames ? 0 : tuning.MaxFlames,
        });
        player.Set(new WorldClockComponent(tuning.CycleSeconds));
        return player;
    }

    /// <summary>The detached slash effect (crescent + trail; the forward sheet by default, swapped to the
    /// upward pair per swing), one per world: frame-stepped by <c>AttackSystem</c> through each swing with
    /// the direction locked at the press, transparent between swings, and sharing the cell geometry and
    /// origins of the sheet it is drawing from so it recomposes the artist's combined frames exactly.
    ///
    /// <para>It lives in WORLD space, pinned where the swing was cast — see the note below.</para></summary>
    public static Entity CreateSlashFx(World world, Texture2D fxSheet, Entity player)
    {
        var fx = world.CreateEntity();
        fx.Set(new EntityInfoComponent("SlashFx"));
        // NOT parented to the player. A cast slash is a thing in the WORLD, and it is pinned there by
        // AttackSystem the moment the damaging window opens — the same instant, and the same position, the
        // hitbox anchors to. Parented (as this was), the effect slid along with the player while the damage
        // stayed behind: you saw the crescent over an enemy that could not be hit, and the swing landed on
        // air you had already left. Locking the direction was never enough; the POSITION is what makes the
        // visual a promise the hitbox keeps.
        fx.Set(new TransformComponent(Vector2.Zero));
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

    /// <summary>The healing sparkles (one per world): parked on the player's centre and made opaque by
    /// <c>FlameHealSystem</c> while flames are going in, transparent otherwise.
    ///
    /// <para>NOT parented to the player, for the same reason the slash effect is not: a transform parent
    /// would be one more thing to keep in step, and the driving system already writes the position every
    /// frame it matters. Drawn just OVER the player's own depth: the effect is anchored on her base and its
    /// ink rises up her legs, so behind her it was mostly hidden by the silhouette it belongs to.</para></summary>
    public static Entity CreateHealFx(World world, Texture2D sheet)
    {
        var fx = world.CreateEntity();
        fx.Set(new EntityInfoComponent("HealFx"));
        fx.Set(new TransformComponent(Vector2.Zero));
        fx.Set(new SpriteInfoComponent
        {
            SpriteSheet = sheet,
            AssetKey = WitchSprites.HealFxKey,
            Source = WitchSprites.HealFxCellRect(0),
            Size = new Vector2(WitchSprites.HealFxCell),
            Origin = WitchSprites.HealFxOrigin,
            Color = Color.Transparent,
            Target = RenderTargetID.Main,
            // IN FRONT of the player (0.7), not behind her. Tucking it under read as sparkles happening on
            // the far side of a solid silhouette — most of the effect is drawn over her boots and legs, and
            // her body was cutting a hole in the very thing it was supposed to be lifting off her.
            LayerDepth = 0.71f,
        });
        fx.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        fx.Set(new SpriteAnimationComponent
        {
            Frames = WitchSprites.HealFxClip,
            DefaultFrameDuration = WitchSprites.HealFxFrameSeconds,
            Loop = true,
            Playing = false,
        });
        fx.Set(new HealFxComponent());
        return fx;
    }

    // CreateSlashFlash lived here: a white quad standing in for the vertical slashes' missing art. All
    // three swings are drawn now, so the placeholder is gone rather than sitting unused next to the real
    // effect — one way to attack, one thing that draws it.

    // The bottom-left controls hint used to live here — one crammed line
    // ("A/D MOVE  SPACE JUMP  J/CLICK ATTACK  E OPEN CHEST  TAB INVENTORY  R RESET") holding a
    // permanent strip of screen for something a player reads once and then never looks at again, while
    // being too short to explain any of it. The menu's Controls page (H) replaced it: it has the room
    // to say what each key actually does, and it costs nothing when closed.
}
