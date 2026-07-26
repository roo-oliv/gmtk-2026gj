using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Generation;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The heal gate: a dashed line across the tutorial that will not let her leave until she has bought a heart
/// back with flames.
///
/// <para><b>Why one lesson gets a wall and the others do not.</b> Moving, jumping and swinging are things a
/// player discovers by pressing keys; healing is not, because nothing on screen demands it until she is
/// already losing. So the tutorial makes it the price of admission. Every other station can be tried and
/// walked past.</para>
///
/// <para><b>Dashed, not solid.</b> It has to read as a rule of the tutorial rather than as a wall of the
/// world, or a player will spend a minute looking for the way around it. Nothing else in the game is drawn
/// broken like this. The collider behind the dashes is a plain solid on <c>CollisionLayers.Solid</c>, so
/// stopping her needs no special case anywhere in the physics.</para>
///
/// <para><b>Touching it POINTS AT THE SIGN</b> rather than explaining itself. The caption judders and the H
/// cap flashes (<see cref="TutorialSignNudge"/>), because the answer is already written two paces back and a
/// second message saying the same thing in different words would be one more thing to read.</para>
///
/// <para><b>The tutorial cannot be failed.</b> Abandoning a heal spends the flames for nothing, so a player
/// who does that twice would otherwise be sealed in the starting room with no way out but a run restart. If
/// the room runs dry while she still cannot afford a heart, the flames are LAID OUT AGAIN where they were.
/// That is the whole reason this system remembers their positions.</para>
///
/// <para><b>It is a FIRST-WORLD wall only</b> (<c>WorldProgress.HealGateArmed</c>). Beating the Necromancer
/// drops her back through the same tutorial band a world deeper, and by then she has demonstrably bought a
/// heart with flames — the price of admission has been paid, and charging it again is just a wall in the way
/// of a player who already knows the answer. The room keeps its flames and its sign; only the demand goes.</para>
/// </summary>
public sealed class HealGateSystem : ISystem<GameState>
{
    /// <summary>Dash geometry in world pixels: a 3px-wide broken line, drawn top to bottom.</summary>
    private const int DashWidth = 3;
    private const int DashLength = 6;
    private const int DashGap = 6;
    private const float DashDepth = 0.47f;

    /// <summary>Collider thickness. A cell wide — invisible behind the dashes, and thick enough that no
    /// sweep, however fast, has to be trusted to catch a hairline.</summary>
    private const float WallThickness = 8f;

    /// <summary>How close counts as touching it. Half her body plus half the wall plus a couple of pixels, so
    /// the demand starts the moment she is pressed against it rather than a beat later.</summary>
    private const float TouchRange = 12f;

    private readonly World _world;
    private readonly PlayerTuning _t;
    private readonly Texture2D _pixel;
    private readonly WorldProgress _progress;
    private readonly EntitySet _players;
    private readonly EntitySet _fires;
    private readonly List<Entity> _parts = [];
    private readonly List<Vector2> _flamePositions = [];
    private readonly List<IDisposable> _subscriptions = [];

    private bool _up;
    private float _gateX;

    public bool IsEnabled { get; set; } = true;

