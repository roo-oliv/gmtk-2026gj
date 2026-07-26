using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Renderer;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The menu's INVENTORY page: a Risk of Rain 2-style GRID of what you are carrying, the stat block those
/// items derive, a hover tooltip, and a discard confirmation.
///
/// <para><b>Stacked, not listed.</b> Copies of an item share one slot with a count, because the whole point
/// of the item model is that copies compound — a list of nine "Crowbar Shard" lines says nothing that
/// "x9" does not, and it stops being readable at exactly the moment a build gets interesting.</para>
///
/// <para><b>All geometry is ONE mesh.</b> Slots, icons and panels are quads appended into a single vertex
/// array, so a full grid with an open tooltip costs one draw rather than a hundred sprites. Text cannot join
/// it (different pass), so labels are POOLED entities that get repositioned and re-coloured rather than
/// created and destroyed — the menu opens and closes constantly.</para>
///
/// <para><b>Meshes here follow the chrome rule</b> (see <c>MenuOverlaySystem</c>): baked at absolute HUD
/// pixels with no <c>TransformComponent</c> and no <c>VisibleComponent</c>, because either one pulls the
/// entity into <c>MeshPrepSystem</c> and transforms geometry that is already in final coordinates.</para>
///
/// <para><b>Escape is NOT the prompt's cancel.</b> The shell owns Esc and runs BEFORE this page, so it would
/// close the whole menu before this system ever saw the key. Cancel is a button, and a click anywhere off the
/// prompt also cancels — which is what a mouse-driven panel wants anyway.</para>
///
/// <para>Runs OUTSIDE the pause gate: the page has to keep drawing during the freeze it lives inside.</para>
/// </summary>
public sealed class InventoryMenuSystem : ISystem<GameState>
{
    // ---------------------------------------------------------------------------------- grid layout
    private const int SlotSize = 56;
    private const int SlotGap = 8;
    private const int IconInset = 6;

    /// <summary>Where the grid starts — under the three summary lines.</summary>
    private const int GridTop = MenuOverlaySystem.BodyTop + 78;

    private const float MeshDepth = MenuOverlaySystem.PageDepth;
    private const float OverlayMeshDepth = MenuOverlaySystem.PageDepth + 0.004f;
    private const float OverlayTextDepth = MenuOverlaySystem.PageDepth + 0.006f;

    private const int TipPad = 10;
    private const int TipLine = 20;

    private const int MaxStackLabels = 32;
    private const int MaxTipLines = 5;

    private readonly World _world;
    private readonly EntitySet _players;
    private readonly PauseGate _pause;
    private readonly PlayerTuning _t;
    private readonly StatusLine _status;
    private readonly ViewportManager _viewport;
    private readonly BitmapFont _font;

    private readonly Entity _grid;        // slots + icons
    private readonly Entity _overlay;     // tooltip / prompt panels
    private readonly Entity _summary;
    private readonly Entity _empty;
    private readonly List<Entity> _stackLabels = [];
    private readonly List<Entity> _tipLines = [];
    private readonly Entity _promptTitle;
    private readonly Entity _promptDiscard;
    private readonly Entity _promptCancel;

    /// <summary>One entry per DISTINCT item, in the order first collected.</summary>
    private readonly List<(ItemDef Item, int Count, Rectangle Slot)> _slots = [];

    private int _hovered = -1;
    private int _confirming = -1;         // slot awaiting a discard decision, or -1

    /// <summary>
    /// Name of the item that JUST arrived, or null. Its slot blinks and its tooltip is open before the player
    /// has pointed at anything — the panel came up unbidden, so it owes her an answer to "what did I get?".
    ///
    /// <para>Held by NAME rather than by slot index because duplicates stack: a second copy of something lands
    /// in the slot that already exists, wherever the re-layout puts it, and an index would drift the moment
    /// anything else changed the grid.</para>
    ///
    /// <para>Cleared as soon as she hovers a DIFFERENT slot — that is her asking a question of her own, and two
    /// tooltips fighting over the same corner is worse than either.</para>
    /// </summary>
    private string? _fresh;

