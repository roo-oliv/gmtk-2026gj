using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Input;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Draw;
using MonoDreams.Renderer;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The pause menu's SHELL: the dimmer, the panel, the tab strip, and the keys that drive them. It
/// owns <see cref="PauseGate.MenuOpen"/> and <see cref="PauseGate.Tab"/>; the pages themselves are
/// owned by whoever owns their data — <c>MapViewSystem</c> draws the map, <c>InventoryMenuSystem</c>
/// the loadout — each showing itself only while its tab is the active one.
///
/// <para><b>Every page has its own key</b> (M/P/Esc map, I inventory, K controls), so the menu is never
/// somewhere you arrive and then navigate. One key does all three jobs by context: open if closed,
/// switch if open on another page, close if already on that page. Esc always closes. Once open, the
/// arrow keys step between tabs and a click selects one. <b>Tab is deliberately NOT bound</b> — it is a
/// browser shortcut that moves focus out of the canvas, so on the web build it would eject the player
/// from the game.</para>
///
/// <para><b>The strip leads with CLOSE, not with a tab.</b> Esc is the fast way out and the button says so,
/// but a menu that can only be dismissed by a key is a trap for anyone playing with the mouse — and the way
/// out belongs at the start of the strip in its own colour, so it is never mistaken for a fourth page.</para>
///
/// <para><b>Runs OUTSIDE the pause gate, because it IS the pause</b> — a gated menu could never
/// reopen the world it stopped. The keys are read through <see cref="GameInputs"/> like any action, so
/// menu input stays in the replayable surface (the 1–9 drop keys in <c>InventoryMenuSystem</c>
/// deliberately do not).</para>
///
/// <para><b>The Controls page lives here</b> rather than in a system of its own: it is static text
/// over no game state, and a system that reads nothing and writes one string is exactly the component
/// sprawl the engine avoids. It is also the ONLY place instructions live now — it replaced the crammed
/// HUD one-liner, which cost a permanent line of screen for something players read once.</para>
/// </summary>
public sealed class MenuOverlaySystem : ISystem<GameState>
{
    // Panel geometry in HUD space (screen-space at the virtual 1280x720 — the HUD target is 1:1 with
    // it). The panel is inset far enough to read as an overlay rather than a screen.
    public const int PanelLeft = 64;
    public const int PanelTop = 44;
    public const int PanelRight = 1216;
    public const int PanelBottom = 676;

    /// <summary>Height of the tab strip along the panel's top edge.</summary>
    private const int TabStripHeight = 44;

    /// <summary>Where a page's own content may start — under the tab strip, inside the padding.</summary>
    public const int BodyTop = PanelTop + TabStripHeight + 18;
    public const int BodyLeft = PanelLeft + 26;
    public const int BodyRight = PanelRight - 26;
    public const int BodyBottom = PanelBottom - 22;

    /// <summary>Wide enough for the longest label at its own scale — "INVENTORY [I]" is 13 monospace
    /// characters, which overflowed a narrower tab and collided with the next one's text.</summary>
    private const int TabWidth = 250;

    /// <summary>Gap between the strip's buttons, and the inset of a button's label from its left edge.</summary>
    private const int TabGap = 6;
    private const int LabelPad = 14;

    /// <summary>Left edge of the strip: the CLOSE button first, then the tabs.</summary>
    private const int StripLeft = PanelLeft + 12;

    /// <summary>The close button says its key as well as its verb, exactly like every tab does — the strip
    /// is the one place the menu's whole keyboard surface is on show.</summary>
    private const string CloseLabel = "CLOSE [ESC]";

    /// <summary>Body text scale shared by the pages, so no page is a different size from its neighbours.
    /// Sized against the panel width — see <see cref="ControlsBody"/>.</summary>
    public const float BodyTextScale = GameplayLayers.MenuTextScale;

    /// <summary>
    /// Draw depths inside the menu. Every one of these must sit ABOVE the whole gameplay HUD, which
    /// tops out at 0.96 (the status line; the life meter, clock, stats and cycle banner are all 0.95) —
    /// at the first attempt the panel sat at 0.91 and the coin counter, the life fires and the countdown
    /// painted straight through it. The dimmer is the floor of the menu's band, so anything of the HUD
    /// still showing beyond the panel is legibly dimmed rather than competing: the countdown in
    /// particular is worth keeping in view, since it is the run.
    /// </summary>
    private const float DimDepth = 0.970f;
    private const float PanelDepth = 0.972f;
    public const float PageDepth = 0.980f;
    private const float TabDepth = 0.992f;
    private const float TabLabelDepth = 0.995f;

