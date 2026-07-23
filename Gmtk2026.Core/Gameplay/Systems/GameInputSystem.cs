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
/// E interact (open chests) · Tab/I inventory · R reset · T debug-pause the clock.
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
        inputs.Inventory.Update(keyboard.IsKeyDown(Keys.Tab) || keyboard.IsKeyDown(Keys.I), state);
        inputs.Reset.Update(keyboard.IsKeyDown(Keys.R), state);
        inputs.TimerToggle.Update(keyboard.IsKeyDown(Keys.T), state);
    }

    public void Dispose() => GC.SuppressFinalize(this);
}
