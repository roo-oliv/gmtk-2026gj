using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoGame.Extended.BitmapFonts;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Input;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Renderer;
using MonoDreams.State;
using MonoDreams.System.Camera;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The COUNTDOWN SPELL ceremony: the world stops, the camera flies across it to the Necromancer, he is seen
/// casting, and — the first time in each world — the premise is put on screen with one button on it.
///
/// <para><b>It is the same beat twice, and that is the design.</b> Leaving the tutorial starts the run, and
/// every hundred seconds the countdown rolls over and a quarter of the world is sacrificed. Both are the same
/// event from the player's side — HE did that — so both cut to him doing it. Only the paragraph differs:
/// <c>CountdownSpellCast.ShowDialog</c> is true once per world, because a player who has read it should not
/// have to dismiss it every hundred seconds, and the cull's beat exists anyway (it is the second the enemy
/// counter spends walking down to its new value).</para>
///
/// <para><b>Freezing is <c>CeremonySeconds</c>, held rather than counted.</b> <c>MenuOverlaySystem</c> ticks
/// that timer toward zero every frame, so a hold of indeterminate length has to be re-asserted — the trick
/// <c>ConfirmDialogSystem</c> uses for the same reason. It must be <c>CeremonySeconds</c> and NOT
/// <c>MenuOpen</c>: <c>SpriteAnimationSystem</c> runs during a ceremony and stops once a panel is up, and the
/// entire point of this one is that he keeps visibly casting behind the dialog. That also puts this system
/// OUTSIDE the pause gate, like the menu — a gated freezer could never lift the freeze it applied.</para>
///
/// <para><b>The clock is frozen separately.</b> <c>WorldClockSystem</c> holds only for <c>MenuOpen</c>, not
/// for <c>Frozen</c>, so a ceremony would otherwise burn a second of the very countdown it is announcing.
/// <c>WorldClockComponent.Frozen</c> is the seam for exactly that ("system-driven celebration"), and the
/// previous value is captured and put back rather than assumed, since the goal celebration owns it too.</para>
///
/// <para><b>The camera is retargeted by MESSAGE, never by writing its transform.</b>
/// <c>CameraTarget</c> is the game-facing verb; this system is the one-line adapter onto the engine's
/// <c>CameraLookAt</c>, because the engine must not know a game message type and <c>CameraFollowSystem</c>
/// must stay the single writer of the camera entity's position. The return leg is a look-at at the PLAYER
/// rather than an immediate release: releasing at the boss would hand a bounded, leashed follow a
/// world-width of ground to cover at 25px a frame, and the player would be unfrozen and blind for it.</para>
/// </summary>
public sealed class CountdownSpellSystem : ISystem<GameState>
{
    /// <summary>What the freeze is re-asserted to each frame. Any small positive number does — it only has
    /// to outlive one frame of <c>MenuOverlaySystem</c>'s tick.</summary>
    private const float HoldSeconds = 0.2f;

    /// <summary>How near the camera has to get before the flight counts as arrived. Generous on purpose: he
    /// is comfortably in frame well before he is centred, and the look-at stays live through the cast, so the
    /// last few pixels of easing happen while the player is already watching him rather than before.</summary>
    private const float ArriveRadius = 40f;

    /// <summary>Ceiling on either leg of the flight — the backstop, not the mechanism. Anything that routinely
    /// ends a flight by TIMEOUT is spending the difference as dead frozen time.</summary>
    private const float MaxFlightSeconds = 1.5f;

    /// <summary>Below this closing speed (world px/s) the flight has stopped getting anywhere and counts as
    /// over. Not belt-and-braces: the follow target's BOUNDS keep the camera inside the level, so the return
    /// leg genuinely CANNOT reach a player standing near the world's floor — measured at 47px short, just
    /// outside the arrival radius, which burned the whole timeout as frozen time every single rollover.</summary>
    private const float StallRate = 60f;

    /// <summary>How long a flight must run before the stall test is allowed to end it, so the frame the camera
    /// spends turning around is not read as having arrived.</summary>
    private const float MinFlightSeconds = 0.15f;

