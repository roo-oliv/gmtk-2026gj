using DefaultEcs;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Gameplay.Message;

/// <summary>"A chest was just unlocked" — published by <c>ChestSystem</c> as the unlock animation starts,
/// so the sound lands with the lock breaking rather than with the menu that follows it.</summary>
/// <param name="Chest">The chest entity, so a listener can follow its unlock ANIMATION instead of guessing
/// at its timing — <c>SoundEffectsSystem</c> waits for that sprite's real <c>FrameIndex</c> to reach
/// <c>ChestSprites.OpenSoundFrame</c> before starting the opening sound. Carrying the entity is what makes
/// that possible without a second clock running alongside the animator's.</param>
public readonly record struct ChestOpened(Vector2 Position, char Tier, Entity Chest);

/// <summary>"This item just landed in her bag." Published by both grant sites (<c>ChestSystem</c> and
/// <c>DroppedItemSystem</c>) and answered by <c>InventoryMenuSystem</c>, which blinks that slot and opens its
/// tooltip unprompted.
///
/// <para>Carries the item rather than a slot index because there is no slot yet: duplicates stack, so the
/// panel decides where a copy lands, and it does that after this. Matching by NAME is what makes "the item
/// that just arrived" survive the grid being re-laid out around it.</para>
/// </summary>
public readonly record struct ItemGranted(ItemDef Item);
