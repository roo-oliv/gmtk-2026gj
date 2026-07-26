using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Gmtk2026.Gameplay.Component;
using Gmtk2026.Gameplay.Message;
using MonoDreams.Component;
using MonoDreams.Component.Collision;
using MonoDreams.Component.Draw;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// The Necromancer: builds him where the generator put him, keeps his health, draws his lifebar, and owns
/// the one flag the camera, the music and the HUD all read (<c>BossState.InRange</c>).
///
/// <para><b>He is deliberately not an enemy.</b> He does not patrol, chase, sleep outside the activation
/// radius, or get culled by the countdown he is the one casting — so he carries
/// <see cref="NecromancerComponent"/> instead of <c>EnemyComponent</c> and this system, rather than
/// <c>EnemyBehaviorSystem</c>, is what looks after him. Every one of those behaviours would otherwise have
/// become an "unless it is the boss" branch in code that is already the busiest in the game.</para>
///
/// <para><b>He stays put, in the spellcast pose, for the whole fight.</b> That is a design choice, not a
/// missing feature: the fight is about reading his flame patterns and finding gaps in them, and a boss that
/// also walks around turns a bullet-pattern puzzle into a chase. He is the fixed thing the patterns rotate
/// around.</para>
///
/// <para><b>Regeneration is the fight's clock.</b> Five seconds unharmed and he starts clawing health back
/// at <c>RegenPerSecond</c> of his maximum. It is slow enough to be a nudge rather than a wall, and it is
/// what stops the fight being winnable by hitting him once every twenty seconds from total safety.</para>
///
/// <para><b>The lifebar is drawn in WORLD space and follows him</b>, the way the chest balloon does — it
/// belongs to him, so the camera should carry it. It is three tinted quads (rim, lost, remaining) and no
/// art. Visible only inside <see cref="RangeToSee"/>, which is the SAME test that starts the battle music,
/// so "I can see his health" and "I am in a boss fight" can never disagree.</para>
/// </summary>
public sealed class NecromancerSystem : ISystem<GameState>
{
    /// <summary>How near she must be for the fight to be "on": his lifebar appears, the battle music starts,
    /// and his patterns run. Sized against the 427x240 view at <c>CameraZoom</c> 3 — a bit over one screen
    /// width, so the fight begins as the room comes into view rather than after she is already in it.</summary>
    public const float RangeToSee = 260f;

    /// <summary>Lifebar geometry in world pixels. Wider than he is, so the bar reads as HIS rather than as
    /// something balanced on his hat, and thin because it sits in a 240px-tall view.</summary>
    private const int BarWidth = 40;
    private const int BarHeight = 4;
    private const int BarRim = 1;
    /// <summary>Where the bar's top edge sits, measured from his TRANSFORM — which is his collider centre,
    /// so his feet are half a collider below it. 7px put the bar through his robe; feet (+10) plus a 3px gap
    /// is what actually reads as "under him".</summary>
    private const float BarDrop = NecromancerSprites.ColliderHalfHeight + 3f;
    private const float BarDepth = 0.72f;

    /// <summary>His health, before the world's scaling. Two orders off a skeleton's on purpose: he is meant
    /// to take a sustained beating rather than three good swings.</summary>
    public const float BaseHealth = 60f;

    private readonly World _world;
    private readonly PlayerTuning _t;
    private readonly Texture2D _pixel;
    private readonly Texture2D? _idleSheet;
    private readonly Texture2D? _castSheet;
    private readonly BossState _boss;
    private readonly WorldProgress _progress;

    private readonly EntitySet _players;
    private readonly List<Entity> _bar = [];
    private readonly List<IDisposable> _subscriptions = [];

    public bool IsEnabled { get; set; } = true;

