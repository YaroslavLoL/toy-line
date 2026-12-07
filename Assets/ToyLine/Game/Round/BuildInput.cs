using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// Mouse rules of Build (M0-T8). Left button: press on a belt part to grab it, drag it and let go over a frame (your
    /// own or a teammate's), a toy (merge) or the bin. Let go anywhere else and the part stays in hand and follows the
    /// cursor; the next click places it. Press on an own toy with an empty hand to drag it to another cell of the team
    /// half (or onto the bin); teammates' toys cannot be moved. Every action goes to the <see cref="GameSession"/>; a
    /// refusal shakes the hand and changes nothing. Online the hand is what the session predicts, so a grab shows at once.
    /// </summary>
    public sealed class BuildInput
    {
        public enum DragKind { None, Part, Toy }

        private readonly RoundScreen _screen;

        public BuildInput(RoundScreen screen) { _screen = screen; }

        public DragKind Dragging { get; private set; }
        /// <summary>The toy being dragged, or −1.</summary>
        public int DraggedToy { get; private set; }
        public CommandResult LastResult { get; private set; }

        private RunSession Run { get { return _screen.Router.Run; } }
        private GameSession Session { get { return _screen.Router.Session; } }
        private Camera Camera { get { return _screen.Router.Canvas.worldCamera; } }
        private int Me { get { return Session.LocalPlayer; } }

        public void Cancel()
        {
            Dragging = DragKind.None;
            DraggedToy = -1;
        }

        public void Press(Vector2 screen)
        {
            if (Run.Phase != Phase.Build) return;
            if (Session.Hand.IsEmpty)
            {
                int part = _screen.Belt.PartAt(screen, Camera);
                if (part != 0)
                {
                    if (Send(Command.Grab(Me, part))) Dragging = DragKind.Part;
                    return;
                }
                int x, y;
                if (_screen.Table.CellAt(screen, Camera, out x, out y))
                {
                    var toy = Run.ToyAt(x, y);
                    if (toy != null && toy.Owner == Me)
                    {
                        Dragging = DragKind.Toy;
                        DraggedToy = toy.ToyId;
                    }
                }
                return;
            }
            // A part is in hand: a click on a target places it; a click on the belt is refused (the hand is full).
            if (_screen.Belt.PartAt(screen, Camera) != 0)
            {
                Send(Command.Grab(Me, _screen.Belt.PartAt(screen, Camera)));
                return;
            }
            Drop(screen);
        }

        public void Release(Vector2 screen)
        {
            var kind = Dragging;
            int toyId = DraggedToy;
            Cancel();
            if (Run.Phase != Phase.Build) return;
            if (kind == DragKind.Part) Drop(screen);
            else if (kind == DragKind.Toy) DropToy(toyId, screen);
        }

        /// <summary>Places the part in hand on whatever is under the point; nothing there keeps it in hand.</summary>
        private void Drop(Vector2 screen)
        {
            if (Session.Hand.IsEmpty) return;
            int owner;
            int frame = _screen.Bench.FrameAt(screen, Camera, out owner);
            if (frame >= 0)
            {
                Send(Command.PlaceOnFrame(Me, owner, frame));
                return;
            }
            if (_screen.Bench.OverBin(screen, Camera))
            {
                Send(Command.Scrap(Me));
                return;
            }
            int x, y;
            if (_screen.Table.CellAt(screen, Camera, out x, out y))
            {
                var toy = Run.ToyAt(x, y);
                if (toy != null) Send(Command.PlaceOnToy(Me, toy.ToyId));
            }
        }

        private void DropToy(int toyId, Vector2 screen)
        {
            if (Run.FindToy(toyId) == null) return;
            if (_screen.Bench.OverBin(screen, Camera))
            {
                Send(Command.ScrapToy(Me, toyId));
                return;
            }
            int x, y;
            if (!_screen.Table.CellAt(screen, Camera, out x, out y)) return;
            var toy = Run.FindToy(toyId);
            if (toy.X == x && toy.Y == y) return; // a click on the toy, not a move
            Send(Command.MoveToy(Me, toyId, x, y));
        }

        /// <summary>Solo and host: the run's answer. Client: refused at once if the predicted hand rules it out, else sent.</summary>
        private bool Send(Command command)
        {
            LastResult = Session.Send(command);
            if (!LastResult.Accepted) _screen.Hand.Shake();
            return LastResult.Accepted;
        }
    }
}
