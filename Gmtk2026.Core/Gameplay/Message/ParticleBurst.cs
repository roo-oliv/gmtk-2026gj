using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Message;

/// <summary>
/// "Throw a handful of coloured specks from here." Published by anything that wants a small,
/// throwaway impact effect — smashing a body is the first one — and answered by
/// <c>ParticleBurstSystem</c>.
///
/// <para>The colour is the caller's business: a burst is meant to be the same colour as whatever it
/// came off, so the effect reads as that thing coming apart rather than as a generic puff.</para>
/// </summary>
public readonly record struct ParticleBurst(
    Vector2 Position,
    Color Color,
    int Count = 12,
    float Speed = 95f,
    float Seconds = 0.32f,
    float Size = 2f);