    /// <summary>Blink period for the fresh slot. Off the flame row's 0.15s on purpose: this one is an
    /// invitation to look, not a refusal, so it breathes rather than flickers.</summary>
    private const float FreshBlinkPeriod = 0.32f;
    private bool _freshLit;
    private readonly IDisposable _granted;
    private Rectangle _discardButton;
    private Rectangle _cancelButton;
    private ButtonState _previousMouseButton = ButtonState.Released;

    public bool IsEnabled { get; set; } = true;

    public InventoryMenuSystem(World world, PauseGate pause, PlayerTuning tuning,
        StatusLine status, BitmapFont font, ViewportManager viewport)
    {
        _world = world;
        _pause = pause;
        _t = tuning;
        _status = status;
        _font = font;
        _viewport = viewport;
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .AsSet();

        _grid = Mesh("InventoryGrid", MeshDepth);
        _overlay = Mesh("InventoryOverlay", OverlayMeshDepth);

        _summary = Text("InventorySummary", MenuOverlaySystem.PageDepth);
        _empty = Text("InventoryEmpty", MenuOverlaySystem.PageDepth);
        for (var i = 0; i < MaxStackLabels; i++)
            _stackLabels.Add(Text($"InventoryStack{i}", MenuOverlaySystem.PageDepth + 0.002f));
        for (var i = 0; i < MaxTipLines; i++)
            _tipLines.Add(Text($"InventoryTip{i}", OverlayTextDepth));
        _promptTitle = Text("InventoryPromptTitle", OverlayTextDepth);
        _promptDiscard = Text("InventoryPromptDiscard", OverlayTextDepth);
        _promptCancel = Text("InventoryPromptCancel", OverlayTextDepth);

        _granted = world.Subscribe<Message.ItemGranted>((in Message.ItemGranted granted) =>
            _fresh = granted.Item.Name);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        if (!_pause.MenuOpen || _pause.Tab != MenuTab.Inventory)
        {
            HideAll();
            _confirming = -1;
            _hovered = -1;
            // The highlight belongs to the opening it was granted in, so it is dropped when she is back in the
            // game — NOT merely when this page is not showing. A chest grant arrives during the unlock
            // CEREMONY, which is frozen with no panel up: clearing on "not open" threw the highlight away in
            // the very gap it was waiting out, every single time.
            if (!_pause.Frozen) _fresh = null;
            _previousMouseButton = Mouse.GetState().LeftButton;
            return;
        }

        foreach (var player in _players.GetEntities())
        {
            var loadout = player.Get<PlayerLoadoutComponent>();
            var health = player.Get<HealthComponent>();

            _freshLit = MathF.Sin(state.TotalTime / FreshBlinkPeriod * MathF.Tau) > 0f;

            Layout(loadout);
            var mouse = ReadMouse(out var clicked);
            if (_confirming >= 0) HandlePrompt(player, loadout, mouse, clicked, state);
            else HandleGrid(mouse, clicked);
            Layout(loadout);   // a discard changed the grid; re-lay before drawing it

            BuildGridMesh();
            BuildSummary(loadout, health);
            BuildOverlay();
            return;
        }

        HideAll();   // no player (between runs)
    }

    // ------------------------------------------------------------------------------------- input

    private Point ReadMouse(out bool clicked)
    {
        var mouse = Mouse.GetState();
        clicked = mouse.LeftButton == ButtonState.Pressed && _previousMouseButton == ButtonState.Released;
        _previousMouseButton = mouse.LeftButton;

        // The same conversion the shell's tab clicks use: raw position scaled by the device pixel ratio,
        // then through the viewport into virtual HUD coordinates.
        var screen = new Vector2(mouse.X, mouse.Y) * _viewport.DevicePixelRatio;
        return _viewport.ScaleMouseToVirtualCoordinates(screen) is { } hud
            ? new Point((int)hud.X, (int)hud.Y)
            : new Point(int.MinValue, int.MinValue);
    }

