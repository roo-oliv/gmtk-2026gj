using Microsoft.Xna.Framework;
using MonoDreams.Component.Draw;

namespace Gmtk2026.Gameplay.Message;

/// <summary>
/// "Throw a handful of coloured specks from here." Published by anything that wants a small,
/// throwaway impact effect — smashing a body is the first one — and answered by
/// <c>ParticleBurstSystem</c>.
///
/// <para>The colour is the caller's business: a burst is meant to be the same colour as whatever it
/// came off, so the effect reads as that thing coming apart rather than as a generic puff.</para>
/// </summary>
/// <param name="Along">
/// Non-zero switches the burst from a radial FAN to a LINE: specks spread along this vector (centred on
/// <paramref name="Position"/>, so it spans ±Along/2) and fly roughly along it instead of outward in a
/// ring. It is the vector from one end of the streak to the other, so its tilt is the streak's tilt —
/// which is how the attack spark gets its "higher near the player, lower near the enemy" slant.
/// </param>
/// <param name="GravityScale">
/// Multiplier on the system's fall. 1 is DEBRIS — bone chips off a smashed body should drop. Near 0 is a
/// SPARK: a hot fleck off a cut travels where it was thrown and is gone before gravity has any say, and at
/// full gravity the same burst reads as water sprinkling off the impact instead.
/// </param>
/// <param name="Drag">
/// Per-second velocity decay. 0 coasts (debris keeps its throw). A high value makes specks shoot out and
/// stop, which — with a high <paramref name="Speed"/> — is the shape of a spark: fast streak, quick arrest,
/// no arc.
/// </param>
/// <param name="Target">
/// Which render target the specks live on. <c>Main</c> (the default) is world space — the burst position is
/// a world position and the camera carries it. <c>HUD</c> is screen space at the virtual resolution, for a
/// burst that belongs to a widget rather than to the world; those specks must declare their own visibility,
/// which the system handles. Adding a target beat writing a second particle system, the same call the
/// <paramref name="Along"/> line mode made.
/// </param>
public readonly record struct ParticleBurst(
    Vector2 Position,
    Color Color,
    int Count = 12,
    float Speed = 95f,
    float Seconds = 0.32f,
    float Size = 2f,
    Vector2 Along = default,
    float GravityScale = 1f,
    float Drag = 0f,
    RenderTargetID Target = RenderTargetID.Main);
