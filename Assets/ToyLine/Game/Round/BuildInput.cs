using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// Mouse rules of Build (M0-T8). Left button: press on a belt part to grab it, drag it and let go over a frame (your
    /// own or a teammate's), a toy (merge) or the bin. Let go anywhere else and the part stays in hand and follows the
    /// cursor; the next click places it. A part dropped on your own frame or toy over another part of its slot swaps
    /// them (the old part comes to hand). Press on an own toy with an empty hand to drag it onto the bin (scrap); let go
    /// anywhere else and it goes back: toys stand in formation (M1.5-A4) and are not moved. Every action goes to the
    /// <see cref="GameSession"/>; a refusal shakes the hand and changes nothing. Online the hand is what the session
    /// predicts, so a grab shows at once. In 3D (M1.5-D3) a toy is picked by its model; a dragged toy is held where it
    /// was grabbed, lifted over the table.
    /// </summary>
    public sealed class BuildInput
    {
        public enum DragKind { None, Part, Toy }

        /// <summary>What the pointer is over, as the mouse rules see it.</summary>
        public enum TargetKind { None, Part, Toy, Frame, Bin }

        public struct Target
        {
            public TargetKind Kind;
            /// <summary>A belt part's instance, a toy's id or a frame's index.</summary>
            public int Id;
            /// <summary>Whose frame.</summary>
            public int Owner;

            public static readonly Target None = new Target { Kind = TargetKind.None, Id = -1, Owner = -1 };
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
                var model = toy != null && toy.Owner == Me ? _screen.Table.ToyModelOf(toy.ToyId) : null;
                if (model != null)
                {
                    Dragging = DragKind.Toy;
                    DraggedToy = toy.ToyId;
                    Vector3 grabbed;
                    _grabOffset = Vector3.zero;
                    if (RoundWorld.OnPlane(Camera.ScreenPointToRay(screen), HandView.LiftHeight, out grabbed))
                    {
                        _grabOffset = grabbed - model.transform.localPosition;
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
            else if (kind == DragKind.Toy && Run.FindToy(toyId) != null && _screen.Bench.OverBin(screen, Camera)) Send(Command.ScrapToy(Me, toyId));
        }

        /// <summary>
        /// What a press or a release here would act on: while dragging a toy, the bin; with a part in hand, a frame, the
        /// bin or a toy to put it on; with an empty hand, a belt part or a toy (a frame too, to read what is on it).
        /// </summary>
        public Target TargetAt(Vector2 screen)
        {
            var target = Target.None;
            if (Run.Phase != Phase.Build) return target;
            if (Dragging == DragKind.Toy)
            {
                if (_screen.Bench.OverBin(screen, Camera)) target.Kind = TargetKind.Bin;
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

        /// <summary>The toy whose model is under a screen point; −1 for none.</summary>
        public int ToyUnder(Vector2 screen)
        {
            return _screen.Table.ToyAt(screen, Camera);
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

        /// <summary>Solo and host: the run's answer. Client: refused at once if the predicted hand rules it out, else sent.</summary>
        private bool Send(Command command)
        {
            LastResult = Session.Send(command);
            if (!LastResult.Accepted) _screen.Hand.Shake();
            return LastResult.Accepted;
        }
    }
}
