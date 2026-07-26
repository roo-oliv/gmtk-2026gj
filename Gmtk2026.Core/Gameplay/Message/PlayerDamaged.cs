using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Message;

/// <summary>
/// "The player just took a hit." Published wherever damage lands — an enemy's touch
/// (<c>EnemyContactSystem</c>) or a hazard (<c>HazardResponseSystem</c>) — and answered by the feedback
/// systems: <c>CameraShakeSystem</c> jolts the view and <c>SoundEffectsSystem</c> plays the hurt sound.
///
/// <para>It exists as a MESSAGE because damage has two sources and its consequences are presentational:
/// without it, every future bit of hit feedback would have to be added to both damage sites and neither
/// site would have any business knowing about cameras or audio.</para>
/// </summary>
public readonly record struct PlayerDamaged(Vector2 Position, float Amount);