    private static readonly (MenuTab Tab, string Label, string Keys)[] Tabs =
    [
        (MenuTab.Map, "MAP", "M"),
        (MenuTab.Inventory, "INVENTORY", "I"),
        (MenuTab.Controls, "CONTROLS", "K"),
    ];

    private readonly GameInputs _inputs;
    private readonly ViewportManager _viewport;
    private readonly PauseGate _pause;
    private readonly List<Rectangle> _tabHitboxes = [];
    private ButtonState _previousMouseButton = ButtonState.Released;
    private readonly Entity _dim;
    private readonly Entity _panel;
    private readonly Entity _controlsText;
    private readonly List<Entity> _controlsPage = [];
    private readonly List<(MenuTab Tab, Entity Quad, Entity Label)> _tabs = [];
    private readonly Entity _close;
    private readonly Entity _closeLabel;
    private readonly Rectangle _closeHitbox;
    private bool _closeHovered;

    public bool IsEnabled { get; set; } = true;

    public MenuOverlaySystem(World world, GameInputs inputs, PauseGate pause, BitmapFont font,
        ViewportManager viewport)
    {
        _inputs = inputs;
        _pause = pause;
        _viewport = viewport;

        // A dimmer over the whole virtual screen, so the frozen world reads as backdrop and the
        // panel's own contrast does not have to fight the terrain behind it.
        _dim = Quad(world, "MenuDim", new Rectangle(0, 0, 1280, 720), Palette.MenuDim, DimDepth);
        _panel = Quad(world, "MenuPanel",
            new Rectangle(PanelLeft, PanelTop, PanelRight - PanelLeft, PanelBottom - PanelTop),
            Palette.MenuPanel, PanelDepth);

        // CLOSE sits at the FAR LEFT, ahead of the tabs: it is the way OUT of the menu, not a fourth place
        // inside it, and the pale red separates it from the strip's blue-grey tabs so the two never read as
        // one row of equivalent choices. Its width is MEASURED rather than picked — the tabs are laid out
        // after it, so a label that outgrew a guessed constant would silently slide under the first tab.
        var closeWidth = (int)MathF.Ceiling(font.MeasureString(CloseLabel).Width * BodyTextScale)
                         + LabelPad * 2;
        _closeHitbox = new Rectangle(StripLeft, PanelTop + 8, closeWidth, TabStripHeight - 8);
        _close = Quad(world, "MenuClose", _closeHitbox, Palette.MenuCloseButton, TabDepth);
        _closeLabel = Text(world, "MenuCloseLabel",
            new Vector2(StripLeft + LabelPad, PanelTop + 20), CloseLabel, Palette.MenuTabLabelActive,
            BodyTextScale, TabLabelDepth, font);

        var tabsLeft = StripLeft + closeWidth + TabGap;
        for (var i = 0; i < Tabs.Length; i++)
        {
            var (tab, label, keys) = Tabs[i];
            var x = tabsLeft + i * (TabWidth + TabGap);
            var bounds = new Rectangle(x, PanelTop + 8, TabWidth, TabStripHeight - 8);
            _tabHitboxes.Add(bounds);   // the same rect the quad draws — a click cannot miss what it sees
            var quad = Quad(world, "MenuTab", bounds, Palette.MenuTabIdle, TabDepth);
            var text = Text(world, "MenuTabLabel", new Vector2(x + LabelPad, PanelTop + 20),
                $"{label} [{keys}]", Palette.MenuTabLabelIdle, BodyTextScale, TabLabelDepth, font);
            _tabs.Add((tab, quad, text));
        }

        // One entity per COLUMN, all sharing the row order of ControlRows — including its blank rows, so
        // the columns stay in step without any of them knowing the others' widths.
        string Column(Func<(string Action, string Keys, string Note), string> pick) =>
            string.Join("\n", Array.ConvertAll(ControlRows, r => pick(r)));

        _controlsText = Text(world, "MenuControls", new Vector2(BodyLeft, BodyTop),
            Column(r => r.Action), Palette.MenuText, BodyTextScale, PageDepth, font);
        _controlsPage.Add(_controlsText);
        _controlsPage.Add(Text(world, "MenuControlsKeys", new Vector2(BodyLeft + KeysColumnX, BodyTop),
            Column(r => r.Keys), Palette.MenuTabLabelActive, BodyTextScale, PageDepth, font));
        _controlsPage.Add(Text(world, "MenuControlsNotes", new Vector2(BodyLeft + NoteColumnX, BodyTop),
            Column(r => r.Note), Palette.HintText, BodyTextScale, PageDepth, font));

        // The premise, wrapped to the width the TABLE occupies rather than to the panel's: the page then
        // reads as one column of text instead of a narrow list with a full-width paragraph slung under it,
        // and 1100px lines of 16px type are a scan rather than a read. Measured, never counted — the face
        // is proportional (see ControlRows), which is exactly why Lore.Wrap takes a measuring function.
        var paragraphWidth = 0f;
        foreach (var (action, keys, note) in ControlRows)
        {
            paragraphWidth = MathF.Max(paragraphWidth, Measure(action));
            paragraphWidth = MathF.Max(paragraphWidth, KeysColumnX + Measure(keys));
            paragraphWidth = MathF.Max(paragraphWidth, NoteColumnX + Measure(note));
        }
        paragraphWidth = MathF.Min(paragraphWidth, BodyRight - BodyLeft);

        _controlsPage.Add(Text(world, "MenuControlsFooter",
            new Vector2(BodyLeft, BodyTop + FooterOffsetY(font)),
            string.Join("\n", Lore.Wrap(Lore.CountdownSpell, Measure, paragraphWidth)),
            Palette.MenuText, BodyTextScale, PageDepth, font));

        float Measure(string text) => font.MeasureString(text).Width * BodyTextScale;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        TickCeremony(state);
        HandleKeys();

        // Hiding is a colour, not a component churn: the entities live for the whole run and go
        // transparent when closed. Adding/removing DrawComponents every keypress would thrash the
        // draw set for no benefit.
        var open = _pause.MenuOpen;
        Tint(_dim, open ? Palette.MenuDim : Color.Transparent);
        Tint(_panel, open ? Palette.MenuPanel : Color.Transparent);

        Tint(_close, open
            ? (_closeHovered ? Palette.MenuCloseButtonHover : Palette.MenuCloseButton)
            : Color.Transparent);
        ref var closeText = ref _closeLabel.Get<DynamicTextComponent>();
        closeText.Color = open ? Palette.MenuTabLabelActive : Color.Transparent;

        foreach (var (tab, quad, label) in _tabs)
        {
            var active = open && tab == _pause.Tab;
            Tint(quad, open ? (active ? Palette.MenuTabActive : Palette.MenuTabIdle) : Color.Transparent);
            ref var text = ref label.Get<DynamicTextComponent>();
            text.Color = open
                ? (active ? Palette.MenuTabLabelActive : Palette.MenuTabLabelIdle)
                : Color.Transparent;
        }

        // The Controls page is four entities (three columns + the footer); each keeps its OWN colour so
        // the keys stay highlighted and the notes stay dim, which means the shown state has to restore a
        // remembered colour rather than a single shared one.
        var showControls = open && _pause.Tab == MenuTab.Controls;
        for (var i = 0; i < _controlsPage.Count; i++)
        {
            ref var text = ref _controlsPage[i].Get<DynamicTextComponent>();
            text.Color = showControls ? ControlsPageColors[i] : Color.Transparent;
        }
    }

