using System;
using DefaultEcs.System;
using MonoDreams.State;

namespace Gmtk2026.Gameplay;

/// <summary>Which page of the pause menu is showing. Each has a key that opens straight to it, so
/// the menu is never a place you arrive and then have to navigate.</summary>
public enum MenuTab
{
    /// <summary>The world map (P / M / Esc).</summary>
    Map,

    /// <summary>The carried loadout (I / Tab).</summary>
    Inventory,

    /// <summary>The control list (H) — the only place instructions live, now that the HUD's
    /// crammed one-liner is gone.</summary>
    Controls,
}

/// <summary>Shared pause state: the menu freezes the whole world (time included) while the player
/// reads the map or assesses the loadout. Owned by <c>MenuOverlaySystem</c>, which is the one system
/// that both writes these and runs outside the gate they drive.
///
/// <para><see cref="Tab"/> rides alongside <see cref="MenuOpen"/> rather than in a second state object —
/// one open flag, one current page, no way for the two to disagree about whether the menu is up.</para>
///
/// <para><b>Freezing and showing the menu are SEPARATE.</b> Opening a chest freezes the world
/// immediately but must not show the inventory until the unlock animation has played, so
/// <see cref="CeremonySeconds"/> is a freeze with no panel. <see cref="Frozen"/> is what gameplay reads.
/// The split is load-bearing rather than cosmetic: <c>SpriteAnimationSystem</c> is itself pause-gated, so
/// a single flag would have stopped the very animation the menu is waiting on and deadlocked the
/// ceremony — which is why the animation runs during a ceremony (see <see cref="PausableSystem"/>'s
/// <c>runDuringCeremony</c>) and only stops once the panel is actually up.</para></summary>
public sealed class PauseGate
{
    /// <summary>The menu panel is showing (and the world is frozen behind it).</summary>
    public bool MenuOpen;

    public MenuTab Tab = MenuTab.Map;

    /// <summary>Seconds of frozen-world ceremony left with NO panel — the chest unlock playing out.
    /// Ticked down by <c>MenuOverlaySystem</c>, which runs outside every gate.</summary>
    public float CeremonySeconds;

    /// <summary>Whether the ceremony should hand over to the menu when it finishes.</summary>
    public bool OpenMenuAfterCeremony;

    /// <summary>What GAMEPLAY stands still for: the menu, or a ceremony playing in front of it.</summary>
    public bool Frozen => MenuOpen || CeremonySeconds > 0f;

    /// <summary>Freeze the world for <paramref name="seconds"/> without a panel, then open
    /// <paramref name="tab"/>. Used by <c>ChestSystem</c> so the lid finishes swinging before the
    /// inventory covers it.</summary>
    public void BeginCeremony(float seconds, MenuTab tab)
    {
        CeremonySeconds = seconds;
        OpenMenuAfterCeremony = true;
        Tab = tab;
    }
}

/// <summary>The shared HUD status line (center-top, fading): any system writes it via
/// <see cref="Show"/>; <c>RunFlowSystem</c> owns the text entity and the fade.</summary>
public sealed class StatusLine
{
    public string Text = "";
    public float Timer;

    public void Show(string text, float seconds = 2.4f)
    {
        Text = text;
        Timer = seconds;
    }
}

/// <summary>Wraps a gameplay system so it stands still while the world is frozen. The menu itself, the
/// HUD, rendering, and the flow system (reset key) stay live outside the gate.
///
/// <para><paramref name="runDuringCeremony"/> keeps a system alive through a chest's unlock — for
/// PRESENTATION systems only (the sprite animator), so the lid can finish swinging while gameplay is
/// already stopped. It never applies once the panel is up: nothing moves behind an open menu.</para>
/// </summary>
public sealed class PausableSystem(ISystem<GameState> inner, PauseGate gate, bool runDuringCeremony = false)
    : ISystem<GameState>
{
    public bool IsEnabled { get; set; } = true;

    public void Update(GameState state)
    {
        if (!IsEnabled || gate.MenuOpen) return;
        if (!runDuringCeremony && gate.CeremonySeconds > 0f) return;
        inner.Update(state);
    }

    public void Dispose()
    {
        inner.Dispose();
        GC.SuppressFinalize(this);
    }
}
