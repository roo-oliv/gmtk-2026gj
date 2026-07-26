using Gmtk2026.Gameplay.Component;

namespace Gmtk2026.Gameplay.Message;

/// <summary>"A flame was just burned in a heal." Published by <c>FlameHealSystem</c> once per flame
/// actually spent — never for one that was mid-burn when the key came up.</summary>
/// <param name="Remaining">Flames left in the stock after this one.</param>
public readonly record struct FlameConsumed(int Remaining);

/// <summary>"A heart was just bought back." Published by <c>FlameHealSystem</c> when a full
/// <c>PlayerTuning.FlamesPerHeart</c> have been burned.</summary>
/// <param name="HeartIndex">Which slot in the heart row filled — the one that flashes.</param>
public readonly record struct HeartRestored(int HeartIndex);

/// <summary>"The heal key was pressed and nothing could happen." Published by <c>FlameHealSystem</c> ONCE
/// per attempt, on the frame the refusal begins.
///
/// <para><b>The edge is the whole reason this message exists.</b> A refusal is a STATE — hold the key with
/// two flames and it is true every frame for as long as you hold — so a listener driven by the state would
/// fire sixty times a second. Publishing only on the transition into it turns "you cannot" into an event
/// that happened once, which is what a sound needs.</para></summary>
/// <param name="Reason">Which refusal it was, so the mix can answer them differently (today only
/// <c>HealFeedback.NeedMoreFlames</c> makes a sound; the full-hearts refusal speaks by shaking).</param>
public readonly record struct HealDenied(HealFeedback Reason);

/// <summary>"The green flames just settled." Published by <c>FlameHealSystem</c> the moment escrowed
/// flames stop being green — either because the heart landed or because the heal was abandoned.
///
/// <para>The row does not need this to REPAINT (it derives green from
/// <c>PlayerStateComponent.FlamesBurned</c>, which the same frame zeroes), but it is the only chance
/// anything has to know WHICH slots those were: one frame later the count is gone. The rising sparks are
/// spawned from it.</para></summary>
/// <param name="FromSlot">First flame-row slot that was green.</param>
/// <param name="Count">How many were.</param>
/// <param name="Fulfilled">True when a heart was bought. Only then do the sparks fly — an abandoned heal
/// loses its flames quietly, and celebrating that would be a lie.</param>
public readonly record struct FlamesSettled(int FromSlot, int Count, bool Fulfilled);
