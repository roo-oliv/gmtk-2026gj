#nullable enable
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
/// Everything a hit knocks loose, and what becomes of it: <b>coins</b> off every connecting blow, and
/// the <b>body</b> an enemy leaves behind when it dies (plus the one blue life fire a kill is worth,
/// handed to <c>LifeFireSystem</c> to float and be collected).
///
/// <para><b>It listens rather than being called.</b> <c>AttackSystem</c> publishes
/// <see cref="EnemyStruck"/> and <see cref="EnemyDied"/>; <c>WorldCycleSystem</c> publishes the same
/// death message with <c>Rewards: false</c> when the countdown culls the world. Neither has to know
/// what a coin looks like or where a corpse lands, and there is exactly one place that does.</para>
///
/// <para><b>Physics without colliders.</b> A dropped thing keeps the momentum of the blow, arcs under
/// gravity, and lands on the first surface under it — found by a TILE-GRID lookup
/// (<c>TerrainProbe.TryGroundBelow</c>), not by joining the broadphase. Hundreds of coins and corpses
/// swept against every collider in the world would be real work for things that are decoration the
/// moment they stop moving. On landing, gravity is done: the piece is frozen where it sits, the coin
/// swaps its tumble for the resting glint, and nothing touches it again until the player walks into it.
/// </para>
///
/// <para><b>Coins land on coins.</b> Each resting coin claims a slot — an 8px column over the surface it
/// landed on — and the slot counts its occupants, so the second coin in a slot rests a few pixels over
/// the first and a pile grows upward. Collecting one gives its place back.</para>
/// </summary>
public sealed class DebrisSystem : ISystem<GameState>
{
    /// <summary>The trip to the counter: long enough to see the coin travel, short enough that the number
    /// still feels like it responds to the pickup.</summary>
    private const float FlightSeconds = 0.42f;

    /// <summary>Over the HUD's own widgets (0.95) but under the menu's band (0.97+), so a coin banks in
    /// front of the counter and behind an open panel.</summary>
    private const float FlightDepth = 0.955f;

    /// <summary>Cells wide for one coin stack — the terrain cell size, so a slot is a tile column.</summary>
    private const int StackColumnWidth = 8;

    /// <summary>Pixels a coin rises per coin already resting in its slot.</summary>
    private const float StackStep = 3f;

    private readonly World _world;
    private readonly EntitySet _debris;
    private readonly EntitySet _coins;

    /// <summary>Fractional coins owed by the gain multiplier, paid out as soon as they add to a whole one.</summary>
    private float _coinCarry;
    private readonly EntitySet _players;
    private readonly PlayerTuning _t;
    private readonly TerrainProbe _probe;
    private readonly Texture2D? _coinFalling;
    private readonly Camera _camera;
    private readonly HudAnchors _anchors;
    private readonly Texture2D? _coinIdle;
    private readonly Texture2D? _skeletonDead;
    private readonly Texture2D? _skullDead;
    private readonly Texture2D? _lifeFire;
    private readonly Texture2D _pixel;

    private readonly Dictionary<(int Column, int Surface), int> _stack = new();
    private readonly List<Entity> _doomed = [];
    private readonly List<IDisposable> _subscriptions = [];
    private bool _clearRequested;
    private bool _capWarned;

    public bool IsEnabled { get; set; } = true;

    public DebrisSystem(World world, PlayerTuning tuning, Texture2D pixel, Camera camera,
        HudAnchors anchors, TerrainProbe? probe = null,
        Texture2D? coinFalling = null, Texture2D? coinIdle = null,
        Texture2D? skeletonDead = null, Texture2D? skullDead = null, Texture2D? lifeFire = null)
    {
        _camera = camera;
        _anchors = anchors;
        _world = world;
        _t = tuning;
        _pixel = pixel;
        _probe = probe ?? new TerrainProbe(world);
        _coinFalling = coinFalling;
        _coinIdle = coinIdle;
        _skeletonDead = skeletonDead;
        _skullDead = skullDead;
        _lifeFire = lifeFire;

        _debris = world.GetEntities().With<DebrisComponent>().With<TransformComponent>().AsSet();
        _coins = world.GetEntities().With<CoinComponent>().With<TransformComponent>().AsSet();
        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<PlayerLoadoutComponent>()
            .With<TransformComponent>()
            .AsSet();

        _subscriptions.Add(world.Subscribe<EnemyStruck>(OnStruck));
        // The tutorial's laid-out flames come through the same builder a kill uses, with no drift — they are
        // placed, not shed. Reusing this rather than building them where they are placed keeps ONE kind of
        // blue flame in the game.
        _subscriptions.Add(world.Subscribe<TutorialFlameRequest>((in TutorialFlameRequest placed) =>
            SpawnLifeFire(placed.Position, Vector2.Zero)));
        // …and the tutorial's pile of bodies through the same builder a kill uses, so a smashable body is
        // one thing in this game rather than two.
        _subscriptions.Add(world.Subscribe<TutorialCorpseRequest>((in TutorialCorpseRequest placed) =>
            SpawnCorpse(placed.Kind, placed.Position, placed.Facing, fall: false)));
        _subscriptions.Add(world.Subscribe<EnemyDied>(OnDied));
        _subscriptions.Add(world.Subscribe<RunReset>((in RunReset _) => _clearRequested = true));

        if (coinFalling == null)
            Logger.Warning($"Coin art missing ({CoinSprites.FallingKey}) — coins render as quads.");
    }