    public HealGateSystem(World world, PlayerTuning tuning, Texture2D pixel, WorldProgress? progress = null)
    {
        _world = world;
        _t = tuning;
        _pixel = pixel;
        _progress = progress ?? new WorldProgress();
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<HealthComponent>()
            .With<TransformComponent>()
            .AsSet();
        _fires = world.GetEntities().With<LifeFireComponent>().AsSet();

        _subscriptions.Add(world.Subscribe<HealGateRequest>(OnRequest));
        // Remembered so the room can be restocked if she spends them all without buying anything. The
        // requests arrive BEFORE the gate's own (the room places the flames, then the gate), and the reset
        // below is what stops a rebuild inheriting the previous layout's positions. Only recorded while the
        // gate is DOWN, or a restock — which republishes these very requests — would double the list each
        // time it fired.
        _subscriptions.Add(world.Subscribe<TutorialFlameRequest>((in TutorialFlameRequest placed) =>
        {
            if (!_up) _flamePositions.Add(placed.Position);
        }));
        _subscriptions.Add(world.Subscribe<FlamesSettled>(OnSettled));
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) =>
        {
            Remove();
            _flamePositions.Clear();
        }));
    }

    private void OnRequest(in HealGateRequest request)
    {
        Remove();
        // Answered by NOT building it, rather than by building it and opening it on the first frame: an
        // opened gate still flickers a line of dashes across the room, and the restock below would still be
        // arming itself for a lesson nobody is being taught.
        if (!_progress.HealGateArmed)
        {
            Logger.Info($"[tutorial] heal gate stands down for world {_progress.Number} — she has healed.");
            return;
        }

        _up = true;
        _gateX = request.Top.X;

        var centre = new Vector2(request.Top.X, request.Top.Y + request.Height / 2f);
        var wall = _world.CreateEntity();
        wall.Set(new EntityInfoComponent("HealGate", "Wall"));
        wall.Set(new TransformComponent(centre));
        wall.Set(new BoxColliderComponent(new Vector2(WallThickness, request.Height),
            activeLayers: new HashSet<int> { CollisionLayers.Solid }, passive: true));
        _parts.Add(wall);

        var dashes = 0;
        for (var y = request.Top.Y; y < request.Top.Y + request.Height; y += DashLength + DashGap)
        {
            var length = MathF.Min(DashLength, request.Top.Y + request.Height - y);
            var dash = _world.CreateEntity();
            dash.Set(new EntityInfoComponent("HealGate", $"Dash{++dashes:00}"));
            dash.Set(new TransformComponent(new Vector2(request.Top.X - DashWidth / 2f, y)));
            dash.Set(new SpriteInfoComponent
            {
                SpriteSheet = _pixel,
                Source = new Rectangle(0, 0, 1, 1),
                Size = new Vector2(DashWidth, length),
                Origin = Vector2.Zero,
                Color = Palette.TutorialGateDash,
                Target = RenderTargetID.Main,
                LayerDepth = DashDepth,
            });
            dash.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
            _parts.Add(dash);
        }

        Logger.Info($"[tutorial] heal gate up at x{request.Top.X:0} ({dashes} dashes, " +
                    $"{request.Height:0}px tall); {_flamePositions.Count} flame(s) remembered.");
    }

    /// <summary>A heart bought is the only thing that opens it. An abandoned heal (<c>Fulfilled</c> false)
    /// deliberately does not — the flames are gone either way, but nothing was bought.</summary>
    private void OnSettled(in FlamesSettled settled)
    {
        if (!settled.Fulfilled || !_up) return;
        Logger.Info("[tutorial] heal gate opened — a heart was bought.");
        Remove();
    }

    private void Remove()
    {
        foreach (var part in _parts)
            if (part.IsAlive) part.Dispose();
        _parts.Clear();
        _up = false;
    }

    public void Update(GameState state)
    {
        if (!IsEnabled || !_up) return;

        foreach (var player in _players.GetEntities())
        {
            var health = player.Get<HealthComponent>();
            // Nothing left to teach: an item (or an earlier heal) has already filled her hearts, and a wall
            // demanding a heal she cannot perform is a wall with no answer.
            if (health.Current >= health.Max)
            {
                Logger.Info("[tutorial] heal gate opened — hearts are already full.");
                Remove();
                return;
            }

            if (MathF.Abs(player.Get<TransformComponent>().Position.X - _gateX) <= TouchRange)
                _world.Publish(new TutorialSignNudge(TutorialLegend.HealIndex));

            Restock(player.Get<PlayerLoadoutComponent>(), player.Get<PlayerStateComponent>());
            return;
        }
    }

    /// <summary>
    /// Lays the flames out again if the room has run dry and she still cannot afford a heart.
    ///
    /// <para><b>"Can she afford it" is three numbers, not one</b>, and getting that wrong is the exact trap
    /// <c>FlameHealSystem</c>'s own guard documents. Flames IN FLIGHT count, or a restock fires while the last
    /// speck is still travelling to the HUD; flames already BURNED toward the heart in progress count too, and
    /// leaving those out fired a restock on the first flame of every legitimate heal — observed the first time
    /// this ran, at 0.28s into a heal that then completed with a spare set of flames on the floor.</para>
    /// </summary>
    private void Restock(PlayerLoadoutComponent loadout, PlayerStateComponent state)
    {
        if (_flamePositions.Count == 0 || _fires.GetEntities().Length > 0) return;
        if (loadout.Flames + loadout.FlamesInFlight + state.FlamesBurned >= _t.FlamesPerHeart) return;

        Logger.Info($"[tutorial] the room ran out of flames with {loadout.Flames} held — laying out " +
                    $"{_flamePositions.Count} again so the heal lesson stays possible.");
        foreach (var position in _flamePositions) _world.Publish(new TutorialFlameRequest(position));
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _players.Dispose();
        _fires.Dispose();
    }
}
