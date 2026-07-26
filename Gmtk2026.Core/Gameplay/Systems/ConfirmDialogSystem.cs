using System;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Input;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Renderer;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// "Are you sure?" for RESTARTING THE RUN — the one action in the game that throws away everything you have
/// without asking.
///
/// <para><b>Why R needed a gate at all.</b> It sat one key away from the movement fingers and destroyed a run
/// instantly. Every other irreversible thing in the game already asks (discarding an item does), so the most
/// destructive one asking was the inconsistency, not the dialog.</para>
///
/// <para><b>Mouse AND keyboard, deliberately both.</b> Enter confirms, Escape cancels, and the two buttons do
/// the same — a player who reached for R with the keyboard should not have to find the mouse to answer, and a
/// player already using the mouse in the menus should not have to learn a keybind.</para>
///
/// <para>It FREEZES the world while it is up, through the same <c>PauseGate.CeremonySeconds</c> mechanism the
/// chest unlock uses — but held open rather than counted down, because this one waits for an answer instead of
/// for an animation. That is also why it runs OUTSIDE the pause gate: it is the thing doing the pausing.</para>
///
/// <para>Geometry follows the chrome rule: absolute HUD pixels, no transform, no visible tag.</para>
/// </summary>
public sealed class ConfirmDialogSystem : ISystem<GameState>
{
    private const int Width = 480;
    private const int Height = 124;
    private const float PanelDepth = 0.9955f;   // over the menu panel, under nothing
    private const float TextDepth = 0.9965f;

    private readonly World _world;
    private readonly GameInputs _inputs;
    private readonly PauseGate _pause;
    private readonly ViewportManager _viewport;
    private readonly BitmapFont _font;

    private readonly Entity _panel;
    private readonly Entity _title;
    private readonly Entity _resetLabel;
    private readonly Entity _cancelLabel;

    private Rectangle _resetButton;
    private Rectangle _cancelButton;
    private ButtonState _previousMouseButton = ButtonState.Released;

    /// <summary>Frames to ignore input for after opening. The press that OPENS a dialog must never also
    /// answer it — without this, a click or key that lands on the opening frame reads as the answer and the
    /// dialog appears to flicker shut on its own.</summary>
    private int _settleFrames;

    /// <summary>Whether the dialog is up. While it is, the world is frozen and R does nothing.</summary>
    public bool Asking { get; private set; }

    public bool IsEnabled { get; set; } = true;

    public ConfirmDialogSystem(World world, GameInputs inputs, PauseGate pause, BitmapFont font,
        ViewportManager viewport)
    {
        _world = world;
        _inputs = inputs;
        _pause = pause;
        _font = font;
        _viewport = viewport;

        _panel = world.CreateEntity();
        _panel.Set(new EntityInfoComponent("ConfirmDialog"));
        _panel.Set(new DrawComponent
        {
            Type = DrawElementType.Mesh,
            Target = RenderTargetID.HUD,
            LayerDepth = PanelDepth,
            PrimitiveType = PrimitiveType.TriangleList,
        });

        _title = Text("ConfirmTitle");
        _resetLabel = Text("ConfirmReset");
        _cancelLabel = Text("ConfirmCancel");
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        if (!Asking)
        {
            // R ASKS instead of doing. Not while a menu page is up: R there is more likely a misplaced hand
            // than a decision, and the menu already has its own way out.
            if (_inputs.Reset.JustPressed() && !_pause.MenuOpen) Open();
            _previousMouseButton = Mouse.GetState().LeftButton;
            return;
        }

        // Held, not counted down: the freeze lasts until she answers. Re-asserted every frame because
        // MenuOverlaySystem ticks this timer toward zero.
        _pause.CeremonySeconds = 0.2f;

        if (_settleFrames > 0)
        {
            _settleFrames--;
            _previousMouseButton = Mouse.GetState().LeftButton;
            Draw();
            return;
        }

        var mouse = Mouse.GetState();
        var clicked = mouse.LeftButton == ButtonState.Pressed && _previousMouseButton == ButtonState.Released;
        _previousMouseButton = mouse.LeftButton;

        var point = Point.Zero;
        var screen = new Vector2(mouse.X, mouse.Y) * _viewport.DevicePixelRatio;
        if (_viewport.ScaleMouseToVirtualCoordinates(screen) is { } hud)
            point = new Point((int)hud.X, (int)hud.Y);

        if (_inputs.Confirm.JustPressed() || (clicked && _resetButton.Contains(point)))
        {
            Close();
            Logger.Info("Run reset confirmed.");
            _world.Publish(new RunReset(RunResetReason.Manual));
            return;
        }
        // Escape, the cancel button, or a click anywhere off the dialog: all mean no. The same rule the
        // inventory's discard prompt follows, so "click away to back out" is one habit and not two.
        if (_inputs.MenuClose.JustPressed() || _inputs.Reset.JustPressed() || clicked)
        {
            Close();
            return;
        }

        Draw();
    }

