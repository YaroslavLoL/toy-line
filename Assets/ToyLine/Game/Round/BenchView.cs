using System;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToyLine.Game
{
    /// <summary>
    /// The benches along the players' edge of the table (M1.5-D3). Seat 0, on the left, is the local player's: two frame
    /// stands and the scrap bin. The other seats are the teammates' benches in player order (stands, a strip and a name
    /// in the player's colour, grey and "left" once they quit) or a bare "Free seat". A stand shows the toy being put
    /// together: each part stands where it will be in the toy, an empty slot is a dark placeholder of its shape. Parts
    /// can be put on any frame of a player who is still in the run.
    /// </summary>
    public sealed class BenchView
    {
        public static readonly Slot[] Slots = { Slot.Head, Slot.Body, Slot.Tool };
        private static readonly Color Free = new Color32(84, 86, 94, 255);

        private sealed class Jig
        {
            public GameObject Root;
            public Transform Toy;
            public Renderer Base;
            public readonly GameObject[] Placeholders = new GameObject[3];
            public readonly GameObject[] Parts = new GameObject[3];
            public readonly PartStack[] Stacks = new PartStack[3];
            public readonly string[] Texts = new string[3];
        }

        private sealed class Seat
        {
            public Renderer Strip;
            public Jig[] Jigs;
            public TextMeshProUGUI Title;
            public TextMeshProUGUI Free;
            public int Player = -1;
            public Color Color;
        }

        private readonly RoundWorld _world;
        private readonly Camera _camera;
        private readonly RectTransform _ui;
        private readonly int _frameCount;
        private readonly Seat[] _seats;
        private readonly TextMeshProUGUI _binLabel;

        public BenchView(RectTransform ui, RoundWorld world, Camera camera, int frames, int seats)
        {
            _world = world;
            _camera = camera;
            _ui = ui;
            _frameCount = frames;
            _seats = new Seat[seats];
            var root = new GameObject("Benches").transform;
            root.SetParent(world.Root, false);
            var wood = ToyKit.Mat(new Color32(158, 128, 100, 255), 0f, 0.3f);
            for (int s = 0; s < seats; s++)
            {
                var seatRoot = new GameObject("Bench " + (s + 1)).transform;
                seatRoot.SetParent(root, false);
                float cx = world.SeatCenter(s), w = world.SeatWidth(s);
                ToyKit.Piece(seatRoot, PrimitiveType.Cube, new Vector3(cx, RoundWorld.BenchTop * 0.5f, world.BenchZ), new Vector3(w, RoundWorld.BenchTop, RoundWorld.BenchDepth), wood).name = "Top";
                var strip = ToyKit.Piece(seatRoot, PrimitiveType.Cube, new Vector3(cx, RoundWorld.BenchTop * 0.5f + 0.006f, world.BenchZ - RoundWorld.BenchDepth * 0.5f + 0.05f),
                    new Vector3(w + 0.01f, RoundWorld.BenchTop + 0.012f, 0.1f), ToyKit.Mat(Free, 0f, 0.3f));
                strip.name = "Strip";
                var seat = new Seat { Strip = strip.GetComponent<Renderer>(), Jigs = new Jig[frames], Color = Free };
                for (int f = 0; f < frames; f++) seat.Jigs[f] = BuildJig(seatRoot, world.JigPoint(s, f));
                seat.Title = Ui.Label(ui, "Bench " + (s + 1), s == 0 ? Strings.Get("bench.you") : "", Ui.Small, TextAlignmentOptions.Top, Look.Player);
                seat.Title.rectTransform.At(Ui.Center, new Vector2(Mathf.Max(260f, w * 90f), 34f));
                seat.Title.textWrappingMode = TextWrappingModes.NoWrap;
                seat.Title.overflowMode = TextOverflowModes.Ellipsis;
                if (s > 0)
                {
                    seat.Free = Ui.Label(ui, "Free " + (s + 1), Strings.Get("bench.free_seat"), Ui.Small, TextAlignmentOptions.Center, Ui.TextDim);
                    seat.Free.rectTransform.At(Ui.Center, new Vector2(260f, 34f));
                }
                _seats[s] = seat;
                ShowJigs(seat, s == 0);
            }
            _seats[0].Player = 0;
            BuildBin(root, world.BinPoint);
            _binLabel = Ui.Label(ui, "Bin", Strings.Get("bench.bin"), Ui.Small - 4f, TextAlignmentOptions.Top, Ui.TextDim);
            _binLabel.rectTransform.At(Ui.Center, new Vector2(160f, 30f));
        }

        public int Seats { get { return _seats.Length; } }

        /// <summary>Screen point of the local player's frame <paramref name="index"/> (its stand's middle), for tests.</summary>
        public Vector2 FramePoint(int index, Camera camera) { return FramePoint(0, index, camera); }

        public Vector2 FramePoint(int seat, int index, Camera camera) { return RoundWorld.ScreenOf(camera, _world.JigVolume(seat, index).center); }

        public Vector2 BinPoint(Camera camera) { return RoundWorld.ScreenOf(camera, _world.BinVolume.center); }

        /// <summary>The middle of a seat's frame stand on the bench, for the outline under the pointer.</summary>
        public Vector3 FrameCenter(int seat, int frame) { return _world.JigPoint(seat, frame); }

        /// <summary>The local player's slot as text: the part's name and stars, or the slot's name while it is empty.</summary>
        public string SlotText(int frame, Slot slot) { return SlotText(0, frame, slot); }
        public string SlotText(int seat, int frame, Slot slot) { return _seats[seat].Jigs[frame].Texts[(int)slot] ?? SlotName(slot); }

        /// <summary>The model on a slot of a seat's frame, null while it is empty (tests).</summary>
        public GameObject SlotModel(int seat, int frame, Slot slot) { return _seats[seat].Jigs[frame].Parts[(int)slot]; }

        /// <summary>The player at a seat, or −1 for a free seat.</summary>
        public int SeatPlayer(int seat) { return _seats[seat].Player; }
        public string SeatTitle(int seat) { return _seats[seat].Title.text; }

        /// <summary>The seat that shows <paramref name="player"/>'s bench, or −1.</summary>
        public int SeatOf(int player)
        {
            for (int s = 0; s < _seats.Length; s++)
                if (_seats[s].Player == player) return s;
            return -1;
        }

        /// <summary>The local player's bench first, then the others in player order.</summary>
        public void Show(RunSession run, int me, Func<int, string> nameOf)
        {
            int seat = 0;
            Fill(seat++, run, me, me, nameOf);
            for (int p = 0; p < run.PlayerCount && seat < Seats; p++)
                if (p != me) Fill(seat++, run, p, me, nameOf);
            for (; seat < Seats; seat++)
            {
                var s = _seats[seat];
                if (s.Player == -1) continue;
                s.Player = -1;
                s.Title.SetIfChanged("");
                s.Free.gameObject.SetActive(true);
                SetStrip(s, Free);
                ShowJigs(s, false);
            }
            PlaceLabels();
        }

        public void Show(RunSession run, int me) { Show(run, me, p => "Player " + (p + 1)); }

        /// <summary>The local player's frame under a screen point, or −1.</summary>
        public int FrameAt(Vector2 screen, Camera camera)
        {
            var ray = camera.ScreenPointToRay(screen);
            for (int f = 0; f < _frameCount; f++)
                if (_world.JigVolume(0, f).IntersectRay(ray)) return f;
            return -1;
        }

        /// <summary>Any player's frame under a screen point: the frame index (or −1) and whose it is.</summary>
        public int FrameAt(Vector2 screen, Camera camera, out int player)
        {
            var ray = camera.ScreenPointToRay(screen);
            for (int seat = 0; seat < Seats; seat++)
            {
                if (_seats[seat].Player < 0) continue;
                for (int f = 0; f < _frameCount; f++)
                {
                    if (!_world.JigVolume(seat, f).IntersectRay(ray)) continue;
                    player = _seats[seat].Player;
                    return f;
                }
            }
            player = -1;
            return -1;
        }

        public bool OverBin(Vector2 screen, Camera camera)
        {
            return _world.BinVolume.IntersectRay(camera.ScreenPointToRay(screen));
        }

        private void Fill(int index, RunSession run, int player, int me, Func<int, string> nameOf)
        {
            var seat = _seats[index];
            var state = run.Players[player];
            var color = state.Left ? Look.Left : Look.PlayerColor(player);
            if (seat.Player != player)
            {
                seat.Player = player;
                if (seat.Free != null) seat.Free.gameObject.SetActive(false);
                ShowJigs(seat, true);
            }
            string title = player == me ? Strings.Get("bench.you")
                : state.Left ? Strings.Format("bench.teammate_left", nameOf(player))
                : nameOf(player);
            seat.Title.SetIfChanged(title);
            seat.Title.color = color;
            SetStrip(seat, color);

            var frames = state.Frames;
            for (int f = 0; f < _frameCount; f++)
                for (int s = 0; s < Slots.Length; s++)
                    ShowSlot(seat.Jigs[f], Slots[s], frames[f].Get(Slots[s]));
        }

        private void SetStrip(Seat seat, Color color)
        {
            if (seat.Color == color) return;
            seat.Color = color;
            seat.Strip.sharedMaterial = ToyKit.Mat(color, 0f, 0.3f);
            foreach (var jig in seat.Jigs) jig.Base.sharedMaterial = ToyKit.Mat(Color.Lerp(color, new Color32(70, 72, 80, 255), 0.55f), 0.1f, 0.45f);
        }

        private static void ShowSlot(Jig jig, Slot slot, PartStack part)
        {
            int i = (int)slot;
            if (part.Def == jig.Stacks[i].Def && part.Stars == jig.Stacks[i].Stars) return;
            jig.Stacks[i] = part;
            if (jig.Parts[i] != null) Object.Destroy(jig.Parts[i]);
            jig.Parts[i] = ToyKit.PlacePart(part, jig.Toy);
            jig.Placeholders[i].SetActive(part.IsEmpty);
            jig.Texts[i] = part.IsEmpty ? null : Look.Part(part);
        }

        private static void ShowJigs(Seat seat, bool visible)
        {
            foreach (var jig in seat.Jigs)
                if (jig.Root.activeSelf != visible) jig.Root.SetActive(visible);
        }

        /// <summary>Names under the benches and the bin, over their 3D places (the camera may have moved).</summary>
        private void PlaceLabels()
        {
            for (int s = 0; s < _seats.Length; s++)
            {
                var seat = _seats[s];
                Vector2 local;
                var front = new Vector3(_world.SeatCenter(s), 0f, _world.BenchZ - RoundWorld.BenchDepth * 0.5f - 0.04f);
                if (!RoundWorld.LocalOf(_camera, _ui, front, out local)) continue;
                seat.Title.rectTransform.anchoredPosition = local + new Vector2(0f, -18f);
                if (seat.Free != null && seat.Free.gameObject.activeSelf)
                {
                    Vector2 middle;
                    if (RoundWorld.LocalOf(_camera, _ui, new Vector3(_world.SeatCenter(s), RoundWorld.BenchTop, _world.BenchZ), out middle))
                        seat.Free.rectTransform.anchoredPosition = middle;
                }
            }
            Vector2 bin;
            var binFront = _world.BinPoint + new Vector3(0f, -RoundWorld.BenchTop, -RoundWorld.BenchDepth * 0.5f - 0.04f);
            if (RoundWorld.LocalOf(_camera, _ui, binFront, out bin)) _binLabel.rectTransform.anchoredPosition = bin + new Vector2(0f, -18f);
        }

        // ---------------------------------------------------------------- models

        private static Jig BuildJig(Transform parent, Vector3 at)
        {
            var steel = ToyKit.Mat(new Color32(150, 156, 168, 255), 0.6f, 0.55f);
            var plate = ToyKit.Mat(new Color32(78, 82, 92, 255), 0.4f, 0.45f);
            var ghost = ToyKit.Mat(new Color32(58, 60, 68, 255), 0f, 0.15f);
            var root = new GameObject("Frame").transform;
            root.SetParent(parent, false);
            root.localPosition = at;
            ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(0f, 0.02f, 0f), new Vector3(0.92f, 0.04f, 0.92f), plate).name = "Plate";
            ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(0f, 0.04f + 0.48f, 0.4f), new Vector3(0.06f, 0.96f, 0.06f), steel).name = "Post";
            ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(0f, 0.04f + 0.86f, 0.29f), new Vector3(0.05f, 0.05f, 0.24f), steel).name = "Arm";

            var toy = new GameObject("Toy").transform;
            toy.SetParent(root, false);
            toy.localPosition = new Vector3(0f, 0.04f, 0f);
            var jig = new Jig { Root = root.gameObject, Toy = toy };
            jig.Base = ToyKit.AddBase(toy, Free).GetComponent<Renderer>();
            // Dark placeholders in the shape of each slot, where its part will stand.
            var head = ToyKit.SlotPosition(Slot.Head);
            var body = ToyKit.SlotPosition(Slot.Body);
            var tool = ToyKit.SlotPosition(Slot.Tool);
            jig.Placeholders[(int)Slot.Head] = ToyKit.Piece(toy, PrimitiveType.Sphere, head + new Vector3(0f, 0.15f, 0f), new Vector3(0.26f, 0.26f, 0.26f), ghost);
            jig.Placeholders[(int)Slot.Body] = ToyKit.Piece(toy, PrimitiveType.Cylinder, body + new Vector3(0f, 0.2f, 0f), new Vector3(0.3f, 0.4f, 0.3f), ghost);
            jig.Placeholders[(int)Slot.Tool] = ToyKit.Piece(toy, PrimitiveType.Cylinder, tool + new Vector3(0f, 0.15f, 0f), new Vector3(0.05f, 0.3f, 0.05f), ghost);
            foreach (var slot in Slots) jig.Placeholders[(int)slot].name = "Empty " + slot;
            return jig;
        }

        private static void BuildBin(Transform parent, Vector3 at)
        {
            var bin = new GameObject("Bin").transform;
            bin.SetParent(parent, false);
            bin.localPosition = at;
            var wall = ToyKit.Mat(new Color32(92, 106, 96, 255), 0.35f, 0.4f);
            var inside = ToyKit.Mat(new Color32(36, 40, 38, 255), 0f, 0.2f);
            float s = RoundWorld.BinSize, h = RoundWorld.BinHeight, t = 0.05f;
            ToyKit.Piece(bin, PrimitiveType.Cube, new Vector3(0f, 0.02f, 0f), new Vector3(s, 0.04f, s), inside).name = "Bottom";
            ToyKit.Piece(bin, PrimitiveType.Cube, new Vector3(0f, h * 0.5f, -s * 0.5f + t * 0.5f), new Vector3(s, h, t), wall).name = "Front";
            ToyKit.Piece(bin, PrimitiveType.Cube, new Vector3(0f, h * 0.5f, s * 0.5f - t * 0.5f), new Vector3(s, h, t), wall).name = "Back";
            ToyKit.Piece(bin, PrimitiveType.Cube, new Vector3(-s * 0.5f + t * 0.5f, h * 0.5f, 0f), new Vector3(t, h, s - 2f * t), wall).name = "Left";
            ToyKit.Piece(bin, PrimitiveType.Cube, new Vector3(s * 0.5f - t * 0.5f, h * 0.5f, 0f), new Vector3(t, h, s - 2f * t), wall).name = "Right";
        }

        private static string SlotName(Slot slot)
        {
            switch (slot)
            {
                case Slot.Head: return Strings.Get("slot.head");
                case Slot.Body: return Strings.Get("slot.body");
                default: return Strings.Get("slot.tool");
            }
        }

        public static string NameOf(Slot slot) { return SlotName(slot); }
    }
}
