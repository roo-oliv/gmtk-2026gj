using System;
using DefaultEcs.System;
using Microsoft.Xna.Framework.Input;
using Gmtk2026.Gameplay.Input;
using MonoDreams.State;

namespace Gmtk2026.Gameplay.Systems;

/// <summary>
/// Polls keyboard AND mouse into the shared <see cref="GameInputs"/> once per frame (each action's
/// edge state must be updated exactly once, so one system owns both devices). Bindings:
/// A/D or arrows move (with W/S/up/down aiming slashes) · Space jump · J/C/X or left click attack ·
/// E interact (open chests) · H or Z HOLD to heal · R reset · T debug-pause the clock · P/M/Esc map ·
/// I inventory · K controls · Esc close (the menu pages — see <c>MenuOverlaySystem</c>).
/// </summary>
public sealed class GameInputSystem(GameInputs inputs) : ISystem<GameState>
{
    public bool SkipHardwareRead { get; set; }

    public bool IsEnabled { get; set; } = true;

    public void Update(GameState state)
    {
        if (!IsEnabled || SkipHardwareRead) return;

        var keyboard = Keyboard.GetState();
        var mouse = Mouse.GetState();

        inputs.Left.Update(keyboard.IsKeyDown(Keys.A) || keyboard.IsKeyDown(Keys.Left), state);
        inputs.Right.Update(keyboard.IsKeyDown(Keys.D) || keyboard.IsKeyDown(Keys.Right), state);
        inputs.Up.Update(keyboard.IsKeyDown(Keys.W) || keyboard.IsKeyDown(Keys.Up), state);
        inputs.Down.Update(keyboard.IsKeyDown(Keys.S) || keyboard.IsKeyDown(Keys.Down), state);
        inputs.Jump.Update(keyboard.IsKeyDown(Keys.Space), state);
        inputs.Attack.Update(
            mouse.LeftButton == ButtonState.Pressed || keyboard.IsKeyDown(Keys.J)
                || keyboard.IsKeyDown(Keys.C) || keyboard.IsKeyDown(Keys.X),
            state);
        inputs.Interact.Update(keyboard.IsKeyDown(Keys.E), state);
        inputs.Reset.Update(keyboard.IsKeyDown(Keys.R), state);
        inputs.TimerToggle.Update(keyboard.IsKeyDown(Keys.T), state);
        // HELD, not tapped. H used to open the Controls page; healing is a hold and needed a key that is
        // not also a menu toggle, so Controls moved to K and H became the heal. Z is the SAME action, not a
        // second one: everything downstream reads HealFeedback.Consuming, so an alternate binding is an OR
        // here and nothing else changes. Z sits next to X (attack) on QWERTY, which is where a player whose
        // hands are on the left of the keyboard expects it.
        inputs.Heal.Update(keyboard.IsKeyDown(Keys.H) || keyboard.IsKeyDown(Keys.Z), state);

        // Menu pages. Esc is bound BOTH to the map (it opens there, per the spec) and to MenuClose,
        // which wins when the menu is already up — so Esc is always the way out, whatever page shows.
        inputs.MenuMap.Update(
            keyboard.IsKeyDown(Keys.M) || keyboard.IsKeyDown(Keys.P) || keyboard.IsKeyDown(Keys.Escape),
            state);
        // NO TAB BINDING. Tab is a browser shortcut (it moves focus out of the canvas), so on the web
        // build it would take the player out of the game instead of opening the inventory.
        inputs.Inventory.Update(keyboard.IsKeyDown(Keys.I), state);
        inputs.MenuControls.Update(keyboard.IsKeyDown(Keys.K), state);
        inputs.MenuClose.Update(keyboard.IsKeyDown(Keys.Escape), state);
        inputs.Confirm.Update(keyboard.IsKeyDown(Keys.Enter), state);
        inputs.MenuPrev.Update(keyboard.IsKeyDown(Keys.Left), state);
        inputs.MenuNext.Update(keyboard.IsKeyDown(Keys.Right), state);
    }

    public void Dispose() => GC.SuppressFinalize(this);
}