    private void HandleGrid(Point mouse, bool clicked)
    {
        _hovered = -1;
        for (var i = 0; i < _slots.Count; i++)
            if (_slots[i].Slot.Contains(mouse)) { _hovered = i; break; }

        // Pointing at anything ELSE retires the forced tooltip: she has asked her own question now. Pointing
        // at the fresh slot itself does not, so the highlight does not blink out from under the cursor.
        if (_hovered >= 0 && _slots[_hovered].Item.Name != _fresh) _fresh = null;

        if (clicked && _hovered >= 0) _confirming = _hovered;
    }

    /// <summary>Index of the just-granted item's slot, or -1 — resolved by NAME every frame, so a re-layout
    /// cannot point the highlight at the wrong thing.</summary>
    private int FreshSlot()
    {
        if (_fresh == null) return -1;
        for (var i = 0; i < _slots.Count; i++)
            if (_slots[i].Item.Name == _fresh) return i;
        return -1;   // discarded the very thing that just arrived; nothing to point at
    }

    private void HandlePrompt(Entity player, PlayerLoadoutComponent loadout, Point mouse, bool clicked,
        GameState state)
    {
        _hovered = -1;
        if (_confirming >= _slots.Count) { _confirming = -1; return; }   // the grid shrank under us
        if (!clicked) return;

        if (_discardButton.Contains(mouse))
            Discard(player, loadout, _slots[_confirming].Item, state);

        // CANCEL, or a click anywhere off the prompt: both dismiss. A modal you cannot click out of is a
        // trap when Esc belongs to the shell.
        _confirming = -1;
    }

    private void Discard(Entity player, PlayerLoadoutComponent loadout, ItemDef item, GameState state)
    {
        // ONE copy, not the stack: the slot is a presentation of duplicates, and throwing away all nine of
        // something because you clicked once would be unrecoverable.
        for (var i = 0; i < loadout.Carried.Count; i++)
        {
            if (loadout.Carried[i].Name != item.Name) continue;
            loadout.Carried.RemoveAt(i);
            break;
        }
        loadout.Recompute();
        SpawnDroppedItem(player, item, state);
        _status.Show($"DISCARDED {item.Name}");
        Logger.Info($"Discarded {item.Name} [{item.Rank}] — {loadout.Carried.Count} item(s) left.");
    }

    // ------------------------------------------------------------------------------------ layout

    /// <summary>Groups duplicates and gives each distinct item a slot rectangle.</summary>
    private void Layout(PlayerLoadoutComponent loadout)
    {
        _slots.Clear();
        var counts = new Dictionary<string, int>();
        var order = new List<ItemDef>();
        foreach (var item in loadout.Carried)
        {
            if (counts.TryGetValue(item.Name, out var n)) counts[item.Name] = n + 1;
            else { counts[item.Name] = 1; order.Add(item); }
        }

        var width = MenuOverlaySystem.BodyRight - MenuOverlaySystem.BodyLeft;
        var columns = Math.Max(1, (width + SlotGap) / (SlotSize + SlotGap));
        for (var i = 0; i < order.Count; i++)
        {
            var rect = new Rectangle(
                MenuOverlaySystem.BodyLeft + i % columns * (SlotSize + SlotGap),
                GridTop + i / columns * (SlotSize + SlotGap),
                SlotSize, SlotSize);
            // Anything that would fall out of the panel is not laid out at all; the summary says how many.
            if (rect.Bottom > MenuOverlaySystem.BodyBottom) break;
            _slots.Add((order[i], counts[order[i].Name], rect));
        }
    }

    // ------------------------------------------------------------------------------------ drawing