    // ── Spawning ─────────────────────────────────────────────────────────────────────────────────

    private void OnStruck(in EnemyStruck hit)
    {
        // Coin-gain items multiply an INTEGER drop, so the fraction is CARRIED rather than rounded. Rounding
        // per hit would make every multiplier under x1.5 do nothing at all on a one-coin enemy (0.22 extra
        // truncates to 0 every single time); carrying the remainder pays it out on the fifth hit instead,
        // which is what the tooltip's "+22% COINS" actually promises.
        var count = hit.Coins;
        foreach (var player in _players.GetEntities())
        {
            var mult = player.Get<PlayerLoadoutComponent>().CoinMultiplier;
            if (mult > 1f)
            {
                _coinCarry += hit.Coins * (mult - 1f);
                var extra = (int)_coinCarry;
                _coinCarry -= extra;
                count += extra;
            }
            break;
        }

        // Coins fly the way the blow went, in a small arc — the same toss the body gets, scattered so a
        // multi-coin drop reads as a handful rather than one sprite.
        for (var i = 0; i < count; i++)
        {
            var spread = count == 1 ? 0f : (i / (count - 1f) - 0.5f) * 2f; // -1..1
            var velocity = new Vector2(
                hit.HitDirection.X * _t.CoinTossSpeedX * (1f + spread * 0.35f),
                -_t.CoinTossSpeedY * (1f - MathF.Abs(spread) * 0.2f));
            SpawnCoin(hit.Position + new Vector2(spread * 4f, 0f), velocity);
        }
    }

    private void OnDied(in EnemyDied death)
    {
        SpawnCorpse(death.Kind, death.Position, new Vector2(
            death.HitDirection.X * _t.CorpseTossSpeedX,
            -_t.CorpseTossSpeedY));

        // A culled enemy pays nothing (see EnemyDied.Rewards) — only what the player killed does.
        if (death.Rewards) SpawnLifeFire(death.Position, death.HitDirection);
    }

    private void SpawnCoin(Vector2 position, Vector2 velocity)
    {
        var coin = _world.CreateEntity();
        coin.Set(new EntityInfoComponent("Coin"));
        coin.Set(new TransformComponent(position));
        var lit = _coinFalling != null;
        coin.Set(new SpriteInfoComponent
        {
            SpriteSheet = _coinFalling ?? _pixel,
            AssetKey = lit ? CoinSprites.FallingKey : null,
            Source = lit ? CoinSprites.CellRect(0) : new Rectangle(0, 0, 1, 1),
            Size = lit ? new Vector2(CoinSprites.Cell) : new Vector2(6, 6),
            Origin = lit ? CoinSprites.FallingOrigin : new Vector2(0.5f, 1f),
            // The artist drew the tumble travelling left-to-right, so a coin thrown the other way is
            // the same clip mirrored.
            FlipHorizontally = lit && velocity.X < 0,
            Color = lit ? Color.White : Palette.CoinPickup,
            Target = RenderTargetID.Main,
            LayerDepth = 0.6f,
        });
        coin.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        if (lit) coin.Set(new SpriteAnimationComponent { Frames = CoinSprites.Falling });
        coin.Set(new CoinComponent(1));
        coin.Set(new DebrisComponent(velocity));
    }

