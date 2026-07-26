using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Draw;
using MonoDreams.Renderer;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Draws a collected blue fire being pulled into the meter: a handful of blue specks fly from where it was
/// picked up to the flame slot it will light, and <b>the slot only lights when they land</b>.
///
/// <para>That ordering is the whole point, and it is the same one <c>CoinFlightSystem</c> uses for the
/// wallet: the count going up is the END of the animation. It also means the stock the heal reads is the
/// stock you can see, so holding H the instant you touch a fire will not spend a flame that is still on its
/// way.</para>
///
/// <para><b>The world→HUD conversion happens once, at launch</b>, through the camera's own view matrix —
/// the exact transform the Main pass rendered the fire with, so the specks start precisely where it was
/// drawn. Interpolating in HUD pixels after that is what stops them drifting while the camera keeps
/// following the player, which a world-space flight would have to fight every frame.</para>
///
/// <para><b>Specks are HUD sprites over the shared white pixel</b>, so they cost draws that were happening
/// anyway — no new texture, no vertex buffer. They must carry <c>VisibleComponent</c> themselves and take
/// <c>CullingExemptComponent</c>: culling derives visibility from world-space bounds and would strip a
/// sprite whose transform is in screen space.</para>
/// </summary>
public sealed class FlameFlightSystem : ISystem<GameState>
{
    /// <summary>Specks per collected fire. Enough to read as a handful being drawn in; few enough that
    /// several fires at once do not become a cloud.</summary>
    private const int Specks = 8;

    /// <summary>Travel time for the first speck. The rest land within <see cref="StaggerSeconds"/> of it.</summary>
    private const float FlightSeconds = 0.42f;
    private const float StaggerSeconds = 0.14f;

    /// <summary>How far specks fan off the straight line at its midpoint, in HUD pixels.</summary>
    private const float SpreadPixels = 26f;

    /// <summary>Speck size in HUD pixels — one ART pixel at the HUD's scale, so the specks sit on the same
    /// grid as the flame they are flying into.</summary>
    private const float SpeckSize = GameplayLayers.HudPixelScale;

    private const float Depth = 0.96f;   // over the row, under the menu (which starts at 0.97)

    /// <summary>The blue fire's own two colours, sampled from <c>blue_fire.png</c>: the pale body and the
    /// brighter core. Using the art's palette rather than an invented blue is what makes the specks read as
    /// pieces of the flame they came from.</summary>
    private static readonly Color[] BlueShades =
    [
        new(139, 221, 239),
        new(26, 181, 214),
    ];

    /// <summary>The GREEN fire's own two, from <c>green_fire.png</c> — the same pair rotated in hue, which
    /// is why the sparks read as the green flame coming apart rather than as a generic effect.</summary>
    private static readonly Color[] GreenShades =
    [
        new(139, 239, 181),
        new(26, 214, 121),
    ];

    /// <summary>Specks per flame that turned red on a finished heal.</summary>
    private const int SparkCount = 7;

    /// <summary>Sparks RISE: a negative gravity scale against the particle system's own fall, which is what
    /// makes them read as embers off a fireplace instead of debris off a hit.</summary>
    private const float SparkGravityScale = -0.30f;
    private const float SparkSpeed = 62f;
    private const float SparkSeconds = 0.60f;

    private readonly World _world;
    private readonly PlayerTuning _t;
    private readonly Camera _camera;
    private readonly HudAnchors _anchors;
    private readonly Texture2D _pixel;
    private readonly EntitySet _flights;
    private readonly EntitySet _players;
    private readonly List<Entity> _done = [];
    private readonly List<IDisposable> _subscriptions = [];
    private bool _clearRequested;
    private int _launched;   // salt for the fan pattern; deterministic, never RNG (replays must match)

    public bool IsEnabled { get; set; } = true;