    private void BuildGridMesh()
    {
        var vertices = new List<VertexPositionColor>();
        var indices = new List<int>();

        var fresh = FreshSlot();
        for (var i = 0; i < _slots.Count; i++)
        {
            var (item, count, rect) = _slots[i];
            var hovered = i == _hovered || i == _confirming;
            // The just-granted slot blinks between its resting look and the hovered one, so "new" is the
            // same visual language as "you are pointing at this" rather than a third thing to learn.
            var blinking = i == fresh && _freshLit;

            // A border quad with a darker well inside it, brightened while hovered.
            ItemIcons.Quad(vertices, indices, rect,
                hovered || blinking ? Palette.MenuTabActive : Palette.MenuTabIdle);
            ItemIcons.Quad(vertices, indices,
                new Rectangle(rect.X + 2, rect.Y + 2, rect.Width - 4, rect.Height - 4),
                hovered || blinking ? Palette.InventorySlotHover : Palette.InventorySlot);

            ItemIcons.Append(vertices, indices,
                new Rectangle(rect.X + IconInset, rect.Y + IconInset,
                    rect.Width - IconInset * 2, rect.Height - IconInset * 2),
                item);

            if (i >= MaxStackLabels) continue;
            var label = _stackLabels[i];
            if (count > 1)
            {
                var caption = $"x{count}";
                var size = _font.MeasureString(caption);
                Place(label, new Vector2(
                        rect.Right - size.Width * MenuOverlaySystem.BodyTextScale - 4,
                        rect.Bottom - size.Height * MenuOverlaySystem.BodyTextScale - 2),
                    caption, Palette.MenuTabLabelActive);
            }
            else Hide(label);
        }
        for (var i = _slots.Count; i < MaxStackLabels; i++) Hide(_stackLabels[i]);

        Show(_grid, vertices, indices);
    }

    private void BuildSummary(PlayerLoadoutComponent loadout, HealthComponent health)
    {
        var hidden = loadout.Carried.Count - CountShown();
        var line1 = $"HEARTS {health.Current:0}/{health.Max:0}   FLAMES {loadout.Flames}/{loadout.FlameCapacity}"
                    + $"   COINS {loadout.Coins}";
        var line2 = $"DMG x{loadout.DamageMultiplier:0.00}   ATK x{loadout.AttackSpeedMultiplier:0.00}   "
                    + $"CRIT {loadout.CritChance * 100:0}%/x{loadout.CritDamage:0.0}   "
                    + $"RUN x{loadout.MoveSpeedMultiplier:0.00}   HEAL x{loadout.HealSpeedMultiplier:0.00}   "
                    + $"COIN x{loadout.CoinMultiplier:0.00}";
        // The EMPTY case is not a third summary line. A line of small text hanging at the left of a page that
        // is otherwise blank reads as a caption for nothing; the message belongs in the hole it is explaining,
        // which is the grid's own space. So the summary keeps its two stat lines either way and the empty
        // state is its own centred label, hidden the moment there is a grid to look at instead.
        var carrying = loadout.Carried.Count > 0;
        var line3 = carrying
            ? $"{loadout.Carried.Count} ITEM(S) — HOVER FOR DETAIL, CLICK TO DISCARD"
              + (hidden > 0 ? $"   ({hidden} MORE NOT SHOWN)" : "")
            : "";
        Place(_summary, new Vector2(MenuOverlaySystem.BodyLeft, MenuOverlaySystem.BodyTop),
            $"{line1}\n{line2}\n{line3}", Palette.MenuText);

        if (carrying) Hide(_empty);
        else Centre(_empty, GridArea, EmptyMessage, Palette.MenuText);
    }

    /// <summary>What the player is told when she is carrying nothing — the only line on the page in that
    /// state, so it says what to do about it rather than only what is true.</summary>
    private const string EmptyMessage = "CARRYING NOTHING :( OPEN A CHEST!";

    /// <summary>The block the grid would fill. Centring the empty message in THIS rather than in the whole
    /// panel puts it where the missing items would be, under the stat lines instead of over them.</summary>
    private static Rectangle GridArea => new(
        MenuOverlaySystem.BodyLeft, GridTop,
        MenuOverlaySystem.BodyRight - MenuOverlaySystem.BodyLeft,
        MenuOverlaySystem.BodyBottom - GridTop);

    private int CountShown()
    {
        var n = 0;
        foreach (var slot in _slots) n += slot.Count;
        return n;
    }