    /// <summary>
    /// Leaves a body. <paramref name="fall"/> false means PLACED — already at rest, with no
    /// <c>DebrisComponent</c> — which is how the tutorial's pile arrives: the level knows where its floor is,
    /// so there is nothing for the simulation to find, and a placed body must not be holding the component
    /// the run-reset sweep collects.
    /// </summary>
    private void SpawnCorpse(EnemyKind kind, Vector2 position, Vector2 velocity, bool fall = true)
    {
        var sheet = kind == EnemyKind.Skull ? _skullDead : _skeletonDead;
        if (sheet == null) return; // no art, no body — a corpse is pure decoration

        var corpse = _world.CreateEntity();
        corpse.Set(new EntityInfoComponent("Corpse", kind.ToString()));
        corpse.Set(new TransformComponent(position));
        corpse.Set(new SpriteInfoComponent
        {
            SpriteSheet = sheet,
            AssetKey = EnemySprites.DeadKey(kind),
            Source = EnemySprites.FullCell,
            Size = new Vector2(EnemySprites.Cell),
            Origin = EnemySprites.DeadOrigin(kind),
            // The remains are drawn lying on their LEFT, so a body knocked to the right is the mirror —
            // the face leads the tumble either way. (A culled enemy has no hit direction and drops
            // straight down unflipped.)
            FlipHorizontally = velocity.X > 0,
            Color = Color.White,
            Target = RenderTargetID.Main,
            // Behind the actors: a floor littered with bones should never hide a live enemy.
            LayerDepth = 0.58f,
        });
        corpse.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        corpse.Set(new CorpseComponent());
        if (fall) corpse.Set(new DebrisComponent(velocity));
    }

    /// <summary>The one blue fire a kill sheds: it drifts a few pixels the way the blow was travelling
    /// (i.e. away from whoever struck) and then just floats there — <c>LifeFireSystem</c> owns the drift
    /// and the pickup.</summary>
    private void SpawnLifeFire(Vector2 position, Vector2 hitDirection)
    {
        // A zero direction means PLACED rather than shed (the tutorial's flames): no drift at all, so it
        // sits exactly where the level put it instead of nudging off its mark.
        var placed = hitDirection.LengthSquared() <= 1e-4f;
        var drift = placed ? Vector2.Zero : Vector2.Normalize(hitDirection);

        var fire = _world.CreateEntity();
        fire.Set(new EntityInfoComponent("LifeFire"));
        fire.Set(new TransformComponent(position));
        var lit = _lifeFire != null;
        fire.Set(new SpriteInfoComponent
        {
            SpriteSheet = _lifeFire ?? _pixel,
            AssetKey = lit ? FireSprites.BlueKey : null,
            Source = lit ? FireSprites.CellRect(0) : new Rectangle(0, 0, 1, 1),
            Size = new Vector2(FireSprites.Cell),
            Origin = lit
                ? new Vector2(FireSprites.Cell / 2f, FireSprites.Cell / 2f)
                : new Vector2(0.5f, 0.5f),
            Color = lit ? Color.White : Palette.LifeFire,
            Target = RenderTargetID.Main,
            LayerDepth = 0.62f,
        });
        fire.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        if (lit)
            fire.Set(new SpriteAnimationComponent
            {
                Frames = FireSprites.Clip(FireSprites.Flame.Carried),
                // Desynchronize the flicker: the phase rides the drop position, so two fires side by
                // side never pulse in lockstep (no RNG in a deterministic sim — position is the salt).
                Time = MathF.Abs(position.X * 0.013f + position.Y * 0.007f) % 1f,
            });
        fire.Set(new LifeFireComponent(_t.LifeFireGain, drift * _t.LifeFireDriftSpeed, position.X * 0.01f));
    }

    // ── Simulation ───────────────────────────────────────────────────────────────────────────────

    public void Update(GameState state)
    {
        if (_clearRequested)
        {
            _clearRequested = false;
            foreach (var piece in _debris.GetEntities()) _doomed.Add(piece);
            Sweep();
            _stack.Clear();
        }
        if (!IsEnabled) return;

        var dt = state.Time;
        foreach (var piece in _debris.GetEntities())
        {
            var debris = piece.Get<DebrisComponent>();
            if (debris.Landed) continue;

            var transform = piece.Get<TransformComponent>();
            var position = transform.Position;

            debris.Velocity.Y = MathF.Min(debris.Velocity.Y + _t.DebrisGravity * dt, _t.MaxFall);

            // A wall stops the sideways throw (one cell lookup) so a coin cannot end up inside rock.
            if (debris.Velocity.X != 0 &&
                _probe.IsSolid(position + new Vector2(MathF.Sign(debris.Velocity.X) * 3f, -2f)))
                debris.Velocity.X = 0;

            var next = position + debris.Velocity * dt;

            if (debris.Velocity.Y > 0 &&
                _probe.TryGroundBelow(position, next.Y - position.Y + 1f, out var surfaceY))
            {
                Land(piece, debris, transform, surfaceY);
                continue;
            }

            transform.Position = next;
            debris.Airtime += dt;
            // Anything still falling after this long went down a pit; it is never coming back.
            if (debris.Airtime > _t.DebrisMaxAirSeconds) _doomed.Add(piece);
        }
        Sweep();

        CollectCoins();
        CapCoins();
    }