    private void Open()
    {
        Asking = true;
        _settleFrames = 2;
        _pause.CeremonySeconds = 0.2f;
        Draw();
    }

    private void Close()
    {
        Asking = false;
        _pause.CeremonySeconds = 0f;
        ref var draw = ref _panel.Get<DrawComponent>();
        draw.Vertices = null;
        draw.Indices = null;
        Hide(_title); Hide(_resetLabel); Hide(_cancelLabel);
    }

    private void Draw()
    {
        var vertices = new System.Collections.Generic.List<VertexPositionColor>();
        var indices = new System.Collections.Generic.List<int>();

        var box = new Rectangle((1280 - Width) / 2, (720 - Height) / 2, Width, Height);
        ItemIcons.Quad(vertices, indices, box, Palette.MenuTabActive);
        ItemIcons.Quad(vertices, indices,
            new Rectangle(box.X + 2, box.Y + 2, box.Width - 4, box.Height - 4), Palette.TooltipFill);

        _resetButton = new Rectangle(box.X + 26, box.Bottom - 48, 196, 34);
        _cancelButton = new Rectangle(box.Right - 222, box.Bottom - 48, 196, 34);
        ItemIcons.Quad(vertices, indices, _resetButton, Palette.InventoryDiscard);
        ItemIcons.Quad(vertices, indices, _cancelButton, Palette.MenuTabIdle);

        ref var draw = ref _panel.Get<DrawComponent>();
        draw.Vertices = vertices.ToArray();
        draw.Indices = indices.ToArray();

        Place(_title, new Vector2(box.X + 26, box.Y + 20),
            "RESTART THE RUN? YOU LOSE EVERYTHING.", Palette.MenuText);
        Centre(_resetLabel, _resetButton, "RESET  (ENTER)");
        Centre(_cancelLabel, _cancelButton, "CANCEL  (ESC)");
    }

    private Entity Text(string name)
    {
        var entity = _world.CreateEntity();
        entity.Set(new EntityInfoComponent(name));
        entity.Set(new TransformComponent(Vector2.Zero));
        entity.Set(new DynamicTextComponent
        {
            Target = RenderTargetID.HUD,
            LayerDepth = TextDepth,
            TextContent = "",
            Font = _font,
            Color = Color.Transparent,
            Scale = MenuOverlaySystem.BodyTextScale,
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

    private void Centre(Entity entity, Rectangle box, string content)
    {
        var size = _font.MeasureString(content);
        Place(entity, new Vector2(
            box.Center.X - size.Width * MenuOverlaySystem.BodyTextScale / 2f,
            box.Center.Y - size.Height * MenuOverlaySystem.BodyTextScale / 2f), content,
            Palette.MenuTabLabelActive);
    }

    private static void Hide(Entity entity)
    {
        ref var text = ref entity.Get<DynamicTextComponent>();
        text.Color = Color.Transparent;
    }

    public void Dispose() => GC.SuppressFinalize(this);
}
