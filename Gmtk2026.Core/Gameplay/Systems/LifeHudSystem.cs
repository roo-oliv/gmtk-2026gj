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
/// The player's two top-left rows: <b>HEARTS over FLAMES</b>. Hearts are health, one per hit she can
/// take; flames are the stock that buys hearts back (<c>FlameHealSystem</c>). Stacking them in that
/// order is the whole read — the thing you are protecting sits above the thing you spend on it.
///
/// <para><b>Both rows keep full width.</b> A missing heart stays as frame 0 re-tinted
/// (<c>HeartSprites</c> — the strip needs no empty-heart art because its rest frame IS the empty pose),
/// and a spent flame slot becomes a RED fire rather than a dimmed blue ghost, which makes "spent" a
/// different thing rather than a faded version of the same thing. So the rows never shrink and both pools
/// stay countable at a glance.</para>
///
/// <para><b>A missing heart holds still.</b> Its animation is stopped, not merely dimmed: a dim heart
/// that kept beating would read as alive. Live hearts beat IN UNISON (no per-slot phase, unlike the
/// flames) — it is one heartbeat shown five times, and offsetting them would make it five creatures.</para>
///
/// <para><b>Blinking white is a texture swap, not a tint</b> — see <see cref="WhiteMask"/>. Multiply
/// tinting can only darken, so no colour makes a blue flame white. Swapping the sheet to a white
/// silhouette while leaving <c>AssetKey</c> alone gives a white icon that goes on flickering through its
/// normal frames, because the animator only reassigns a sheet when the KEY changes.</para>
///
/// <para><b>Edit-time policy:</b> register <c>Freeze</c>. These are HUD-target sprites and
/// <c>HudPreviewSystem</c> only re-projects screen-space TEXT into the camera frame, so left running in
/// Edit the rows would glue themselves to the editor window's corner and read as chrome.</para>
/// </summary>
public sealed class LifeHudSystem : ISystem<GameState>
{
    // Layout, in virtual-resolution HUD pixels (1280x720). Icons are the 8px art drawn at
    // GameplayLayers.HudPixelScale — the camera's zoom — so a HUD pixel is exactly a world pixel and the
    // flame in the row matches the identical flame lying on the ground.
    private const float IconSize = FireSprites.Cell * GameplayLayers.HudPixelScale;
    private const float IconStep = IconSize * 1.5f;
    private const float OriginX = IconSize;

    /// <summary>Hearts on top.</summary>
    private const float HeartRowY = IconSize;

    /// <summary>Flames under them, a third of an icon clear so the two read as separate rows.</summary>
    private const float FlameRowY = HeartRowY + IconSize + IconSize / 3f;

    /// <summary>Where the row block ends. <c>StatsHudSystem</c> puts the coin counter below this, so the
    /// two systems cannot drift into each other when a row moves.</summary>
    public const float RowsBottom = FlameRowY + IconSize;

    private const float Depth = 0.95f;

    /// <summary>Seconds of flicker offset between neighbouring FLAME slots (kept off any exact multiple
    /// of the clip length, so the row never re-synchronizes). Hearts deliberately get none.</summary>
    private const float SlotPhase = 0.19f;

    /// <summary>One full on-off blink. Two fit inside a flame's 0.3s burn — enough to read as "this one
    /// is going" without strobing.</summary>
    private const float BlinkPeriod = 0.15f;

    /// <summary>Shake travel, in ART pixels each way. Quantising to art pixels rather than screen pixels
    /// is the point: the icon moves by exactly one of its own pixels, so the motion belongs to the same
    /// grid as everything else on screen instead of sliding a third of a pixel at a time.</summary>
    private const int ShakeArtPixels = 1;

    /// <summary>Deliberately NOT <see cref="BlinkPeriod"/>. Locked to the blink the two would read as one
    /// effect pulsing; slightly out of step they read as agitation, which is what a refusal wants.</summary>
    private const float ShakePeriod = 0.11f;

    // The two rows shake on DIFFERENT AXES, which is the whole reason to have both: hearts nod up and down,
    // flames judder side to side. Two refusals that looked identical were telling the player the same thing
    // twice; on separate axes, "you are full" and "you cannot afford it" are distinguishable without
    // reading which row moved.

    private enum Slot { Unset = -1, Empty, Full }

