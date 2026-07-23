using System;
using DefaultEcs.System;
using MonoDreams.State;

namespace Gmtk2026.Gameplay;

/// <summary>Shared pause flag: the inventory/map menu freezes the whole world (time included)
/// while the player calmly assesses the loadout. Owned by <c>InventoryMenuSystem</c>.</summary>
public sealed class PauseGate
{
    public bool MenuOpen;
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

/// <summary>Wraps a gameplay system so it stands still while the menu is open. The menu itself,
/// the HUD, rendering, and the flow system (reset key) stay live outside the gate.</summary>
public sealed class PausableSystem(ISystem<GameState> inner, PauseGate gate) : ISystem<GameState>
{
    public bool IsEnabled { get; set; } = true;

    public void Update(GameState state)
    {
        if (!IsEnabled || gate.MenuOpen) return;
        inner.Update(state);
    }

    public void Dispose()
    {
        inner.Dispose();
        GC.SuppressFinalize(this);
    }
}