    /// <summary>The tooltip, or the discard prompt — never both: the prompt supersedes the hover.</summary>
    private void BuildOverlay()
    {
        var vertices = new List<VertexPositionColor>();
        var indices = new List<int>();
        foreach (var line in _tipLines) Hide(line);
        Hide(_promptTitle); Hide(_promptDiscard); Hide(_promptCancel);

        // The forced tooltip is the FALLBACK, never the override: a hovered slot always wins, which is what
        // makes pointing somewhere else feel like it worked.
        var tip = _hovered >= 0 && _hovered < _slots.Count ? _hovered : FreshSlot();
        if (_confirming >= 0 && _confirming < _slots.Count) BuildPrompt(vertices, indices);
        else if (tip >= 0 && tip < _slots.Count) BuildTooltip(vertices, indices, tip);

        Show(_overlay, vertices, indices);
    }

    private void BuildTooltip(List<VertexPositionColor> vertices, List<int> indices, int index)
    {
        var (item, count, slot) = _slots[index];
        var lines = new List<(string Text, Color Colour)>
        {
            (item.Name, Palette.MenuTabLabelActive),
            // The rank gets its OWN line, in its own colour: it is the first thing you want to know about an
            // item and the last thing that should be competing with its name for the same row.
            (Items.RankName(item.Rank), Items.RankColor(item.Rank)),
            (Items.Describe(item), Palette.MenuText),
            (Items.StackNote(item.Stat), Palette.HintText),
        };
        if (count > 1) lines.Add(($"x{count} CARRIED — TOTAL {Total(item, count)}", Palette.MenuText));

        var widest = 0f;
        foreach (var (text, _) in lines)
            widest = MathF.Max(widest, _font.MeasureString(text).Width * MenuOverlaySystem.BodyTextScale);

        var box = new Rectangle(0, 0, (int)widest + TipPad * 2, lines.Count * TipLine + TipPad * 2);
        // Hangs off the slot's right, then is pushed back inside the panel if it would overflow — a tooltip
        // that leaves the panel reads as a rendering bug rather than as a tooltip.
        box.X = Math.Min(slot.Right + 6, MenuOverlaySystem.BodyRight - box.Width);
        box.Y = Math.Max(MenuOverlaySystem.BodyTop, slot.Top - 4);
        if (box.Bottom > MenuOverlaySystem.BodyBottom) box.Y = MenuOverlaySystem.BodyBottom - box.Height;

        // A plain black rectangle, with a one-pixel rim so it separates from the panel behind it.
        ItemIcons.Quad(vertices, indices, box, Palette.MenuTabIdle);
        ItemIcons.Quad(vertices, indices,
            new Rectangle(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2), Palette.TooltipFill);

        for (var i = 0; i < lines.Count && i < MaxTipLines; i++)
            Place(_tipLines[i], new Vector2(box.X + TipPad, box.Y + TipPad + i * TipLine),
                lines[i].Text, lines[i].Colour);
    }

    /// <summary>What the whole stack is worth, phrased the way the stat block phrases it.</summary>
    private static string Total(ItemDef item, int count)
    {
        if (!Items.IsMultiplicative(item.Stat))
            return item.Stat == ItemStat.CritChance
                ? $"+{MathF.Min(1f, item.Magnitude * count) * 100:0}%"
                : $"+{item.Magnitude * count:0}";
        return $"x{MathF.Pow(1f + item.Magnitude, count):0.00}";
    }

    private void BuildPrompt(List<VertexPositionColor> vertices, List<int> indices)
    {
        var item = _slots[_confirming].Item;

        const int width = 440;
        const int height = 116;
        var box = new Rectangle(
            (MenuOverlaySystem.BodyLeft + MenuOverlaySystem.BodyRight - width) / 2,
            (MenuOverlaySystem.BodyTop + MenuOverlaySystem.BodyBottom - height) / 2,
            width, height);

        ItemIcons.Quad(vertices, indices, box, Palette.MenuTabActive);
        ItemIcons.Quad(vertices, indices,
            new Rectangle(box.X + 2, box.Y + 2, box.Width - 4, box.Height - 4), Palette.TooltipFill);

        _discardButton = new Rectangle(box.X + 24, box.Bottom - 46, 180, 32);
        _cancelButton = new Rectangle(box.Right - 204, box.Bottom - 46, 180, 32);
        ItemIcons.Quad(vertices, indices, _discardButton, Palette.InventoryDiscard);
        ItemIcons.Quad(vertices, indices, _cancelButton, Palette.MenuTabIdle);

        Place(_promptTitle, new Vector2(box.X + 24, box.Y + 20), $"DISCARD {item.Name}?", Palette.MenuText);
        Centre(_promptDiscard, _discardButton, "DISCARD", Palette.MenuTabLabelActive);
        Centre(_promptCancel, _cancelButton, "CANCEL", Palette.MenuTabLabelActive);
    }