    /// <summary>The "about a second" of held time, quantised to WHOLE passes of the cast strip so the pause
    /// and the animation cannot end mid-gesture. Three passes at 0.11s a frame — 0.99s.</summary>
    private static readonly float CastHoldSeconds =
        MathF.Max(1f, MathF.Round(1f / NecromancerSprites.CastLoopSeconds)) * NecromancerSprites.CastLoopSeconds;

    private const int PanelWidth = 720;
    private const int Padding = 28;
    private const int Rim = 3;
    private const int ButtonWidth = 300;
    private const int ButtonHeight = 38;

    /// <summary>Over 0.96, the top of the gameplay HUD — under it the coin counter and the countdown paint
    /// straight through the panel. Under <c>ConfirmDialogSystem</c>'s band, since R can still put its
    /// "throw the run away?" question on top of this one and that question must win.</summary>
    private const float PanelDepth = 0.9930f;
    private const float TextDepth = 0.9940f;

    /// <summary>The menu's leading, shared so the dialog's paragraph sets like the Controls page's does.</summary>
    private const float LineSpacing = 1.3f;

    private const string Title = "THE COUNTDOWN SPELL";
    private const string ButtonLabel = "Got it! [Enter]";

    private enum Phase
    {
        Idle,

        /// <summary>Camera crossing the world to him.</summary>
        Flying,

        /// <summary>Held on him while the cast strip runs.</summary>
        Casting,

        /// <summary>Dialog up, waiting to be dismissed. Only ever entered when <c>ShowDialog</c>.</summary>
        Reading,

        /// <summary>Camera crossing back. Still frozen — she must not be playing a world she cannot see.</summary>
        Returning,
    }

    private readonly World _world;
    private readonly GameInputs _inputs;
    private readonly PauseGate _pause;
    private readonly BitmapFont _font;
    private readonly ViewportManager _viewport;
    private readonly TutorialGate _gate;
    private readonly BossState _boss;
    private readonly WorldProgress _progress;

    private readonly EntitySet _cameras;
    private readonly EntitySet _players;
    private readonly EntitySet _clocks;
    private readonly List<IDisposable> _subscriptions = [];

    private readonly Entity _panel;
    private readonly Entity _title;
    private readonly Entity _body;
    private readonly Entity _buttonLabel;

    private Phase _phase = Phase.Idle;
    private float _timer;
    private bool _showDialog;
    private bool _wasCrossed;
    private bool _clockWasFrozen;

    /// <summary>Last frame's camera-to-subject distance, for the stall test.</summary>
    private float _closingFrom = float.MaxValue;

    /// <summary>Frames of input ignored after the dialog appears — the press that RAISES a dialog must never
    /// also answer it. Re-armed whenever the dialog comes back from behind an opened menu, since the Esc that
    /// closed the menu would otherwise land here as "Got it".</summary>
    private int _settleFrames;

    private Rectangle _button;
    private bool _hovered;
    private ButtonState _previousMouseButton = ButtonState.Released;

    /// <summary>The wrapped paragraph, measured once — the font never changes and the wrap is the only
    /// expensive thing the dialog does.</summary>
    private string? _paragraph;
    private int _paragraphLines;

    public bool IsEnabled { get; set; } = true;