    /// <summary>Per-entity colours for the Controls page, in the order they were created: action names
    /// bright, keys brighter, the notes column dim. The premise paragraph is body-bright rather than a hint
    /// — six lines of dim grey is a paragraph nobody reads, and it is the one thing on the page a first-time
    /// player has not already worked out.</summary>
    private static readonly Color[] ControlsPageColors =
        [Palette.MenuText, Palette.MenuTabLabelActive, Palette.HintText, Palette.MenuText];

    /// <summary>
    /// Runs down a chest's unlock ceremony and then hands over to the menu. This system owns it because it
    /// is the only one that both writes <see cref="PauseGate"/> and runs outside the gate the ceremony
    /// creates — a gated ticker could never end the freeze it is counting.
    /// </summary>
    private void TickCeremony(GameState state)
    {
        if (_pause.CeremonySeconds <= 0f) return;
        _pause.CeremonySeconds -= state.Time;
        if (_pause.CeremonySeconds > 0f) return;

        _pause.CeremonySeconds = 0f;
        if (!_pause.OpenMenuAfterCeremony) return;
        _pause.OpenMenuAfterCeremony = false;
        _pause.MenuOpen = true;
        Logger.Info($"Menu opened on {_pause.Tab} after the chest unlock — time stays frozen.");
    }

