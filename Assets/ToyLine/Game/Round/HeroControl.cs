using ToyLine.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace ToyLine.Game
{
    /// <summary>
    /// The local player's hands on their hero in a fight (M1.5-A5, plan "Керування в бою"): WASD or the arrows walk,
    /// the mouse aims at a point on the table (at <see cref="ArenaView.AimHeight"/>, the toys' middle, so pointing at
    /// a toy aims at it), the left button uses the tool while held, Space dashes, E winds up a downed teammate while
    /// held. What the keys say becomes an <see cref="Intent"/>, sent as a Steer command whenever it changes; the run
    /// holds it until the next one. A press shorter than a tick (a click, a tap on Space) is held until a tick has
    /// seen it, and a dash is sent for one tick only, so one tap is one dash. A change of aim alone goes at most once
    /// a tick: the log keeps what the fight sees, not every mouse move. Nothing is sent while the hero is on autopilot
    /// or the player has left; the online menu (no pause) lets go of every key. Online, steering waits for A6: the
    /// screen puts the hero on autopilot there.
    /// </summary>
    public sealed class HeroControl
    {
        /// <summary>Aim points are rounded to this many mils.</summary>
        public const int AimStep = 50;

        private readonly RoundWorld _world;
        private ArenaSim _fight;
        private int _attackUntil = -1;
        private int _dashUntil = -1;
        private int _aimSentTick = -1;

        public HeroControl(RoundWorld world)
        {
            _world = world;
        }

        /// <summary>The player steers their hero this frame (it stands, and is not on autopilot).</summary>
        public bool Steering { get; private set; }
        /// <summary>What the keys and mouse said this frame.</summary>
        public Intent Current { get; private set; }
        /// <summary>The pointer is over the table (else the hero aims where it faces).</summary>
        public bool PointerAims { get; private set; }

        public void Frame(RunSession run, GameSession session, GameInput input, Camera camera, bool menuOpen)
        {
            Steering = false;
            var fight = run.Fight;
            if (fight != _fight)
            {
                _fight = fight;
                _attackUntil = _dashUntil = _aimSentTick = -1;
            }
            int me = session.LocalPlayer;
            if (fight == null || run.Phase != Phase.Battle || fight.IsOver || me >= run.PlayerCount) return;
            var player = run.Players[me];
            var hero = fight.HeroOf(me);
            if (player.Left || player.Autopilot || hero == null || hero.Ai || !hero.Standing) return;
            Steering = true;

            int tick = fight.Tick;
            bool overUi = PointerOverUi();
            if (!menuOpen && input.Attack.WasPressedThisFrame() && !overUi) _attackUntil = tick;
            if (!menuOpen && input.Dash.WasPressedThisFrame()) _dashUntil = tick;

            var intent = Intent.Idle;
            Aim(camera, hero, ref intent);
            if (!menuOpen)
            {
                var move = input.Move.ReadValue<Vector2>();
                intent.MoveX = Mathf.RoundToInt(Mathf.Clamp(move.x, -1f, 1f) * 1000f);
                intent.MoveY = Mathf.RoundToInt(Mathf.Clamp(move.y, -1f, 1f) * 1000f);
                intent.Attack = (input.Attack.IsPressed() && !overUi) || tick <= _attackUntil;
                intent.Dash = tick <= _dashUntil;
                intent.Wind = input.Wind.IsPressed();
            }
            Current = intent;

            var held = run.IntentOf(me);
            if (intent.Equals(held)) return;
            bool aimOnly = intent.MoveX == held.MoveX && intent.MoveY == held.MoveY && intent.Attack == held.Attack && intent.Dash == held.Dash && intent.Wind == held.Wind;
            if (aimOnly && tick == _aimSentTick) return;
            if (session.Send(Command.Steer(me, intent)).Accepted) _aimSentTick = tick;
        }

        /// <summary>Where the pointer meets the table at the toys' height, in arena mils (rounded, inside the arena).</summary>
        private void Aim(Camera camera, Fighter hero, ref Intent intent)
        {
            var mouse = Mouse.current;
            Vector3 point;
            var a = _world.Arena;
            PointerAims = mouse != null && camera != null && RoundWorld.OnPlane(camera.ScreenPointToRay(mouse.position.ReadValue()), ArenaView.AimHeight, out point)
                && Inside(point, out intent.AimX, out intent.AimY);
            if (!PointerAims)
            {
                intent.AimX = Mathf.Clamp(hero.X + hero.FaceX, 0, a.Width);
                intent.AimY = Mathf.Clamp(hero.Y + hero.FaceY, 0, a.Depth);
            }
        }

        private bool Inside(Vector3 point, out int x, out int y)
        {
            var a = _world.Arena;
            float fx = (point.x - _world.ArenaLeft) / _world.PerMil;
            float fy = (point.z - _world.ArenaNear) / _world.PerMil;
            x = Mathf.Clamp(Mathf.RoundToInt(fx / AimStep) * AimStep, 0, a.Width);
            y = Mathf.Clamp(Mathf.RoundToInt(fy / AimStep) * AimStep, 0, a.Depth);
            return true;
        }

        private static bool PointerOverUi()
        {
            var events = EventSystem.current;
            return events != null && events.IsPointerOverGameObject();
        }
    }
}