    public CountdownSpellSystem(World world, GameInputs inputs, PauseGate pause, BitmapFont font,
        Texture2D pixel, ViewportManager viewport, TutorialGate gate, BossState boss, WorldProgress progress)
    {
        _world = world;
        _inputs = inputs;
        _pause = pause;
        _font = font;
        _viewport = viewport;
        _gate = gate;
        _boss = boss;
        _progress = progress;
        _ = pixel; // the dialog is one vertex-coloured mesh and two text entities: nothing samples a texture.

        _cameras = world.GetEntities().With<CameraComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities().With<PlayerStateComponent>().With<TransformComponent>().AsSet();
        _clocks = world.GetEntities().With<WorldClockComponent>().AsSet();

        // Subscribed to the same command this system publishes: the ceremony is a thing anything can ask for
        // (a scripted beat, the cull, a later boss taunt), and routing our own triggers through the message
        // is what keeps that seam a real one instead of a comment. Re-entrant asks are idempotent.
        _subscriptions.Add(world.Subscribe<CountdownSpellCast>(OnCast));
        _subscriptions.Add(world.Subscribe<CameraTarget>(OnCameraTarget));
        _subscriptions.Add(world.Subscribe<CycleAdvance>(OnCycleAdvance));
        // A reset rebuilds the world under us — the boss, the player and the camera's home all change. Bail
        // out FIRST (this system is constructed before RunFlowSystem, so this handler runs before its camera
        // snap) or a stale look-at drags the freshly placed camera back off the spawn.
        _subscriptions.Add(world.Subscribe<RunReset>(OnRunReset));

        _panel = _world.CreateEntity();
        _panel.Set(new EntityInfoComponent("CountdownSpellDialog"));
        _panel.Set(new DrawComponent
        {
            Type = DrawElementType.Mesh,
            Target = RenderTargetID.HUD,
            LayerDepth = PanelDepth,
            PrimitiveType = PrimitiveType.TriangleList,
        });

        _title = Text("CountdownSpellTitle");
        _body = Text("CountdownSpellBody");
        _buttonLabel = Text("CountdownSpellButton");
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        // The tutorial's exit plate is the starting gun, polled for its EDGE rather than answered by a
        // message: WorldClockSystem sets that flag as a side effect of the frame it draws the clock in, and
        // one shared bool read a frame later beats a message published from a renderer.
        var crossed = _gate.Crossed;
        if (crossed && !_wasCrossed) _world.Publish(new CountdownSpellCast(_progress.DialogPending));
        _wasCrossed = crossed;

        if (_phase == Phase.Idle)
        {
            _previousMouseButton = Mouse.GetState().LeftButton;
            return;
        }

        _pause.CeremonySeconds = HoldSeconds;

        switch (_phase)
        {
            case Phase.Flying:
                _timer += state.Time;
                if (BossPosition is not { } subject) { Finish(); break; }
                if (_timer >= MaxFlightSeconds || Arrived(subject, state.Time)) Enter(Phase.Casting);
                break;

            case Phase.Casting:
                _timer += state.Time;
                if (_timer < CastHoldSeconds) break;
                if (_showDialog) { Enter(Phase.Reading); _settleFrames = 2; Draw(); }
                else BeginReturn();
                break;

            case Phase.Reading:
                Read();
                break;

            case Phase.Returning:
                _timer += state.Time;
                if (Home is not { } home) { Finish(); break; }
                if (_timer >= MaxFlightSeconds || Arrived(home, state.Time)) Finish();
                break;
        }
    }

    /// <summary>The dialog's frame: draw it, and answer Enter or a click on the button.</summary>
    private void Read()
    {
        // She opened the menu over the top of us. Get out of its way and keep holding — the ceremony resumes
        // when she closes it, with the settle guard re-armed so the Esc that closed it is not read as "Got it".
        if (_pause.MenuOpen)
        {
            Hide();
            _settleFrames = 2;
            _previousMouseButton = Mouse.GetState().LeftButton;
            return;
        }

        var mouse = Mouse.GetState();
        var clicked = mouse.LeftButton == ButtonState.Pressed && _previousMouseButton == ButtonState.Released;
        _previousMouseButton = mouse.LeftButton;

        var point = Point.Zero;
        var screen = new Vector2(mouse.X, mouse.Y) * _viewport.DevicePixelRatio;
        if (_viewport.ScaleMouseToVirtualCoordinates(screen) is { } hud)
            point = new Point((int)hud.X, (int)hud.Y);
        _hovered = _button.Contains(point);

        if (_settleFrames > 0)
        {
            _settleFrames--;
            Draw();
            return;
        }

        // Enter or the button, and NOTHING else — unlike the confirm prompt, a click off this dialog is not
        // an answer. There is only one thing to say to it, so a stray click must not skip the premise.
        if (_inputs.Confirm.JustPressed() || (clicked && _hovered))
        {
            _progress.DialogPending = false;
            Hide();
            BeginReturn();
            return;
        }

        Draw();
    }