    public NecromancerSystem(World world, PlayerTuning tuning, Texture2D pixel,
        Texture2D? idleSheet, Texture2D? castSheet, BossState boss, WorldProgress progress)
    {
        _world = world;
        _t = tuning;
        _pixel = pixel;
        _idleSheet = idleSheet;
        _castSheet = castSheet;
        _boss = boss;
        _progress = progress;

        _players = world.GetEntities()
            .With<PlayerStateComponent>()
            .With<TransformComponent>()
            .AsSet();

        _subscriptions.Add(world.Subscribe<NecromancerRequest>(OnRequest));
        _subscriptions.Add(world.Subscribe<NecromancerStruck>(OnStruck));
    }

    /// <summary>Builds him. Health scales with the world; nothing else about him does — his patterns get
    /// harder because the flames hurt more, not because there are more of him.</summary>
    private void OnRequest(in NecromancerRequest request)
    {
        Clear();

        var boss = _world.CreateEntity();
        boss.Set(new EntityInfoComponent("Necromancer", $"World{_progress.Number}"));
        boss.Set(new TransformComponent(request.Position));
        // No velocity: he never moves, and giving him one would put him in the physics sets for nothing.

        var lit = _castSheet != null || _idleSheet != null;
        boss.Set(new SpriteInfoComponent
        {
            // He wears the CAST strip from the first frame: the thing he is doing to the world and the thing
            // he is doing to the player are the same act, so there is no idle to drop out of.
            SpriteSheet = _castSheet ?? _idleSheet ?? _pixel,
            AssetKey = lit ? NecromancerSprites.CastKey : null,
            Source = lit ? NecromancerSprites.CellRect(0) : new Rectangle(0, 0, 1, 1),
            Size = lit ? new Vector2(NecromancerSprites.Cell) : NecromancerSprites.Collider,
            Origin = lit ? NecromancerSprites.Origin : new Vector2(0.5f, 0.5f),
            Color = lit ? Color.White : Palette.Boss,
            Target = RenderTargetID.Main,
            LayerDepth = 0.68f,
        });
        boss.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        if (lit) boss.Set(new SpriteAnimationComponent { Frames = NecromancerSprites.Cast });

        // A PASSIVE collider on the enemy layer: touching him hurts exactly as touching a skeleton does, and
        // the swing hitbox finds him the same way. He never moves, so he needs nothing active.
        boss.Set(new BoxColliderComponent(NecromancerSprites.Collider,
            activeLayers: new HashSet<int> { CollisionLayers.Enemy }, passive: true));

        var health = BaseHealth * _progress.HealthScale;
        boss.Set(new NecromancerComponent
        {
            Health = health,
            MaxHealth = health,
            ContactDamage = MathF.Max(1f, MathF.Round(_progress.StrengthScale)),
            SinceDamaged = NecromancerComponent.RegenDelaySeconds,
        });

        _boss.Boss = boss;
        Logger.Info($"[boss] Necromancer placed at {request.Position} for world {_progress.Number} " +
                    $"({health:0} hp, contact {MathF.Max(1f, MathF.Round(_progress.StrengthScale)):0}).");
    }

    private void OnStruck(in NecromancerStruck hit)
    {
        if (!_boss.Boss.IsAlive || !_boss.Boss.Has<NecromancerComponent>()) return;
        var brain = _boss.Boss.Get<NecromancerComponent>();
        if (brain.Defeated) return;

        brain.Health -= hit.Damage;
        brain.SinceDamaged = 0f;

        if (brain.Health > 0f) return;
        brain.Health = 0f;
        brain.Defeated = true;
        Logger.Info($"[boss] Necromancer of world {_progress.Number} defeated.");
        _world.Publish(new NecromancerDefeated(_boss.Boss.Get<TransformComponent>().Position));
    }