    /// <summary>Open / switch / close. Esc is checked FIRST so it closes rather than re-opening the
    /// map it is also bound to. Arrow-key stepping and tab clicks only apply while the menu is already
    /// open — neither should be able to open it, since both are things the player does to a menu they
    /// are already looking at.</summary>
    private void HandleKeys()
    {
        if (_pause.MenuOpen && _inputs.MenuClose.JustPressed())
        {
            Close();
            return;
        }

        if (_inputs.MenuMap.JustPressed()) Toggle(MenuTab.Map);
        else if (_inputs.Inventory.JustPressed()) Toggle(MenuTab.Inventory);
        else if (_inputs.MenuControls.JustPressed()) Toggle(MenuTab.Controls);

        if (!_pause.MenuOpen)
        {
            _previousMouseButton = Mouse.GetState().LeftButton;
            _closeHovered = false;   // or the button comes back lit the next time the menu opens
            return;
        }

        if (_inputs.MenuNext.JustPressed()) Step(1);
        else if (_inputs.MenuPrev.JustPressed()) Step(-1);

        HandleMouse();
    }

    /// <summary>Steps to the next/previous tab, CLAMPED rather than wrapped: with three tabs on a strip,
    /// wrapping from Controls back to Map jumps the highlight the full width of the panel, which reads as
    /// a glitch rather than as navigation.</summary>
    private void Step(int direction)
    {
        var index = Array.FindIndex(Tabs, t => t.Tab == _pause.Tab);
        var next = Math.Clamp(index + direction, 0, Tabs.Length - 1);
        if (next != index) _pause.Tab = Tabs[next].Tab;
    }

    /// <summary>
    /// The strip's pointer: hover on CLOSE, and a click to close or to select a tab. The mouse is read
    /// DIRECTLY here rather than through the cursor module: gameplay has no cursor pipeline (only the editor
    /// overlay provides one), and menu-only input is deliberately outside the replayable action surface,
    /// exactly like the 1–9 drop keys.
    ///
    /// <para>Raw mouse coordinates are LOGICAL window points while the viewport works in device pixels,
    /// so they are scaled by <c>DevicePixelRatio</c> first — the same correction
    /// <c>CursorInputSystem</c> applies. Without it every click lands at half position on a Retina
    /// display.</para>
    ///
    /// <para>Clicking CLOSE goes through the same <see cref="Close"/> as Escape, so the button cannot drift
    /// from the key it advertises. It does not fight the shell's Esc handling either — that runs first, off
    /// the keyboard, and by the time this sees the click the menu is either open (so the button is there to
    /// be hit) or already shut (so this is never reached).</para>
    /// </summary>
    private void HandleMouse()
    {
        var mouse = Mouse.GetState();
        var clicked = mouse.LeftButton == ButtonState.Pressed && _previousMouseButton == ButtonState.Released;
        _previousMouseButton = mouse.LeftButton;

        var screen = new Vector2(mouse.X, mouse.Y) * _viewport.DevicePixelRatio;
        if (_viewport.ScaleMouseToVirtualCoordinates(screen) is not { } hud) { _closeHovered = false; return; }

        var point = new Point((int)hud.X, (int)hud.Y);
        _closeHovered = _closeHitbox.Contains(point);
        if (!clicked) return;

        if (_closeHovered) { Close(); return; }

        for (var i = 0; i < _tabHitboxes.Count; i++)
        {
            if (!_tabHitboxes[i].Contains(point)) continue;
            _pause.Tab = Tabs[i].Tab;
            return;
        }
    }

    private void Toggle(MenuTab tab)
    {
        // A keypress mid-ceremony is the player taking over: drop the pending hand-off so the menu does
        // not reopen itself a moment after they closed it.
        _pause.CeremonySeconds = 0f;
        _pause.OpenMenuAfterCeremony = false;

        if (_pause.MenuOpen && _pause.Tab == tab) { Close(); return; }
        _pause.Tab = tab;
        if (_pause.MenuOpen) return;
        _pause.MenuOpen = true;
        Logger.Info($"Menu opened on {tab} — time frozen.");
    }

    private void Close()
    {
        _pause.MenuOpen = false;
        Logger.Info("Menu closed — time resumes.");
    }

    /// <summary>
    /// The control list as a TABLE, not as pre-spaced lines.
    ///
    /// <para>This used to be one string with columns lined up by runs of spaces, which works only in a
    /// monospace font — and the game font (PixelOperator8) is proportional, with advances from 4px to
    /// 9px. Space-aligned columns under a proportional face ragged out immediately. Drawing each column
    /// as its own text entity at a fixed x makes the alignment STRUCTURAL: it holds for any font, at any
    /// scale, and nobody has to count spaces when editing a row again.</para>
    /// </summary>
    private static readonly (string Action, string Keys, string Note)[] ControlRows =
    [
        ("MOVE", "A / D", "OR LEFT / RIGHT"),
        ("AIM THE SLASH", "W / S", "OR UP / DOWN"),
        ("JUMP", "SPACE", "HOLD IT FOR HEIGHT"),
        ("ATTACK", "J", "OR LEFT CLICK"),
        ("OPEN A CHEST", "E", "STAND ON IT"),
        ("HEAL A HEART", "HOLD H / Z", "BURNS 4 FLAMES"),
        ("", "", ""),
        ("MAP", "M / P / ESC", ""),
        ("INVENTORY", "I", "1-9 DROPS AN ITEM"),
        ("CONTROLS", "K", ""),
        ("CLOSE THE MENU", "ESC", ""),
        ("SWITCH TABS", "< >", "OR CLICK A TAB"),
        ("", "", ""),
        ("RESTART THE RUN", "R", "ASKS FIRST"),
        ("PAUSE THE CLOCK", "T", "DEBUG"),
    ];