    private void OnCast(in CountdownSpellCast request) => Begin(request.ShowDialog);

    /// <summary>The rollover's beat. Never with the paragraph: it is not this world's first cast, and the
    /// cull wants the held second regardless (it is when the enemy counter walks down).</summary>
    private void OnCycleAdvance(in CycleAdvance _) => Begin(showDialog: false);

    /// <summary>Game verb to engine verb. The translation lives here rather than in the camera module because
    /// the engine cannot reference a game message, and here rather than nowhere because a contract with no
    /// use site is indistinguishable from dead code.</summary>
    private void OnCameraTarget(in CameraTarget request) =>
        _world.Publish(new CameraLookAt(request.Target, request.Release));

    private void OnRunReset(in RunReset _)
    {
        if (_phase == Phase.Idle) return;
        Logger.Info("[spell] ceremony abandoned — the run reset under it.");
        Finish();
    }

    private void Begin(bool showDialog)
    {
        // Idempotent: the crossing and a rollover landing on the same frame, or a second publisher of the
        // command, is one ceremony rather than two overlapping ones.
        if (_phase != Phase.Idle) return;
        if (!_boss.Alive || BossPosition is null)
        {
            // No Necromancer to cut to (an authored scene, or he is already down). Silently no ceremony —
            // DialogPending is deliberately left set, so the world that does have one still gets its premise.
            Logger.Info("[spell] countdown spell requested with no living Necromancer — no ceremony.");
            return;
        }

        _showDialog = showDialog;
        _boss.Ceremony = true;
        FreezeClock();
        _pause.CeremonySeconds = HoldSeconds;
        Enter(Phase.Flying);
        _world.Publish(new CameraTarget(_boss.Boss));
        Logger.Info($"[spell] countdown spell cast (dialog: {showDialog}) — camera to the Necromancer.");
    }

    private void BeginReturn()
    {
        if (Home is null) { Finish(); return; }
        Enter(Phase.Returning);
        // Look-at the PLAYER rather than release: the follow's leash would crawl the whole way back.
        foreach (var player in _players.GetEntities()) { _world.Publish(new CameraTarget(player)); break; }
    }

    private void Finish()
    {
        _world.Publish(new CameraTarget(default, Release: true));
        _phase = Phase.Idle;
        _timer = 0f;
        _boss.Ceremony = false;
        _pause.CeremonySeconds = 0f;
        RestoreClock();
        Hide();
        _world.Publish(new CountdownSpellFinished());
    }

    private void Enter(Phase phase)
    {
        _phase = phase;
        _timer = 0f;
        _closingFrom = float.MaxValue;   // the first frame of a leg can never read as stalled
    }

    private Vector2? BossPosition => _boss.Boss.IsAlive && _boss.Boss.Has<TransformComponent>()
        ? _boss.Boss.Get<TransformComponent>().Position
        : null;

    private Vector2? Home
    {
        get
        {
            foreach (var player in _players.GetEntities()) return player.Get<TransformComponent>().Position;
            return null;
        }
    }

    /// <summary>
    /// Whether the flight is over: near enough, or no longer getting nearer.
    ///
    /// <para>Measured on the camera ENTITY, because that is what the follow writes — the adapter is a rounded
    /// copy of it a stage later. No camera entity means there is nothing to wait for.</para>
    /// </summary>
    private bool Arrived(Vector2 subject, float dt)
    {
        var distance = float.NaN;
        foreach (var camera in _cameras.GetEntities())
        {
            distance = Vector2.Distance(camera.Get<TransformComponent>().Position, subject);
            break;
        }
        if (float.IsNaN(distance)) return true;

        var closing = (_closingFrom - distance) / MathF.Max(dt, 0.0001f);
        _closingFrom = distance;
        return distance <= ArriveRadius || (_timer >= MinFlightSeconds && closing < StallRate);
    }

