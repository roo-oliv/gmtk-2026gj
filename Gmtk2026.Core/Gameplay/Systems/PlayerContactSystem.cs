using System;
using System.Collections.Generic;
using DefaultEcs;
using DefaultEcs.System;
using Gmtk2026.Gameplay.Component;
using MonoDreams.Message;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Distills the frame's Solid-layer collision messages into the player's contact flags
/// (grounded / wall-left / wall-right). Contact normals point out of the touched collider toward
/// the player: (0,-1) = floor underfoot, (+1,0) = wall on the player's LEFT, (-1,0) = wall on the
/// RIGHT.
///
/// <para>Also records <c>LastSafePosition</c> — the hazard-recovery rewind point (there are no
/// checkpoints): the position on the second consecutive grounded, non-invulnerable frame, so a
/// thorn hit rewinds to solid ground actually stood on, never to a mid-air or freshly-hurt spot.</para>
///
/// <para>Register after collision resolution: messages accumulate during detection (same frame),
/// this Update folds them into state that the movement systems consume next frame.</para>
/// </summary>
public sealed class PlayerContactSystem : ISystem<GameState>
{
    private readonly EntitySet _players;
    private readonly List<CollisionMessage> _messages = [];
    private readonly IDisposable _subscription;

    public bool IsEnabled { get; set; } = true;

    public PlayerContactSystem(World world)
    {
        _players = world.GetEntities().With<PlayerStateComponent>().AsSet();
        _subscription = world.Subscribe<CollisionMessage>(On);
    }

    private void On(in CollisionMessage message)
    {
        // ONE-WAY landings count as ground, or she cannot jump off a plate she is standing on: without this
        // nothing sets Grounded, coyote time expires, and the platform becomes flypaper. The test is shared
        // with the resolver (OneWayRules) precisely so the two cannot disagree about what a landing is.
        if (message.Layer == CollisionLayers.Solid
            || (message.Layer == CollisionLayers.OneWay && OneWayRules.LandingFromAbove(message)))
            _messages.Add(message);
    }

    public void Update(GameState state)
    {
        if (!IsEnabled)
        {
            _messages.Clear();
            return;
        }

        foreach (var player in _players.GetEntities())
        {
            var s = player.Get<PlayerStateComponent>();
            var wasGrounded = s.Grounded;
            s.Grounded = false;
            s.WallLeft = false;
            s.WallRight = false;

            foreach (var m in _messages)
            {
                if (m.BodyA != player) continue;

                if (m.ContactNormal.Y < -0.5f)
                {
                    s.Grounded = true;
                    s.LastGroundedTime = state.TotalTime;
                }
                else if (m.ContactNormal.Y > 0.5f)
                {
                    s.VarJumpTimer = 0; // head bonk ends the jump sustain
                }

                if (m.ContactNormal.X > 0.5f)
                {
                    s.WallLeft = true;
                    s.LastWallTime = state.TotalTime;
                    s.LastWallDir = -1;
                }
                else if (m.ContactNormal.X < -0.5f)
                {
                    s.WallRight = true;
                    s.LastWallTime = state.TotalTime;
                    s.LastWallDir = 1;
                }
            }

            // Hazard-recovery rewind point: two consecutive grounded frames, not mid-grace.
            if (wasGrounded && s.Grounded && s.InvulnTimer <= 0)
                s.LastSafePosition = player.Get<MonoDreams.Component.TransformComponent>().Position;
        }

        _messages.Clear();
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _players.Dispose();
    }
}
