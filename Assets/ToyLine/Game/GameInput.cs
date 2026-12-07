using System;
using UnityEngine.InputSystem;

namespace ToyLine.Game
{
    /// <summary>
    /// Keyboard shortcuts. The mouse is the main control (brief §4); for now only Esc = pause.
    /// Gamepad bindings come later.
    /// </summary>
    public sealed class GameInput : IDisposable
    {
        public readonly InputAction Pause;

        public GameInput()
        {
            Pause = Button("Pause", "<Keyboard>/escape");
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
            foreach (var action in new[] { Pause })
            {
                action.Disable();
                action.Dispose();
            }
        }
    }
}