    private void FreezeClock()
    {
        _clockWasFrozen = false;
        foreach (var entity in _clocks.GetEntities())
        {
            var clock = entity.Get<WorldClockComponent>();
            _clockWasFrozen = clock.Frozen;
            clock.Frozen = true;
            return;
        }
    }

    private void RestoreClock()
    {
        foreach (var entity in _clocks.GetEntities())
        {
            entity.Get<WorldClockComponent>().Frozen = _clockWasFrozen;
            return;
        }
    }

    /// <summary>
    /// The card: a rim, a fill, and a button, as ONE mesh at absolute HUD pixels — the chrome rule (no
    /// <c>TransformComponent</c>, no <c>VisibleComponent</c>, either of which would pull it into
    /// <c>MeshPrepSystem</c> and transform already-absolute vertices a second time).
    ///
    /// <para>No dimmer, unlike the pause menu. The world behind this one is the thing it is talking about —
    /// he is on screen casting the spell the paragraph describes, and greying him out to read about him
    /// would be the joke told twice.</para>
    /// </summary>
    private void Draw()
    {
        Layout();

        var advance = _font.LineHeight * MenuOverlaySystem.BodyTextScale * LineSpacing;
        var height = (int)MathF.Ceiling(
            Padding + advance * (1.6f + _paragraphLines) + 16 + ButtonHeight + Padding);
        var box = new Rectangle((1280 - PanelWidth) / 2, (720 - height) / 2, PanelWidth, height);

        var vertices = new List<VertexPositionColor>();
        var indices = new List<int>();
        ItemIcons.Quad(vertices, indices,
            new Rectangle(box.X - Rim, box.Y - Rim, box.Width + Rim * 2, box.Height + Rim * 2),
            Palette.MenuTabActive);
        ItemIcons.Quad(vertices, indices, box, Palette.MenuPanel);

        _button = new Rectangle(box.Center.X - ButtonWidth / 2, box.Bottom - Padding - ButtonHeight,
            ButtonWidth, ButtonHeight);
        ItemIcons.Quad(vertices, indices, _button,
            _hovered ? Palette.MenuTabActive : Palette.MenuTabIdle);

        ref var draw = ref _panel.Get<DrawComponent>();
        draw.Vertices = vertices.ToArray();
        draw.Indices = indices.ToArray();

        Place(_title, new Vector2(box.X + Padding, box.Y + Padding), Title, Palette.MenuTabLabelActive);
        Place(_body, new Vector2(box.X + Padding, MathF.Round(box.Y + Padding + advance * 1.6f)),
            _paragraph!, Palette.MenuText);
        var size = _font.MeasureString(ButtonLabel);
        Place(_buttonLabel, new Vector2(
            MathF.Round(_button.Center.X - size.Width * MenuOverlaySystem.BodyTextScale / 2f),
            MathF.Round(_button.Center.Y - size.Height * MenuOverlaySystem.BodyTextScale / 2f)),
            ButtonLabel, Palette.MenuTabLabelActive);
    }

    /// <summary>Wraps the premise to the panel once. MEASURED, never counted — the font is proportional, so a
    /// character count would wrap "MMM" and "iii" at the same place and only one of them would fit.</summary>
    private void Layout()
    {
        if (_paragraph != null) return;
        var lines = Lore.Wrap(Lore.CountdownSpell,
            text => _font.MeasureString(text).Width * MenuOverlaySystem.BodyTextScale,
            PanelWidth - Padding * 2);
        _paragraph = string.Join('\n', lines);
        _paragraphLines = lines.Count;
    }

    private void Hide()
    {
        ref var draw = ref _panel.Get<DrawComponent>();
        draw.Vertices = null;
        draw.Indices = null;
        Blank(_title);
        Blank(_body);
        Blank(_buttonLabel);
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
            LineSpacing = LineSpacing,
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

    private static void Blank(Entity entity)
    {
        ref var text = ref entity.Get<DynamicTextComponent>();
        text.Color = Color.Transparent;
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _cameras.Dispose();
        _players.Dispose();
        _clocks.Dispose();
        GC.SuppressFinalize(this);
    }
}