    /// <summary>What a flame slot shows. Green ("burning") is the state that made the heal legible: a flame
    /// already spent on a heart you have not finished buying, so it can be neither blue nor red.</summary>
    private enum FlameSlot { Unset = -1, Spent, Burning, Carried }

    private readonly World _world;
    private readonly EntitySet _players;
    private readonly PlayerTuning _t;
    private readonly HudAnchors _anchors;
    private readonly Texture2D _blue;
    private readonly Texture2D _red;
    private readonly Texture2D _green;
    private readonly Texture2D _heart;
    private readonly Texture2D _blueWhite;
    private readonly Texture2D _redWhite;
    private readonly Texture2D _greenWhite;
    private readonly Texture2D _heartWhite;

    private readonly List<Entity> _hearts = [];
    private readonly List<Slot> _heartShown = [];
    private readonly List<Entity> _flames = [];
    private readonly List<FlameSlot> _flameShown = [];
    // Which icons are currently swapped to their white sheet, so each swap happens exactly once.
    private readonly HashSet<int> _heartsWhite = [];
    private readonly HashSet<int> _flamesWhite = [];

    public bool IsEnabled { get; set; } = true;

    public LifeHudSystem(World world, PlayerTuning tuning, Texture2D blueFire, Texture2D redFire,
        Texture2D greenFire, Texture2D heart, GraphicsDevice device, HudAnchors anchors)
    {
        _world = world;
        _t = tuning;
        _anchors = anchors;
        // The slots never move, so publish them once: a flame in flight aims at a resting centre and is
        // therefore not chasing the horizontal judder above.
        // Sized for the WIDEST the row can get, so item-granted slots have an anchor to fly to.
        var slots = new Vector2[Math.Max(0, tuning.MaxFlames + Items.MaxFlameBonus)];
        for (var i = 0; i < slots.Length; i++)
            slots[i] = new Vector2(OriginX + i * IconStep + IconSize / 2f, FlameRowY + IconSize / 2f);
        anchors.FlameSlots = slots;
        _blue = blueFire;
        _red = redFire;
        _green = greenFire;
        _heart = heart;
        _players = world.GetEntities()
            .With<HealthComponent>()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .AsSet();

        if (blueFire == null)
            Logger.Warning($"Life fire art missing ({FireSprites.BlueKey}) — the flame row renders as quads.");
        if (redFire == null)
            Logger.Warning($"Spent fire art missing ({FireSprites.RedKey}) — empty flame slots will not read.");
        if (greenFire == null)
            Logger.Warning($"Burning fire art missing ({FireSprites.GreenKey}) — a heal in progress will not read.");
        if (heart == null)
            Logger.Warning($"Heart art missing ({HeartSprites.Key}) — the heart row renders as quads.");

        _blueWhite = WhiteMask.Build(device, blueFire, "blue_fire");
        _redWhite = WhiteMask.Build(device, redFire, "red_fire");
        _greenWhite = WhiteMask.Build(device, greenFire, "green_fire");
        _heartWhite = WhiteMask.Build(device, heart, "heart");
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        foreach (var player in _players.GetEntities())
        {
            var health = player.Get<HealthComponent>();
            var loadout = player.Get<PlayerLoadoutComponent>();
            var s = player.Get<PlayerStateComponent>();

            var heartSlots = Math.Max(0, (int)MathF.Ceiling(health.Max));
            EnsureRow(_hearts, _heartShown, _heartsWhite, heartSlots, HeartRowY, "heart");
            EnsureFlameRow(Math.Max(0, loadout.FlameCapacity));

            var hearts = (int)MathF.Round(health.Current);
            for (var i = 0; i < _hearts.Count; i++)
                PaintHeart(i, i < hearts ? Slot.Full : Slot.Empty);
            // Blue while carried, GREEN while burned toward the heart in progress, red once spent for good.
            // The escrow band is [Flames, Flames + FlamesBurned) because flames are taken from the RIGHT of
            // the lit run, so the slot that just went out is the one nearest the empties.
            var escrowEnd = loadout.Flames + s.FlamesBurned;
            for (var i = 0; i < _flames.Count; i++)
                PaintFlame(i, i < loadout.Flames ? FlameSlot.Carried
                    : i < escrowEnd ? FlameSlot.Burning
                    : FlameSlot.Spent);

            ApplyFlashes(s, loadout.Flames);
            return;
        }
    }

