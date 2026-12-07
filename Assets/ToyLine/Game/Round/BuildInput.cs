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
    /// In 3D (M1.5-D3) a toy is picked by its model first and only then by the cell under the pointer, so pointing at a
    /// toy's head picks the toy, not the cell behind it. A dragged toy is held where it was grabbed, lifted over the
    /// table, and goes to the cell under it: a click on a toy leaves it where it is.
    /// </summary>
    public sealed class BuildInput
    {
        public enum DragKind { None, Part, Toy }

        /// <summary>What the pointer is over, as the mouse rules see it.</summary>
        public enum TargetKind { None, Part, Toy, Frame, Bin, Cell }

        public struct Target
        {
            public TargetKind Kind;
            /// <summary>A belt part's instance, a toy's id or a frame's index.</summary>
            public int Id;
            /// <summary>Whose frame.</summary>
            public int Owner;
            public int X;
            public int Y;

            public static readonly Target None = new Target { Kind = TargetKind.None, Id = -1, Owner = -1, X = -1, Y = -1 };
        }

        private readonly RoundScreen _screen;
        /// <summary>From the toy's middle to where the pointer grabbed it, at <see cref="HandView.LiftHeight"/>.</summary>
        private Vector3 _grabOffset;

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
                var toy = Run.FindToy(ToyUnder(screen));
                if (toy != null && toy.Owner == Me)
                {
                    Dragging = DragKind.Toy;
                    DraggedToy = toy.ToyId;
                    Vector3 grabbed;
                    _grabOffset = Vector3.zero;
                    if (RoundWorld.OnPlane(Camera.ScreenPointToRay(screen), HandView.LiftHeight, out grabbed))
                    {
                        _grabOffset = grabbed - _screen.World.CellPoint(toy.X, toy.Y);
                        _grabOffset.y = 0f;
                    }
                }
                return;
            }
            // A part is in hand: a click on a target places it; a click on the belt is refused (the hand is full).
            int other = _screen.Belt.PartAt(screen, Camera);
            if (other != 0)
            {
                Send(Command.Grab(Me, other));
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

        /// <summary>
        /// What a press or a release here would act on: while dragging a toy, the bin or the cell it would go to; with a
        /// part in hand, a frame, the bin or a toy to merge into; with an empty hand, a belt part or a toy (a frame too,
        /// to read what is on it).
        /// </summary>
        public Target TargetAt(Vector2 screen)
        {
            var target = Target.None;
            if (Run.Phase != Phase.Build) return target;
            int x, y;
            if (Dragging == DragKind.Toy)
            {
                if (_screen.Bench.OverBin(screen, Camera)) target.Kind = TargetKind.Bin;
                else if (DragCell(screen, out x, out y))
                {
                    target.Kind = TargetKind.Cell;
                    target.X = x;
                    target.Y = y;
                }
                return target;
            }
            int owner;
            int frame = _screen.Bench.FrameAt(screen, Camera, out owner);
            if (frame >= 0)
            {
                target.Kind = TargetKind.Frame;
                target.Id = frame;
                target.Owner = owner;
                return target;
            }
            if (!Session.Hand.IsEmpty && _screen.Bench.OverBin(screen, Camera))
            {
                target.Kind = TargetKind.Bin;
                return target;
            }
            int part = _screen.Belt.PartAt(screen, Camera);
            if (part != 0)
            {
                target.Kind = TargetKind.Part;
                target.Id = part;
                return target;
            }
            var toy = Run.FindToy(ToyUnder(screen));
            if (toy != null)
            {
                target.Kind = TargetKind.Toy;
                target.Id = toy.ToyId;
                target.X = toy.X;
                target.Y = toy.Y;
            }
            return target;
        }

        /// <summary>Where the dragged toy is drawn for a pointer at <paramref name="screen"/>: lifted, held where it was grabbed.</summary>
        public bool DragPosition(Vector2 screen, out Vector3 position)
        {
            Vector3 point;
            position = Vector3.zero;
            if (!RoundWorld.OnPlane(Camera.ScreenPointToRay(screen), HandView.LiftHeight, out point)) return false;
            position = point - _grabOffset;
            return true;
        }

        /// <summary>The cell under the dragged toy.</summary>
        private bool DragCell(Vector2 screen, out int x, out int y)
        {
            Vector3 position;
            x = y = -1;
            return DragPosition(screen, out position) && _screen.World.CellOf(position, out x, out y);
        }

        /// <summary>The toy under a screen point, by its model first and then by the cell; −1 for none.</summary>
        public int ToyUnder(Vector2 screen)
        {
            int id = _screen.Table.ToyAt(screen, Camera);
            if (id >= 0) return id;
            int x, y;
            if (!_screen.Table.CellAt(screen, Camera, out x, out y)) return -1;
            var toy = Run.ToyAt(x, y);
            return toy != null ? toy.ToyId : -1;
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
            int toy = ToyUnder(screen);
            if (toy >= 0) Send(Command.PlaceOnToy(Me, toy));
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
            if (!DragCell(screen, out x, out y)) return;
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