    /// <summary>Column offsets from <see cref="BodyLeft"/>, sized off the longest entry in each column
    /// at <see cref="BodyTextScale"/>.</summary>
    private const int KeysColumnX = 250;
    private const int NoteColumnX = 440;

    /// <summary>Leading multiplier shared by every menu text entity — the number <see cref="Text"/> sets and
    /// the one the paragraph's offset has to do its arithmetic in, so it lives in ONE place.</summary>
    private const float BodyLineSpacing = 1.3f;

    /// <summary>
    /// Where the paragraph starts, DERIVED from the table instead of guessed.
    ///
    /// <para>This used to be a hard-coded 300 whose comment said "13 rows" — and the table has since grown
    /// to 15. The engine advances a line by <c>Font.LineHeight * Scale * LineSpacing</c>
    /// (<c>MasterRenderSystem</c>'s text path), i.e. 8 * 2 * 1.3 = 20.8px here, so 15 rows are 312px tall and
    /// the paragraph was landing 12px INSIDE the last one. Nothing was centred; the constant had simply gone
    /// stale, and it would go stale again the next time somebody adds a control. Computing it from
    /// <see cref="ControlRows"/> makes adding a row free, and the gap is expressed as blank LINES so it
    /// stays proportional to the type rather than to a pixel count.</para>
    /// </summary>
    private static int FooterOffsetY(BitmapFont font)
    {
        var lineAdvance = font.LineHeight * BodyTextScale * BodyLineSpacing;
        return (int)MathF.Ceiling((ControlRows.Length + 1.5f) * lineAdvance);
    }

    /// <summary>
    /// A flat coloured rectangle on the HUD, with its geometry baked at ABSOLUTE HUD coordinates.
    ///
    /// <para>No <c>TransformComponent</c> and no <c>VisibleComponent</c>, deliberately — this repo's
    /// "chrome rule" for overlay meshes. Either component pulls the entity into <c>MeshPrepSystem</c>'s
    /// query, which overwrites <c>WorldMatrix</c> and would transform already-absolute vertices a second
    /// time. (This screen does not register MeshPrepSystem today, so the rule is insurance rather than a
    /// live constraint — but it is what every other overlay mesh here does, and the failure it prevents
    /// is silent geometry drift.) A mesh needs neither component to render: <c>MasterRenderSystem</c>
    /// only consults <c>Visible</c> for the Main target, and its mesh path reads nothing but the
    /// <c>DrawComponent</c>.</para>
    /// </summary>
    private static Entity Quad(World world, string name, Rectangle bounds, Color color, float depth)
    {
        var entity = world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        var draw = new DrawComponent { Target = RenderTargetID.HUD, LayerDepth = depth };
        draw.SetMeshData(new FilledRectangleMeshGenerator(bounds, color));
        entity.Set(draw);
        return entity;
    }

    private static Entity Text(World world, string name, Vector2 position, string content, Color color,
        float scale, float depth, BitmapFont font)
    {
        var entity = world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        entity.Set(new TransformComponent(position));
        entity.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = depth,
            TextContent = content,
            Font = font,
            Color = color,
            Scale = scale,
            LineSpacing = BodyLineSpacing,
            IsRevealed = true,
            VisibleCharacterCount = int.MaxValue,
        });
        entity.Set<VisibleComponent>();
        return entity;
    }

    /// <summary>Recolours a mesh quad in place. The vertices carry the colour (a plain mesh is
    /// vertex-coloured — see <c>MasterRenderSystem.DrawSingleMesh</c>), so a tint is a rewrite of the
    /// four vertex colours rather than a material change.</summary>
    private static void Tint(Entity entity, Color color)
    {
        ref var draw = ref entity.Get<DrawComponent>();
        var vertices = draw.Vertices;
        if (vertices == null) return;
        for (var i = 0; i < vertices.Length; i++) vertices[i].Color = color;
    }

    public void Dispose() => GC.SuppressFinalize(this);
}