    /// <summary>
    /// The white flashes, all derived from <see cref="PlayerStateComponent.HealFeedback"/> and the
    /// won-heart timer — the meter states the heal machine's state rather than keeping one of its own.
    /// </summary>
    private void ApplyFlashes(PlayerStateComponent s, int flames)
    {
        var on = s.HealBlinkClock % BlinkPeriod < BlinkPeriod / 2f;

        var allHearts = false;
        var flameFrom = -1;          // inclusive range over the flame row
        var flameTo = -1;

        // Shake ranges, tracked separately from the flash ranges because they do NOT coincide: a refused
        // heal blinks only the slots it still needs but shakes every slot the heart would cost.
        var shakeHearts = false;
        var flameShakeTo = -1;       // shake indices 0..flameShakeTo

        switch (s.HealFeedback)
        {
            case HealFeedback.Consuming:
                // The rightmost LIT flame is the one being burned: it is the next to go. No shake — this
                // is the case that IS working, and shaking it would read as a complaint.
                if (flames > 0) flameFrom = flameTo = flames - 1;
                break;
            case HealFeedback.HeartsFull:
                allHearts = on;
                shakeHearts = true;      // the whole row refuses together
                break;
            case HealFeedback.NeedMoreFlames:
                // BLINK the empty slots still needed, counted rightward from the last lit one: with 2
                // flames of 4, slots 2 and 3 blink, so "two more" is on screen without a number.
                flameFrom = flames;
                flameTo = Math.Min(_flames.Count, _t.FlamesPerHeart) - 1;
                // SHAKE the whole price, left to right — the flames held AND the blinking empties, so
                // what jitters is the four slots a heart costs rather than only the missing part.
                flameShakeTo = Math.Min(_flames.Count, _t.FlamesPerHeart) - 1;
                break;
        }

        // A won heart flashes AND shakes on its own countdown, whether or not the key is still down.
        var won = s.HeartWonFlash > 0f && s.HeartWonIndex >= 0;
        var wonFlash = won && s.HeartWonFlash % BlinkPeriod < BlinkPeriod / 2f;
        var wonShake = won ? ShakeOffset(s.HeartWonFlash) : 0f;
        var healShake = ShakeOffset(s.HealBlinkClock);

        for (var i = 0; i < _hearts.Count; i++)
        {
            var white = allHearts || (wonFlash && i == s.HeartWonIndex);
            SetWhite(_hearts, _heartsWhite, i, white, _heart, _heartWhite, HeartSprites.Key);

            var offset = shakeHearts ? healShake : 0f;
            if (won && i == s.HeartWonIndex) offset = wonShake;
            Place(_hearts, i, HeartRowY, dx: 0f, dy: offset);   // hearts: VERTICAL
        }
        for (var i = 0; i < _flames.Count; i++)
        {
            var white = on && flameFrom >= 0 && i >= flameFrom && i <= flameTo;
            // The mask has to match whatever the slot is CURRENTLY showing, or the swap back would install
            // the wrong sheet — a green slot flashing white would come back blue.
            var state = _flameShown[i] switch
            {
                FlameSlot.Carried => FireSprites.Flame.Carried,
                FlameSlot.Burning => FireSprites.Flame.Burning,
                _ => FireSprites.Flame.Spent,
            };
            SetWhite(_flames, _flamesWhite, i, white, Sheet(state), Mask(state), FireSprites.Key(state));

            // flames: HORIZONTAL. Note the x offset does NOT change which slot an in-flight flame aims
            // at — the anchors below publish the resting position, so a landing flame is not chasing a
            // juddering target.
            Place(_flames, i, FlameRowY, dx: i <= flameShakeTo ? healShake : 0f, dy: 0f);
        }
    }

    /// <summary>The shake's vertical offset for a given clock: a sine QUANTISED to whole art pixels, so
    /// the icon only ever sits on the same pixel grid as the art inside it (offsets are 0 or
    /// ±<see cref="ShakeArtPixels"/> art pixels, never a third of one).</summary>
    private static float ShakeOffset(float clock)
    {
        var phase = MathF.Sin(clock / ShakePeriod * MathF.Tau);
        return MathF.Round(phase * ShakeArtPixels) * GameplayLayers.HudPixelScale;
    }

