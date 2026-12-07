using ToyLine.Core;
using TMPro;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// The benches along the bottom: the local player's (2 frames with Head / Body / Tool slots and a scrap bin) and
    /// room for the 3 teammates of M1, left empty in M0.
    /// </summary>
    public sealed class BenchView
    {
        public const float SlotW = 130f;
        public const float SlotH = 62f;
        public const float SlotGap = 6f;
        public const float Pad = 14f;
        public const float TitleH = 34f;
        public const float BinW = 110f;
        public static readonly Slot[] Slots = { Slot.Head, Slot.Body, Slot.Tool };

        private readonly RectTransform[] _frames;
        private readonly Tile[,] _slots;

        public BenchView(RectTransform parent, int frames, int seats, float bottom)
        {
            float zoneW = Pad + frames * (SlotW + Pad) + BinW + Pad;
            float frameH = Slots.Length * SlotH + (Slots.Length - 1) * SlotGap;
            float zoneH = Pad + TitleH + frameH + Pad;
            Root = Ui.Rect(parent, "Benches").At(new Vector2(0.5f, 0f), new Vector2(seats * zoneW + (seats - 1) * Pad, zoneH), new Vector2(0f, bottom));

            var mine = Ui.Panel(Root, "Bench 1", Ui.Surface).rectTransform.At(new Vector2(0f, 1f), new Vector2(zoneW, zoneH));
            var title = Ui.Label(mine, "Title", Strings.Get("bench.you"), Ui.Small, TextAlignmentOptions.MidlineLeft, Look.Player);
            title.rectTransform.At(new Vector2(0f, 1f), new Vector2(zoneW - 2f * Pad, TitleH), new Vector2(Pad, -Pad + 4f));

            _frames = new RectTransform[frames];
            _slots = new Tile[frames, Slots.Length];
            for (int f = 0; f < frames; f++)
            {
                var frame = Ui.Rect(mine, "Frame " + (f + 1)).At(new Vector2(0f, 1f), new Vector2(SlotW, frameH), new Vector2(Pad + f * (SlotW + Pad), -Pad - TitleH));
                _frames[f] = frame;
                for (int s = 0; s < Slots.Length; s++)
                {
                    var tile = new Tile(frame, Slots[s].ToString());
                    tile.Root.At(new Vector2(0f, 1f), new Vector2(SlotW, SlotH), new Vector2(0f, -s * (SlotH + SlotGap)));
                    _slots[f, s] = tile;
                }
            }

            Bin = Ui.Panel(mine, "Bin", Look.Slot).rectTransform.At(new Vector2(0f, 1f), new Vector2(BinW, frameH), new Vector2(Pad + frames * (SlotW + Pad), -Pad - TitleH));
            Ui.Label(Bin, "Label", Strings.Get("bench.bin"), Ui.Small, TextAlignmentOptions.Center, Ui.TextDim).rectTransform.Stretch(4f, 4f, 4f, 4f);

            for (int seat = 1; seat < seats; seat++)
            {
                var free = Ui.Panel(Root, "Bench " + (seat + 1), Ui.SurfaceDark).rectTransform
                    .At(new Vector2(0f, 1f), new Vector2(zoneW, zoneH), new Vector2(seat * (zoneW + Pad), 0f));
                Ui.Label(free, "Label", Strings.Get("bench.free_seat"), Ui.Small, TextAlignmentOptions.Center, Ui.TextDim).rectTransform.Stretch();
            }
        }

        public RectTransform Root { get; private set; }
        public RectTransform Bin { get; private set; }
        public RectTransform Frame(int index) { return _frames[index]; }
        public string SlotText(int frame, Slot slot) { return _slots[frame, (int)slot].Label.text; }

        public void Show(RunSession run, int me)
        {
            var frames = run.Players[me].Frames;
            for (int f = 0; f < _frames.Length; f++)
                for (int s = 0; s < Slots.Length; s++)
                {
                    var part = frames[f].Get(Slots[s]);
                    var tile = _slots[f, s];
                    if (part.IsEmpty) tile.Set("<color=" + Look.Hex(Ui.TextDim) + ">" + SlotName(Slots[s]) + "</color>", Look.Slot, Look.Slot);
                    else tile.Set(Look.Part(part), Look.Tile, Look.Family(part.Def.Family));
                }
        }

        /// <summary>The local player's frame under a screen point, or −1.</summary>
        public int FrameAt(Vector2 screen, Camera camera)
        {
            for (int f = 0; f < _frames.Length; f++)
                if (RectTransformUtility.RectangleContainsScreenPoint(_frames[f], screen, camera)) return f;
            return -1;
        }

        public bool OverBin(Vector2 screen, Camera camera)
        {
            return RectTransformUtility.RectangleContainsScreenPoint(Bin, screen, camera);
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
    }
}