    public void Update(GameState state)
    {
        if (!IsEnabled) return;

        if (!_boss.Boss.IsAlive || !_boss.Boss.Has<NecromancerComponent>())
        {
            _boss.InRange = false;
            HideBar();
            return;
        }

        var brain = _boss.Boss.Get<NecromancerComponent>();
        var position = _boss.Boss.Get<TransformComponent>().Position;

        // Range decides three things at once (lifebar, music, whether his patterns run), and it is computed
        // here so all three read one answer.
        var near = false;
        foreach (var player in _players.GetEntities())
        {
            near = Vector2.Distance(player.Get<TransformComponent>().Position, position) <= RangeToSee;
            break;
        }
        _boss.InRange = near && !brain.Defeated;

        if (!brain.Defeated)
        {
            brain.SinceDamaged += state.Time;
            if (brain.SinceDamaged >= NecromancerComponent.RegenDelaySeconds && brain.Health < brain.MaxHealth)
                brain.Health = MathF.Min(brain.MaxHealth,
                    brain.Health + brain.MaxHealth * NecromancerComponent.RegenPerSecond * state.Time);
        }

        if (_boss.InRange) DrawBar(position, brain.Fraction);
        else HideBar();
    }

    /// <summary>
    /// Three quads that follow him: a dark rim, the lost portion, and what is left.
    ///
    /// <para>Built once and REPOSITIONED, never rebuilt — the bar is up for the whole fight and creating
    /// three entities a frame during the busiest moment in the game would be the one place it matters.</para>
    /// </summary>
    private void DrawBar(Vector2 position, float fraction)
    {
        if (_bar.Count == 0)
        {
            _bar.Add(Quad(Palette.BossHealthRim, BarDepth));
            _bar.Add(Quad(Palette.BossHealthLost, BarDepth + 0.001f));
            _bar.Add(Quad(Palette.BossHealth, BarDepth + 0.002f));
        }

        // Whole pixels: a bar that slides a third of a pixel at a time breaks the one-pixel-size rule as
        // surely as a fractional camera does.
        var left = MathF.Round(position.X - BarWidth / 2f);
        var top = MathF.Round(position.Y + BarDrop);
        var filled = (int)MathF.Round(BarWidth * fraction);

        Place(_bar[0], new Vector2(left - BarRim, top - BarRim),
            new Vector2(BarWidth + BarRim * 2, BarHeight + BarRim * 2));
        Place(_bar[1], new Vector2(left, top), new Vector2(BarWidth, BarHeight));
        // A zero-width quad would still be one pixel of colour, so an empty bar hides its fill entirely.
        Place(_bar[2], new Vector2(left, top), new Vector2(filled, BarHeight), filled > 0);
    }

    private void HideBar()
    {
        foreach (var part in _bar)
            if (part.IsAlive)
            {
                ref var sprite = ref part.Get<SpriteInfoComponent>();
                sprite.Size = Vector2.Zero;
            }
    }

    private Entity Quad(Color colour, float depth)
    {
        var entity = _world.CreateEntity();
        entity.Set(new EntityInfoComponent("BossLifebar"));
        entity.Set(new TransformComponent(Vector2.Zero));
        entity.Set(new SpriteInfoComponent
        {
            SpriteSheet = _pixel,
            Source = new Rectangle(0, 0, 1, 1),
            Size = Vector2.Zero,
            Origin = Vector2.Zero,
            Color = colour,
            Target = RenderTargetID.Main,
            LayerDepth = depth,
        });
        entity.Set(new DrawComponent { Type = DrawElementType.Sprite, Target = RenderTargetID.Main });
        return entity;
    }

    private static void Place(Entity entity, Vector2 topLeft, Vector2 size, bool shown = true)
    {
        if (!entity.IsAlive) return;
        ref var transform = ref entity.Get<TransformComponent>();
        transform.Position = topLeft;
        ref var sprite = ref entity.Get<SpriteInfoComponent>();
        sprite.Size = shown ? size : Vector2.Zero;
    }

    private void Clear()
    {
        if (_boss.Boss.IsAlive) _boss.Boss.Dispose();
        _boss.Reset();
        foreach (var part in _bar)
            if (part.IsAlive) part.Dispose();
        _bar.Clear();
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _players.Dispose();
    }
}