    // ------------------------------------------------------------------------------------ plumbing

    private void SpawnDroppedItem(Entity player, ItemDef item, GameState state)
    {
        var pos = player.Get<TransformComponent>().Position;
        var drop = _world.CreateEntity();
        drop.Set(new EntityInfoComponent("DroppedItem", item.Name));
        drop.Set(new TransformComponent(pos + new Vector2(0, 6)));
        drop.Set(new SpriteInfoComponent
        {
            SpriteSheet = player.Get<SpriteInfoComponent>().SpriteSheet, // the shared white pixel
            Source = new Rectangle(0, 0, 1, 1),
            Size = new Vector2(16, 16),
            Origin = new Vector2(0.5f, 0.5f),
            Color = Items.RankColor(item.Rank),
            Target = RenderTargetID.Main,
            LayerDepth = 0.55f,
        });
        drop.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        drop.Set(new DroppedItemComponent(item, state.TotalTime + _t.ItemDropPickupDelay));
    }

    private Entity Mesh(string name, float depth)
    {
        var entity = _world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        entity.Set(new DrawComponent
        {
            Type = DrawElementType.Mesh,
            Target = RenderTargetID.HUD,
            LayerDepth = depth,
            PrimitiveType = PrimitiveType.TriangleList,
        });
        return entity;
    }

    private Entity Text(string name, float depth)
    {
        var entity = _world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        entity.Set(new TransformComponent(Vector2.Zero));
        entity.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = depth,
            TextContent = "",
            Font = _font,
            Color = Color.Transparent,
            Scale = MenuOverlaySystem.BodyTextScale,
            LineSpacing = 1.25f,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        entity.Set<VisibleComponent>();
        return entity;
    }

    private static void Place(Entity entity, Vector2 position, string content, Color colour)
    {
        ref var transform = ref entity.Get<TransformComponent>();
        transform.Position = position;
        ref var text = ref entity.Get<DynamicTextComponent>();
        text.TextContent = content;
        text.Color = colour;
    }

    private void Centre(Entity entity, Rectangle box, string content, Color colour)
    {
        var size = _font.MeasureString(content);
        Place(entity, new Vector2(
            box.Center.X - size.Width * MenuOverlaySystem.BodyTextScale / 2f,
            box.Center.Y - size.Height * MenuOverlaySystem.BodyTextScale / 2f), content, colour);
    }

    private static void Hide(Entity entity)
    {
        ref var text = ref entity.Get<DynamicTextComponent>();
        text.Color = Color.Transparent;
    }

    private static void Show(Entity entity, List<VertexPositionColor> vertices, List<int> indices)
    {
        ref var draw = ref entity.Get<DrawComponent>();
        if (vertices.Count == 0) { draw.Vertices = null; draw.Indices = null; return; }
        draw.Vertices = vertices.ToArray();
        draw.Indices = indices.ToArray();
    }

    private void HideAll()
    {
        ref var grid = ref _grid.Get<DrawComponent>();
        grid.Vertices = null; grid.Indices = null;
        ref var overlay = ref _overlay.Get<DrawComponent>();
        overlay.Vertices = null; overlay.Indices = null;
        Hide(_summary);
        Hide(_empty);
        foreach (var label in _stackLabels) Hide(label);
        foreach (var line in _tipLines) Hide(line);
        Hide(_promptTitle); Hide(_promptDiscard); Hide(_promptCancel);
    }

    public void Dispose()
    {
        _granted.Dispose();
        _players.Dispose();
    }
}
