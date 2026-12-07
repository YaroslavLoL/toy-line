using System;
using UnityEngine.InputSystem;

namespace ToyLine.Game
{
    /// <summary>
    /// Keyboard shortcuts. The mouse is the main control (brief §4); Esc = pause (solo) or the menu (online), Space = Ready.
    /// Gamepad bindings come later.
    /// </summary>
    public sealed class GameInput : IDisposable
    {
        public readonly InputAction Pause;
        /// <summary>Space: Ready / Not Ready in Build.</summary>
        public readonly InputAction Ready;

        public GameInput()
        {
            Pause = Button("Pause", "<Keyboard>/escape");
            Ready = Button("Ready", "<Keyboard>/space");
        }

        private static InputAction Button(string name, params string[] bindings)
        {
            var action = new InputAction(name, InputActionType.Button);
            foreach (var path in bindings) action.AddBinding(path);
            action.Enable();
            return action;
        }

        public void Dispose()
        {
            foreach (var action in new[] { Pause, Ready })
            {
                action.Disable();
                action.Dispose();
            }
        }
    }
}