    public FlameFlightSystem(World world, PlayerTuning tuning, Camera camera, HudAnchors anchors,
        Texture2D pixel)
    {
        _world = world;
        _t = tuning;
        _camera = camera;
        _anchors = anchors;
        _pixel = pixel;
        _flights = world.GetEntities().With<FlameFlightComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities().With<PlayerLoadoutComponent>().AsSet();
        _subscriptions.Add(world.Subscribe<FlameCollected>(OnCollected));
        _subscriptions.Add(world.Subscribe<FlamesSettled>(OnSettled));
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) => _clearRequested = true));
    }

    private void OnCollected(in FlameCollected collected)
    {
        // The camera's OWN view matrix, not a hand-rolled (world - camera) * zoom: this is the transform
        // the Main pass drew the fire with, so the specks leave exactly where it was.
        var from = Vector2.Transform(collected.WorldPosition, _camera.GetViewTransformationMatrix());
        var to = _anchors.FlameSlot(collected.SlotIndex);
        var salt = _launched++;

        for (var i = 0; i < Specks; i++)
        {
            // Deterministic fan: the spread comes from the speck index plus a launch salt, so a replayed
            // run looks identical (the same rule the particle burst follows).
            var lane = (i * 2 + 1) / (float)(Specks * 2) * 2f - 1f;          // -1..+1, evenly spaced
            var jitter = ((salt * 7 + i * 13) % 5 - 2) / 8f;                 // small deterministic wobble
            var last = i == Specks - 1;

            var speck = _world.CreateEntity();
            speck.Set(new EntityInfoComponent("FlameFlight", $"speck{i}"));
            speck.Set(new TransformComponent(from));
            speck.Set(new FlameFlightComponent(
                from, to,
                total: FlightSeconds,
                delay: StaggerSeconds * i / (Specks - 1f),
                spread: (lane + jitter) * SpreadPixels,
                credits: last));                   // the LAST to arrive is the one that lights the slot
            speck.Set(new SpriteInfoComponent
            {
                SpriteSheet = _pixel,
                Source = new Rectangle(0, 0, 1, 1),
                Size = new Vector2(SpeckSize),
                Origin = new Vector2(0.5f),
                Color = BlueShades[i % BlueShades.Length],
                Target = RenderTargetID.HUD,
                LayerDepth = Depth,
            });
            speck.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.HUD });
            // A HUD-space sprite has to declare its own visibility: CullingSystem reads world bounds and
            // would strip this, so it is exempt and visible by construction.
            speck.Set<VisibleComponent>();
            speck.Set<CullingExemptComponent>();
        }
    }

    /// <summary>
    /// Green embers off every flame that just turned red — but only for a heal that LANDED.
    ///
    /// <para>One burst per slot rather than one for the row, so the sparks come off the flames themselves
    /// and you can see which four paid for the heart. They ride <c>ParticleBurstSystem</c> on the HUD target
    /// with a negative gravity scale, which is the whole implementation: no second particle system for a
    /// variant, per the engine's rule about forking a pipeline.</para>
    ///
    /// <para>An abandoned heal is deliberately silent here. Its flames are just as gone, but nothing was
    /// bought with them, and sparks would celebrate a loss.</para>
    /// </summary>
    private void OnSettled(in FlamesSettled settled)
    {
        if (!settled.Fulfilled || settled.Count <= 0) return;
        for (var i = 0; i < settled.Count; i++)
        {
            var slot = settled.FromSlot + i;
            var from = _anchors.FlameSlot(slot);
            _world.Publish(new ParticleBurst(
                from,
                GreenShades[i % GreenShades.Length],
                Count: SparkCount,
                Speed: SparkSpeed,
                Seconds: SparkSeconds,
                Size: GameplayLayers.HudPixelScale,   // one art pixel, like the flight specks
                GravityScale: SparkGravityScale,
                Drag: 2.2f,
                Target: RenderTargetID.HUD));
        }
    }

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            // A reset wipes flames in flight WITHOUT crediting: the run they belonged to is over.
            // RunFlowSystem zeroes FlamesInFlight in the same pass, so the gate does not stay closed.
            foreach (var speck in _flights.GetEntities()) _done.Add(speck);
            foreach (var speck in _done) if (speck.IsAlive) speck.Dispose();
            _done.Clear();
        }
        if (!IsEnabled) return;

        var credited = 0;
        foreach (var speck in _flights.GetEntities())
        {
            var flight = speck.Get<FlameFlightComponent>();
            flight.Elapsed += state.Time;
            if (flight.Elapsed < flight.Delay) continue;   // still waiting its turn

            var t = Math.Clamp((flight.Elapsed - flight.Delay) / flight.Total, 0f, 1f);
            // Ease out: the specks leave fast and settle onto the slot.
            var eased = 1f - (1f - t) * (1f - t);
            var position = Vector2.Lerp(flight.From, flight.To, eased);

            // Fan out perpendicular to the path, zero at both ends — the specks bow away from the straight
            // line and come back together on the slot.
            var along = flight.To - flight.From;
            if (along.LengthSquared() > 1e-4f)
            {
                along.Normalize();
                var normal = new Vector2(-along.Y, along.X);
                position += normal * flight.Spread * 4f * t * (1f - t);
            }

            ref var transform = ref speck.Get<TransformComponent>();
            transform.Position = new Vector2(MathF.Round(position.X), MathF.Round(position.Y));

            if (t < 1f) continue;
            if (flight.Credits) credited++;
            _done.Add(speck);
        }

        if (_done.Count > 0)
        {
            foreach (var speck in _done) if (speck.IsAlive) speck.Dispose();
            _done.Clear();
        }
        if (credited == 0) return;

        foreach (var player in _players.GetEntities())
        {
            var loadout = player.Get<PlayerLoadoutComponent>();
            loadout.Flames = Math.Min(loadout.FlameCapacity, loadout.Flames + credited);
            loadout.FlamesInFlight = Math.Max(0, loadout.FlamesInFlight - credited);
            Logger.Debug($"Flame landed: {loadout.Flames} carried, {loadout.FlamesInFlight} still in flight.");
            return;
        }
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _flights.Dispose();
        _players.Dispose();
    }
}
