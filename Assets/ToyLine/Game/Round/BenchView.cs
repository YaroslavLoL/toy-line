using System;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// The benches along the bottom. Seat 0 is the local player's: two frames with Head / Body / Tool slots and the scrap
    /// bin. The other seats are the teammates' benches in player order (name and frames in their color, grey and "left"
    /// once they quit) or "Free seat". Parts can be put on any frame of a player who is still in the run.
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

        private readonly int _frameCount;
        private readonly Image[] _panels;
        private readonly TextMeshProUGUI[] _titles;
        private readonly TextMeshProUGUI[] _free;
        private readonly RectTransform[,] _frames;
        private readonly Tile[,,] _slots;
        private readonly int[] _seatPlayer;

        public BenchView(RectTransform parent, int frames, int seats, float bottom)
        {
            _frameCount = frames;
            float zoneW = Pad + frames * (SlotW + Pad) + BinW + Pad;
            float frameH = Slots.Length * SlotH + (Slots.Length - 1) * SlotGap;
            float zoneH = Pad + TitleH + frameH + Pad;
            Root = Ui.Rect(parent, "Benches").At(new Vector2(0.5f, 0f), new Vector2(seats * zoneW + (seats - 1) * Pad, zoneH), new Vector2(0f, bottom));

            _panels = new Image[seats];
            _titles = new TextMeshProUGUI[seats];
            _free = new TextMeshProUGUI[seats];
            _frames = new RectTransform[seats, frames];
            _slots = new Tile[seats, frames, Slots.Length];
            _seatPlayer = new int[seats];
            for (int seat = 0; seat < seats; seat++)
            {
                var zone = Ui.Panel(Root, "Bench " + (seat + 1), seat == 0 ? Ui.Surface : Ui.SurfaceDark);
                _panels[seat] = zone;
                var rect = zone.rectTransform.At(new Vector2(0f, 1f), new Vector2(zoneW, zoneH), new Vector2(seat * (zoneW + Pad), 0f));
                var title = Ui.Label(rect, "Title", seat == 0 ? Strings.Get("bench.you") : "", Ui.Small, TextAlignmentOptions.MidlineLeft, Look.Player);
                title.rectTransform.At(new Vector2(0f, 1f), new Vector2(zoneW - 2f * Pad, TitleH), new Vector2(Pad, -Pad + 4f));
                _titles[seat] = title;
                for (int f = 0; f < frames; f++)
                {
                    var frame = Ui.Rect(rect, "Frame " + (f + 1)).At(new Vector2(0f, 1f), new Vector2(SlotW, frameH), new Vector2(Pad + f * (SlotW + Pad), -Pad - TitleH));
                    _frames[seat, f] = frame;
                    for (int s = 0; s < Slots.Length; s++)
                    {
                        var tile = new Tile(frame, Slots[s].ToString());
                        tile.Root.At(new Vector2(0f, 1f), new Vector2(SlotW, SlotH), new Vector2(0f, -s * (SlotH + SlotGap)));
                        _slots[seat, f, s] = tile;
                    }
                }
                if (seat == 0)
                {
                    Bin = Ui.Panel(rect, "Bin", Look.Slot).rectTransform.At(new Vector2(0f, 1f), new Vector2(BinW, frameH), new Vector2(Pad + frames * (SlotW + Pad), -Pad - TitleH));
                    Ui.Label(Bin, "Label", Strings.Get("bench.bin"), Ui.Small, TextAlignmentOptions.Center, Ui.TextDim).rectTransform.Stretch(4f, 4f, 4f, 4f);
                }
                else
                {
                    _free[seat] = Ui.Label(rect, "Free", Strings.Get("bench.free_seat"), Ui.Small, TextAlignmentOptions.Center, Ui.TextDim);
                    _free[seat].rectTransform.Stretch();
                }
                _seatPlayer[seat] = seat == 0 ? 0 : -1;
                ShowFrames(seat, false);
            }
            ShowFrames(0, true);
        }

        public RectTransform Root { get; private set; }
        public RectTransform Bin { get; private set; }
        public int Seats { get { return _seatPlayer.Length; } }

        /// <summary>The local player's frame <paramref name="index"/>.</summary>
        public RectTransform Frame(int index) { return _frames[0, index]; }

        /// <summary>Frame <paramref name="index"/> of the bench at <paramref name="seat"/>.</summary>
        public RectTransform Frame(int seat, int index) { return _frames[seat, index]; }

        public string SlotText(int frame, Slot slot) { return _slots[0, frame, (int)slot].Label.text; }
        public string SlotText(int seat, int frame, Slot slot) { return _slots[seat, frame, (int)slot].Label.text; }

        /// <summary>The player at a seat, or −1 for a free seat.</summary>
        public int SeatPlayer(int seat) { return _seatPlayer[seat]; }
        public string SeatTitle(int seat) { return _titles[seat].text; }

        /// <summary>The seat that shows <paramref name="player"/>'s bench, or −1.</summary>
        public int SeatOf(int player) { return Array.IndexOf(_seatPlayer, player); }

        /// <summary>The local player's bench first, then the others in player order.</summary>
        public void Show(RunSession run, int me, Func<int, string> nameOf)
        {
            int seat = 0;
            Fill(seat++, run, me, me, nameOf);
            for (int p = 0; p < run.PlayerCount && seat < Seats; p++)
                if (p != me) Fill(seat++, run, p, me, nameOf);
            for (; seat < Seats; seat++)
            {
                if (_seatPlayer[seat] == -1) continue;
                _seatPlayer[seat] = -1;
                _titles[seat].SetIfChanged("");
                _free[seat].gameObject.SetActive(true);
                _panels[seat].color = Ui.SurfaceDark;
                ShowFrames(seat, false);
            }
        }

        public void Show(RunSession run, int me) { Show(run, me, p => "Player " + (p + 1)); }

        private void Fill(int seat, RunSession run, int player, int me, Func<int, string> nameOf)
        {
            var state = run.Players[player];
            var color = state.Left ? Look.Left : Look.PlayerColor(player);
            if (_seatPlayer[seat] != player)
            {
                _seatPlayer[seat] = player;
                if (_free[seat] != null) _free[seat].gameObject.SetActive(false);
                ShowFrames(seat, true);
            }
            string title = player == me ? Strings.Get("bench.you")
                : state.Left ? Strings.Format("bench.teammate_left", nameOf(player))
                : nameOf(player);
            _titles[seat].SetIfChanged(title);
            _titles[seat].color = color;
            _panels[seat].color = player == me ? Ui.Surface : state.Left ? Ui.SurfaceDark : Ui.Surface;

            var frames = state.Frames;
            for (int f = 0; f < _frameCount; f++)
                for (int s = 0; s < Slots.Length; s++)
                {
                    var part = frames[f].Get(Slots[s]);
                    var tile = _slots[seat, f, s];
                    if (part.IsEmpty) tile.Set("<color=" + Look.Hex(Ui.TextDim) + ">" + SlotName(Slots[s]) + "</color>", Look.Slot, state.Left ? Look.Slot : Color.Lerp(Look.Slot, color, 0.25f));
                    else tile.Set(Look.Part(part), Look.Tile, state.Left ? Look.Left : Look.Family(part.Def.Family));
                }
        }

        private void ShowFrames(int seat, bool visible)
        {
            for (int f = 0; f < _frameCount; f++)
                if (_frames[seat, f].gameObject.activeSelf != visible) _frames[seat, f].gameObject.SetActive(visible);
        }

        /// <summary>The local player's frame under a screen point, or −1.</summary>
        public int FrameAt(Vector2 screen, Camera camera)
        {
            for (int f = 0; f < _frameCount; f++)
                if (RectTransformUtility.RectangleContainsScreenPoint(_frames[0, f], screen, camera)) return f;
            return -1;
        }

        /// <summary>Any player's frame under a screen point: the frame index (or −1) and whose it is.</summary>
        public int FrameAt(Vector2 screen, Camera camera, out int player)
        {
            for (int seat = 0; seat < Seats; seat++)
            {
                if (_seatPlayer[seat] < 0) continue;
                for (int f = 0; f < _frameCount; f++)
                {
                    if (!RectTransformUtility.RectangleContainsScreenPoint(_frames[seat, f], screen, camera)) continue;
                    player = _seatPlayer[seat];
                    return f;
                }
            }
            player = -1;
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
