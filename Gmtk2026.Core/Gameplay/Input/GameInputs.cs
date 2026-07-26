using MonoDreams.Input;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Input;

/// <summary>Concrete per-action input state (the engine's <see cref="AInputState"/> is abstract).</summary>
public sealed class InputAction(float buffer = 0) : AInputState(buffer);

/// <summary>
/// The game's action surface, updated once per frame by <c>GameInputSystem</c> and read by the
/// gameplay systems. Movement keys double as the hook's / slash's vertical aim.
/// </summary>
public sealed class GameInputs
{
    public readonly InputAction Left = new();
    public readonly InputAction Right = new();
    public readonly InputAction Up = new();
    public readonly InputAction Down = new();
    public readonly InputAction Jump = new();
    public readonly InputAction Attack = new();
    public readonly InputAction Interact = new();
    public readonly InputAction Reset = new();
    public readonly InputAction TimerToggle = new();

    /// <summary>HELD to burn flames into hearts (<c>FlameHealSystem</c>). Read with
    /// <c>Pressed()</c>, never <c>JustPressed()</c> — the whole interaction is the hold. H and Z both drive
    /// this ONE action: the heal's movement/attack locks all read <c>HealFeedback.Consuming</c>, so an
    /// alternate binding belongs in <c>GameInputSystem</c>'s OR and never as a second action.</summary>
    public readonly InputAction Heal = new();

    // The pause menu: one action per PAGE rather than one "open menu" action, because every page has
    // its own key and pressing it goes straight there — opening if closed, switching if open on
    // another page, closing if already on that page. MenuClose (Esc) only ever closes.
    public readonly InputAction MenuMap = new();
    public readonly InputAction Inventory = new();
    public readonly InputAction MenuControls = new();
    public readonly InputAction MenuClose = new();

    /// <summary>ENTER — "yes" in a confirmation. Its own action rather than reusing Interact, because a
    /// dialog that answers itself to the same key that opens chests is a dialog you dismiss by accident.</summary>
    public readonly InputAction Confirm = new();

    /// <summary>Step between menu tabs with the arrow keys. Separate from <see cref="Left"/>/
    /// <see cref="Right"/> (which are A/D *and* the arrows) so tab stepping is the ARROWS only, and
    /// walking keys never quietly double as UI navigation.</summary>
    public readonly InputAction MenuPrev = new();
    public readonly InputAction MenuNext = new();

    /// <summary>-1 / 0 / +1 from the held horizontal keys.</summary>
    public int HorizontalAxis(GameState state) =>
        (Right.Pressed(state) ? 1 : 0) - (Left.Pressed(state) ? 1 : 0);

    /// <summary>-1 / 0 / +1 from the held vertical keys (screen Y grows downward).</summary>
    public int VerticalAxis(GameState state) =>
        (Down.Pressed(state) ? 1 : 0) - (Up.Pressed(state) ? 1 : 0);
}
