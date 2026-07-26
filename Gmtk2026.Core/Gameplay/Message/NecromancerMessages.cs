using DefaultEcs;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Message;

/// <summary>"A blow landed on the Necromancer." Separate from <c>EnemyStruck</c> because he pays no coins
/// and leaves no body per hit — what a hit on him does is reset his regeneration clock and move a bar.</summary>
public readonly record struct NecromancerStruck(Vector2 Position, float Damage);

/// <summary>"The Necromancer is down." The world is about to be rebuilt one world deeper.</summary>
public readonly record struct NecromancerDefeated(Vector2 Position);

/// <summary>
/// "Cast the COUNTDOWN SPELL." Freezes the world, lerps the camera onto him, plays the spellcast strip, and
/// — only when <see cref="ShowDialog"/> — puts the premise on screen with a button to dismiss.
///
/// <para><see cref="ShowDialog"/> is false for every cast after a world's first: the enemy cull still wants
/// its beat of held time and its cut to the caster (that is when the counter walks down), but a player who
/// has read the paragraph should not be made to dismiss it every hundred seconds.</para>
/// </summary>
public readonly record struct CountdownSpellCast(bool ShowDialog);

/// <summary>"The spell ceremony has finished" — the camera goes back to the player and the clock starts.</summary>
public readonly record struct CountdownSpellFinished;

/// <summary>"Point the camera at this entity instead of the player", or at nothing to hand it back.
///
/// <para>A message rather than a field on the follow system so the boss, the ceremony and anything later
/// (a chest reveal, a death cam) all retarget the same way, and the camera keeps owning its own lerp.</para>
/// </summary>
public readonly record struct CameraTarget(Entity Target, bool Release = false);

/// <summary>"A new world has been entered." Published after the regeneration that follows a defeat, so the
/// scaling systems and the HUD can re-derive.</summary>
public readonly record struct WorldAdvanced(int Index);

/// <summary>"Put the Necromancer here." Published by <c>WorldGenSystem</c> from the boss room's marker and
/// answered by <c>NecromancerSystem</c>, which owns what he is made of.
///
/// <para>Like the tutorial's props, this is handed out AFTER the rebuild's <c>RunReset</c> — the systems
/// that own spawned things sweep on a reset, and building before it means building something that is about
/// to be swept.</para>
/// </summary>
public readonly record struct NecromancerRequest(Vector2 Position);
