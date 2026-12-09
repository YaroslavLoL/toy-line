using System;
using UnityEngine.InputSystem;

namespace ToyLine.Game
{
    /// <summary>
    /// Keyboard and mouse actions. Build: the mouse is the main control (brief §4), Space = Ready. The fight (M1.5-A5):
    /// WASD or the arrows walk the hero, the mouse aims (a point on the table), the left button uses the tool (held),
    /// Space dashes, E winds up a downed teammate (held). Esc = pause (solo) or the menu (online). Gamepad bindings come later (M3).
    /// </summary>
    public sealed class GameInput : IDisposable
    {
        public readonly InputAction Pause;
        /// <summary>Space: Ready / Not Ready in Build.</summary>
        public readonly InputAction Ready;
        /// <summary>WASD and the arrows: −1..1 on both axes, up = away from the players.</summary>
        public readonly InputAction Move;
        /// <summary>Left mouse button: use the tool.</summary>
        public readonly InputAction Attack;
        /// <summary>Space: dash.</summary>
        public readonly InputAction Dash;
        /// <summary>E: wind up a downed teammate.</summary>
        public readonly InputAction Wind;

        public GameInput()
        {
            Pause = Button("Pause", "<Keyboard>/escape");
            Ready = Button("Ready", "<Keyboard>/space");
            Move = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
            Move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            Move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow").With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            Move.Enable();
            Attack = Button("Attack", "<Mouse>/leftButton");
            Dash = Button("Dash", "<Keyboard>/space");
            Wind = Button("Wind", "<Keyboard>/e");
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
            foreach (var action in new[] { Pause, Ready, Move, Attack, Dash, Wind })
            {
                action.Disable();
                action.Dispose();
            }
        }
    }
}