    /// <summary>Puts a piece to rest: on the surface, or on top of the coins already there.</summary>
    private void Land(Entity piece, DebrisComponent debris, TransformComponent transform, float surfaceY)
    {
        var restY = surfaceY;
        if (piece.Has<CoinComponent>())
        {
            var coin = piece.Get<CoinComponent>();
            var key = ((int)MathF.Floor(transform.Position.X / StackColumnWidth), (int)surfaceY);
            var already = _stack.TryGetValue(key, out var count) ? count : 0;
            restY = surfaceY - already * StackStep;
            _stack[key] = already + 1;
            coin.StackKey = key;
            coin.Stacked = true;

            if (_coinIdle != null && piece.Has<SpriteAnimationComponent>())
            {
                ref var sprite = ref piece.Get<SpriteInfoComponent>();
                sprite.Origin = CoinSprites.IdleOrigin;
                sprite.FlipHorizontally = false; // the resting glint has no direction
                ref var anim = ref piece.Get<SpriteAnimationComponent>();
                anim.Frames = CoinSprites.Idle;
                anim.Time = 0f;
                anim.FrameIndex = -1;   // the animator applies frame 0 (and the texture swap) next pass
                anim.Playing = true;
            }
        }

        transform.Position = new Vector2(transform.Position.X, restY);
        debris.Velocity = Vector2.Zero;
        debris.Landed = true;
    }

    private void CollectCoins()
    {
        foreach (var player in _players.GetEntities())
        {
            var loadout = player.Get<PlayerLoadoutComponent>();
            var pos = player.Get<TransformComponent>().Position;
            var radiusSquared = _t.CoinPickupRadius * _t.CoinPickupRadius;
            var taken = 0;

            foreach (var coin in _coins.GetEntities())
            {
                // Airborne coins count too: catching one on the way up is free and feels good.
                var coinPosition = coin.Get<TransformComponent>().Position;
                if (Vector2.DistanceSquared(pos, coinPosition) > radiusSquared) continue;
                taken += coin.Get<CoinComponent>().Value;
                Release(coin);
                LaunchFlight(coin, coinPosition);
            }

            if (taken > 0)
            {
                // The wallet is NOT credited here — CoinFlightSystem does it when the coin lands on the
                // HUD counter. The sound is, though: the feedback belongs to the moment of touching it.
                _world.Publish(new CoinCollected(pos, taken));
                Logger.Debug($"Collected {taken} coin(s) — in flight to the counter.");
            }
            Sweep();
            return;
        }
    }