    /// <summary>Writes an icon back to its row position plus a shake offset. Every icon is placed every
    /// frame, including the still ones — that is what puts a shaken icon back when its shake ends,
    /// without anything having to remember that it moved.</summary>
    private static void Place(List<Entity> row, int index, float rowY, float dx, float dy)
    {
        var icon = row[index];
        if (!icon.IsAlive) return;
        ref var transform = ref icon.Get<TransformComponent>();
        transform.Position = new Vector2(OriginX + index * IconStep + dx, rowY + dy);
    }

    private Texture2D Mask(FireSprites.Flame state) => state switch
    {
        FireSprites.Flame.Carried => _blueWhite,
        FireSprites.Flame.Burning => _greenWhite,
        _ => _redWhite,
    };

    /// <summary>Swaps one icon between its real sheet and its white silhouette, once per transition.
    ///
    /// <para><c>AssetKey</c> deliberately keeps pointing at the REAL key: the animator compares keys, not
    /// textures, so it keeps stepping this clip's source rects without undoing the swap — and when the
    /// icon later changes state for real (blue to red), the key genuinely changes and the animator
    /// reloads the proper sheet by itself.</para></summary>
    private static void SetWhite(List<Entity> row, HashSet<int> whites, int index, bool white,
        Texture2D real, Texture2D mask, string realKey)
    {
        var already = whites.Contains(index);
        if (white == already) return;
        if (white && mask == null) return;

        var icon = row[index];
        if (!icon.IsAlive) return;
        ref var sprite = ref icon.Get<SpriteInfoComponent>();
        sprite.SpriteSheet = white ? mask : real;
        sprite.AssetKey = realKey;
        if (white) whites.Add(index); else whites.Remove(index);
    }

