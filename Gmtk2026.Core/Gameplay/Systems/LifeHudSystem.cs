using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The LIFE METER: the player's health as a row of flickering BLUE fires in the top-left corner, no
/// numbers and no half states — one fire per unit of life, lit or spent. A spent slot stays as a dim
/// ash ghost so the row's width always reads as the whole pool rather than shrinking. The player
/// starts on six; the weakest enemy touch puts one out.
///
/// <para>The row is derived, never authored: the slot count comes from <c>HealthComponent.Max</c>
/// (so a future max-life pickup just grows the row) and the icons are rebuilt whenever the count
/// changes or the entities are gone — which is what makes the system survive the editor's Restart
/// sweep without a KeepAlive entry. Frame animation is the engine's
/// <c>SpriteAnimationComponent</c>/<c>SpriteAnimationSystem</c> (registered earlier in the update
/// pipeline), so a slot flip only rewrites the clip and lets the animator step it; each slot is
/// phase-offset so the row flickers like five separate flames instead of one.</para>
///
/// <para><b>Edit-time policy:</b> register <c>Freeze</c>. The icons are HUD-target sprites, and
/// <c>HudPreviewSystem</c> only re-projects screen-space TEXT into the camera frame — left running
/// in Edit the row would sit glued to the editor window's corner, reading as chrome. Frozen, the
/// meter exists exactly when the game does (▶ Play), which is also when it means anything.</para>
/// </summary>
public sealed class LifeHudSystem : ISystem<GameState>
{
    // Layout, in virtual-resolution HUD pixels (1280x720).
    //
    // The icon is the 8px flame drawn at GameplayLayers.HudPixelScale — the camera's zoom — so a HUD
    // pixel is exactly the size of a world pixel and the flame in the meter matches the identical flame
    // lying on the ground. It used to be drawn at 4x, which put two different pixel sizes on screen at
    // once; a mismatched scale reads as fake pixels, and one thing doing it makes the whole screen look
    // wrong. Spacing is in the same units: one flame plus half of one.
    private const float IconSize = FireSprites.Cell * GameplayLayers.HudPixelScale;
    private const float IconStep = IconSize * 1.5f;
    private const float OriginX = IconSize;
    private const float OriginY = IconSize;
    private const float Depth = 0.95f;

    /// <summary>Seconds of flicker offset between neighbouring slots (kept off any exact multiple
    /// of the clip length, so the row never re-synchronizes).</summary>
    private const float SlotPhase = 0.19f;

    /// <summary>What a slot currently shows. <see cref="Unset"/> is the "never painted" seed, so the
    /// first <c>Update</c> after a rebuild always writes every slot.</summary>
    private enum Fire { Unset = -1, Spent, Lit }

    private readonly World _world;
    private readonly EntitySet _players;
    private readonly PlayerTuning _t;
    private readonly Texture2D _blue;
    private readonly List<Entity> _icons = [];
    private readonly List<Fire> _shown = [];

    public bool IsEnabled { get; set; } = true;

    public LifeHudSystem(World world, PlayerTuning tuning, Texture2D blueFire)
    {
        _world = world;
        _t = tuning;
        _blue = blueFire;
        _players = world.GetEntities()
            .With<HealthComponent>()
            .With<PlayerStateComponent>()
            .AsSet();
        if (blueFire == null)
            Logger.Warning($"Life fire art missing ({FireSprites.BlueKey}) — the meter renders as quads.");
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        foreach (var player in _players.GetEntities())
        {
            var health = player.Get<HealthComponent>();
            var perFire = MathF.Max(1f, _t.LifePointsPerFire);
            var slots = Math.Max(0, (int)MathF.Ceiling(health.Max / perFire));
            EnsureIcons(slots);

            for (var i = 0; i < _icons.Count; i++)
            {
                // Points still burning in THIS slot: the pool fills the row left to right, so slot i
                // owns points [i·perFire, (i+1)·perFire).
                var inSlot = MathHelper.Clamp(health.Current - i * perFire, 0f, perFire);
                var fire = inSlot >= perFire - 0.001f ? Fire.Lit : Fire.Spent;
                if (_shown[i] == fire) continue;
                Show(i, fire);
            }
            return;
        }
    }

    /// <summary>Rebuilds the row when the slot count changed or the icons are gone (the editor's
    /// Restart sweep) — the meter owns no lifecycle beyond "match the pool".</summary>
    private void EnsureIcons(int slots)
    {
        var intact = _icons.Count == slots;
        if (intact)
            foreach (var icon in _icons)
                if (!icon.IsAlive) { intact = false; break; }
        if (intact) return;

        foreach (var icon in _icons)
            if (icon.IsAlive) icon.Dispose();
        _icons.Clear();
        _shown.Clear();

        for (var i = 0; i < slots; i++)
        {
            var icon = _world.CreateEntity();
            icon.Set(new EntityInfoComponent("LifeHud", $"fire{i}"));
            icon.Set(new TransformComponent(new Vector2(OriginX + i * IconStep, OriginY)));
            icon.Set(new SpriteInfoComponent
            {
                SpriteSheet = _blue,
                Source = FireSprites.CellRect(0),
                Size = new Vector2(IconSize),
                Origin = Vector2.Zero, // the transform is the icon's top-left
                Color = Color.White,
                Target = RenderTargetID.HUD,
                LayerDepth = Depth,
            });
            icon.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.HUD });
            icon.Set(new SpriteAnimationComponent { Time = i * SlotPhase });
            icon.Set<VisibleComponent>();
            _icons.Add(icon);
            _shown.Add(Fire.Unset); // the first Update paints every slot
        }
    }

    /// <summary>Paints one slot: losing a fire only DIMS it to ash (same strip, same flicker frame),
    /// so the row never jumps — the first paint after a rebuild also installs the clip.</summary>
    private void Show(int slot, Fire fire)
    {
        var icon = _icons[slot];
        var first = _shown[slot] == Fire.Unset;

        ref var sprite = ref icon.Get<SpriteInfoComponent>();
        sprite.Color = fire == Fire.Spent ? Palette.LifeSpent : Color.White;

        if (first)
        {
            sprite.SpriteSheet = _blue;
            sprite.AssetKey = FireSprites.BlueKey;
            sprite.Source = FireSprites.CellRect(0);
            sprite.Size = new Vector2(IconSize);

            ref var anim = ref icon.Get<SpriteAnimationComponent>();
            anim.Frames = FireSprites.Clip(blue: true);
            anim.Time = slot * SlotPhase;
            anim.FrameIndex = -1; // the animator applies frame 0 on its next pass
            anim.Playing = true;
        }

        _shown[slot] = fire;
    }

    public void Dispose()
    {
        foreach (var icon in _icons)
            if (icon.IsAlive) icon.Dispose();
        _icons.Clear();
        _players.Dispose();
    }
}