    /// <summary>
    /// Turns a picked-up coin into a HUD-bound projectile: it stops being debris, moves onto the HUD target,
    /// and restarts its spin.
    ///
    /// <para><b>The world→HUD conversion happens HERE, once.</b> The HUD target is screen space at the
    /// virtual resolution, and the Main target is the same size with the camera transform applied, so the
    /// mapping is <c>(world - camera) * zoom + centre</c> — the same transform a screenshot needs to find
    /// anything. Converting once at pickup and then moving in HUD pixels is what stops the coin drifting as
    /// the camera keeps following the player during the flight.</para>
    ///
    /// <para>Its size jumps to the HUD's own scale, so a coin lying on the ground and a coin arriving at the
    /// counter are the same size on screen — they are the same object at two moments.</para>
    /// </summary>
    private void LaunchFlight(Entity coin, Vector2 worldPosition)
    {
        var value = coin.Get<CoinComponent>().Value;
        coin.Remove<CoinComponent>();
        coin.Remove<DebrisComponent>();

        // The camera's OWN view matrix, not a hand-rolled (world - camera) * zoom: this is the exact
        // transform the Main pass renders with, so the coin starts precisely where it was drawn.
        var hud = Vector2.Transform(worldPosition, _camera.GetViewTransformationMatrix());

        ref var transform = ref coin.Get<TransformComponent>();
        transform.Position = hud;

        var sprite = coin.Get<SpriteInfoComponent>();
        sprite.AssetKey = CoinSprites.FallingKey;
        sprite.SpriteSheet = _coinFalling ?? sprite.SpriteSheet;
        sprite.Source = CoinSprites.CellRect(0);
        sprite.Size = new Vector2(CoinSprites.Cell * GameplayLayers.HudPixelScale);
        sprite.Origin = new Vector2(CoinSprites.Cell / 2f);
        sprite.FlipHorizontally = false;
        sprite.Color = Color.White;
        sprite.Target = RenderTargetID.HUD;
        sprite.LayerDepth = FlightDepth;
        coin.Set(sprite);   // same notification rule as the DrawComponent below

        // RE-SET, do not mutate through a ref. MasterRenderSystem picks its entities with a PREDICATE
        // filter (`With((in DrawComponent e) => e.Target == source)`), and DefaultEcs only re-evaluates a
        // predicate when the component is SET — a `ref` write changes the value without notifying anyone.
        // Mutated in place, the coin kept its membership of the MAIN draw set while claiming Target=HUD, so
        // the world pass drew it through the camera transform at HUD coordinates (far off screen) and the
        // HUD pass never saw it at all. Everything about the entity looked right in a debugger; it simply
        // rendered somewhere nobody was looking.
        var draw = coin.Get<DrawComponent>();
        draw.Target = RenderTargetID.HUD;
        coin.Set(draw);

        // Restart the flip from frame 0 — a coin that has been sitting on the floor glinting should spin
        // again on the way up, which is the whole point of the trip.
        coin.Set(new SpriteAnimationComponent
        {
            Frames = CoinSprites.Falling,
            DefaultFrameDuration = CoinSprites.FallingFrameSeconds,
            Loop = true,
        });

        // VISIBILITY, the whole reason the first version of this flew invisibly. SpritePrepSystem is
        // [With(VisibleComponent)], and a world coin never sets that tag itself — CullingSystem grants it
        // while the coin is on screen. The moment the transform becomes HUD coordinates, culling reads
        // those as a WORLD position (far outside the view of the world) and strips the tag again, so prep
        // skipped the coin and it travelled the whole way unseen. So: set the tag, and mark the coin
        // CullingExempt so the culler stops arbitrating a sprite that is no longer in the world at all.
        coin.Set<VisibleComponent>();
        coin.Set<CullingExemptComponent>();

        coin.Set(new CoinFlightComponent(hud, _anchors.CoinIcon, FlightSeconds, value));
    }

    /// <summary>A run can leave a LOT of small change lying in rooms behind you, and every piece is a
    /// transform the culling pass still walks. Past the cap the FARTHEST coin from the player goes — the
    /// one least likely to ever be picked up — and the log says so once.</summary>
    private void CapCoins()
    {
        var count = 0;
        foreach (var _ in _coins.GetEntities()) count++;
        if (count <= _t.MaxLiveCoins) return;

        foreach (var player in _players.GetEntities())
        {
            var pos = player.Get<TransformComponent>().Position;
            var farthest = default(Entity);
            var best = -1f;
            foreach (var coin in _coins.GetEntities())
            {
                var d = Vector2.DistanceSquared(pos, coin.Get<TransformComponent>().Position);
                if (d <= best) continue;
                best = d;
                farthest = coin;
            }
            if (!farthest.IsAlive) return;
            Release(farthest);
            farthest.Dispose();
            if (_capWarned) return;
            _capWarned = true;
            Logger.Warning($"More than {_t.MaxLiveCoins} coins are lying around — dropping the farthest " +
                           "ones to keep the frame budget. Collect as you go.");
            return;
        }
    }

    /// <summary>Gives a resting coin's stack slot back, so a collected pile does not leave the next
    /// coins floating where it used to be.</summary>
    private void Release(Entity coin)
    {
        if (!coin.Has<CoinComponent>()) return;
        var data = coin.Get<CoinComponent>();
        if (!data.Stacked) return;
        if (_stack.TryGetValue(data.StackKey, out var count) && count > 1) _stack[data.StackKey] = count - 1;
        else _stack.Remove(data.StackKey);
        data.Stacked = false;
    }

    private void Sweep()
    {
        foreach (var piece in _doomed)
            if (piece.IsAlive) piece.Dispose();
        _doomed.Clear();
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _debris.Dispose();
        _coins.Dispose();
        _players.Dispose();
    }
}