    /// <summary>Rebuilds a row when its slot count changed or its icons are gone (the editor's Restart
    /// sweep) — the rows own no lifecycle beyond "match the pool".</summary>
    private void EnsureRow(List<Entity> row, List<Slot> shown, HashSet<int> whites, int slots, float y,
        string name)
    {
        var intact = row.Count == slots;
        if (intact)
            foreach (var icon in row)
                if (!icon.IsAlive) { intact = false; break; }
        if (intact) return;

        foreach (var icon in row)
            if (icon.IsAlive) icon.Dispose();
        row.Clear();
        shown.Clear();
        whites.Clear();

        for (var i = 0; i < slots; i++)
        {
            var icon = _world.CreateEntity();
            icon.Set(new EntityInfoComponent("LifeHud", $"{name}{i}"));
            icon.Set(new TransformComponent(new Vector2(OriginX + i * IconStep, y)));
            icon.Set(new SpriteInfoComponent
            {
                Size = new Vector2(IconSize),
                Origin = Vector2.Zero, // the transform is the icon's top-left
                Color = Color.White,
                Target = RenderTargetID.HUD,
                LayerDepth = Depth,
            });
            icon.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.HUD });
            icon.Set(new SpriteAnimationComponent());
            icon.Set<VisibleComponent>();
            row.Add(icon);
            shown.Add(Slot.Unset); // the first paint writes every slot
        }
    }

    private void PaintHeart(int index, Slot slot)
    {
        if (_heartShown[index] == slot) return;
        var icon = _hearts[index];
        if (!icon.IsAlive) return;

        ref var sprite = ref icon.Get<SpriteInfoComponent>();
        sprite.SpriteSheet = _heart;
        sprite.AssetKey = HeartSprites.Key;
        sprite.Size = new Vector2(IconSize);
        sprite.Color = slot == Slot.Full ? Color.White : Palette.HeartMissing;

        ref var anim = ref icon.Get<SpriteAnimationComponent>();
        anim.Frames = HeartSprites.Beat;
        anim.DefaultFrameDuration = HeartSprites.FrameSeconds;
        anim.Loop = true;
        if (slot == Slot.Full)
        {
            // In UNISON: the row is one heartbeat rather than five, so a heart coming BACK adopts the
            // phase the others are already on. Starting it at 0 (which is where a missing heart parks its
            // clock) would leave the healed heart beating against the row for the rest of the run.
            anim.Playing = true;
            anim.Time = LiveBeatTime(index);
            anim.FrameIndex = -1;   // the animator applies frame 0 on its next pass
        }
        else
        {
            // Frozen on the rest frame — which IS the empty-heart image, re-tinted. Time is zeroed too:
            // stopping alone would hold whatever frame the beat happened to be on.
            anim.Playing = false;
            anim.Time = 0f;
            anim.FrameIndex = -1;
            sprite.Source = HeartSprites.CellRect(HeartSprites.RestFrame);
        }
        _heartShown[index] = slot;
        _heartsWhite.Remove(index); // this reload put the real sheet back; a flash re-applies next frame
    }

    /// <summary>The beat phase the already-full hearts are on, so a restored one joins them mid-beat
    /// instead of starting its own. 0 when there is no beating heart to join.</summary>
    private float LiveBeatTime(int except)
    {
        for (var i = 0; i < _hearts.Count; i++)
        {
            if (i == except || _heartShown[i] != Slot.Full) continue;
            var icon = _hearts[i];
            if (icon.IsAlive) return icon.Get<SpriteAnimationComponent>().Time;
        }
        return 0f;
    }

    private void PaintFlame(int index, FlameSlot slot)
    {
        if (_flameShown[index] == slot) return;
        var icon = _flames[index];
        if (!icon.IsAlive) return;

        var state = slot switch
        {
            FlameSlot.Carried => FireSprites.Flame.Carried,
            FlameSlot.Burning => FireSprites.Flame.Burning,
            _ => FireSprites.Flame.Spent,
        };
        ref var sprite = ref icon.Get<SpriteInfoComponent>();
        sprite.SpriteSheet = Sheet(state);
        sprite.AssetKey = FireSprites.Key(state);
        sprite.Source = FireSprites.CellRect(0);
        sprite.Size = new Vector2(IconSize);
        sprite.Color = Color.White;   // every state is full-brightness art: blue, green, red

        ref var anim = ref icon.Get<SpriteAnimationComponent>();
        // The strips are DIFFERENT LENGTHS (8 blue, 8 green, 5 red), so a clip is only ever valid against
        // its own texture — pairing the blue clip with the red sheet samples three frames off the image.
        anim.Frames = FireSprites.Clip(state);
        anim.DefaultFrameDuration = FireSprites.FrameSeconds;
        anim.Loop = true;
        anim.Playing = true;
        anim.Time = index * SlotPhase;
        anim.FrameIndex = -1;

        _flameShown[index] = slot;
        _flamesWhite.Remove(index);
    }

    private Texture2D Sheet(FireSprites.Flame state) => state switch
    {
        FireSprites.Flame.Carried => _blue,
        FireSprites.Flame.Burning => _green,
        _ => _red,
    };

    /// <summary>The flame row's own rebuild — the generic one is typed on the heart row's state enum.</summary>
    private void EnsureFlameRow(int slots)
    {
        var intact = _flames.Count == slots;
        if (intact)
            foreach (var icon in _flames)
                if (!icon.IsAlive) { intact = false; break; }
        if (intact) return;

        foreach (var icon in _flames)
            if (icon.IsAlive) icon.Dispose();
        _flames.Clear();
        _flameShown.Clear();
        _flamesWhite.Clear();

        for (var i = 0; i < slots; i++)
        {
            var icon = _world.CreateEntity();
            icon.Set(new EntityInfoComponent("LifeHud", $"fire{i}"));
            icon.Set(new TransformComponent(new Vector2(OriginX + i * IconStep, FlameRowY)));
            icon.Set(new SpriteInfoComponent
            {
                Size = new Vector2(IconSize),
                Origin = Vector2.Zero,
                Color = Color.White,
                Target = RenderTargetID.HUD,
                LayerDepth = Depth,
            });
            icon.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.HUD });
            icon.Set(new SpriteAnimationComponent());
            icon.Set<VisibleComponent>();
            _flames.Add(icon);
            _flameShown.Add(FlameSlot.Unset);
        }
    }

    public void Dispose()
    {
        foreach (var icon in _hearts)
            if (icon.IsAlive) icon.Dispose();
        foreach (var icon in _flames)
            if (icon.IsAlive) icon.Dispose();
        _hearts.Clear();
        _flames.Clear();
        _blueWhite?.Dispose();
        _redWhite?.Dispose();
        _greenWhite?.Dispose();
        _heartWhite?.Dispose();
        _players.Dispose();
    }
}
