using System.Text;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// What is under the pointer in Build (M1.5-D3): an outline in the player's colour around it on the table (a belt
    /// part, a toy's cell, a frame's stand, the bin, or the cell a dragged toy would go to) and a tooltip by the cursor:
    /// a part's name, stars, slot and family, a toy's three parts, what is on a frame.
    /// </summary>
    public sealed class HoverView
    {
        private static readonly Vector2 Offset = new Vector2(26f, -30f);
        private const float Pad = 12f;

        private readonly RoundWorld _world;
        private readonly RectTransform _root;
        private readonly RectTransform _tip;
        private readonly TextMeshProUGUI _text;
        private readonly StringBuilder _sb = new StringBuilder();

        public HoverView(RectTransform parent, RoundWorld world)
        {
            _world = world;
            _root = parent;
            var back = Ui.Panel(parent, "Tooltip", new Color(0.1f, 0.11f, 0.13f, 0.92f));
            _tip = back.rectTransform;
            _tip.anchorMin = _tip.anchorMax = new Vector2(0.5f, 0.5f);
            _tip.pivot = new Vector2(0f, 1f);
            _text = Ui.Label(_tip, "Text", "", Ui.Small, TextAlignmentOptions.TopLeft);
            _text.rectTransform.Stretch(Pad, Pad * 0.6f, Pad, Pad * 0.6f);
            _text.textWrappingMode = TextWrappingModes.NoWrap;
            _text.lineSpacing = -6f;
            _tip.gameObject.SetActive(false);
        }

        /// <summary>The tooltip's text, "" while it is hidden.</summary>
        public string Text { get { return _tip.gameObject.activeSelf ? _text.text : ""; } }
        public bool Outlined { get { return _world.OutlineShown; } }

        public void Show(BuildInput.Target target, RoundScreen screen, RunSession run, Vector2 local, Color color)
        {
            string text = null;
            bool outlined = true;
            switch (target.Kind)
            {
                case BuildInput.TargetKind.Part:
                {
                    var part = run.FindOnBelt(target.Id);
                    if (part == null || !screen.Belt.Shows(target.Id))
                    {
                        outlined = false;
                        break;
                    }
                    var b = screen.Belt.PartBounds(target.Id);
                    _world.Outline(new Vector3(b.center.x, RoundWorld.BeltTop, b.center.z), new Vector2(b.size.x, b.size.z - 0.1f), color);
                    text = Look.Part(part.Stack) + "\n" + Dim(BenchView.NameOf(part.Def.Slot) + " · " + Look.FamilyName(part.Def.Family));
                    break;
                }
                case BuildInput.TargetKind.Toy:
                {
                    var toy = run.FindToy(target.Id);
                    if (toy == null)
                    {
                        outlined = false;
                        break;
                    }
                    _world.Outline(_world.CellPoint(toy.X, toy.Y) + new Vector3(0f, 0.03f, 0f), new Vector2(0.98f, 0.98f), color);
                    text = Look.Toy(toy.Parts);
                    break;
                }
                case BuildInput.TargetKind.Cell:
                    _world.Outline(_world.CellPoint(target.X, target.Y) + new Vector3(0f, 0.03f, 0f), new Vector2(0.98f, 0.98f), color);
                    break;
                case BuildInput.TargetKind.Frame:
                {
                    int seat = screen.Bench.SeatOf(target.Owner);
                    if (seat < 0)
                    {
                        outlined = false;
                        break;
                    }
                    _world.Outline(screen.Bench.FrameCenter(seat, target.Id) + new Vector3(0f, 0.02f, 0f), new Vector2(RoundWorld.JigSize, RoundWorld.JigSize), color);
                    _sb.Length = 0;
                    var frame = run.Players[target.Owner].Frames[target.Id];
                    foreach (var slot in BenchView.Slots)
                    {
                        if (_sb.Length > 0) _sb.Append('\n');
                        var part = frame.Get(slot);
                        _sb.Append(part.IsEmpty ? Dim(BenchView.NameOf(slot)) : Look.Part(part));
                    }
                    text = _sb.ToString();
                    break;
                }
                case BuildInput.TargetKind.Bin:
                    _world.Outline(_world.BinPoint + new Vector3(0f, RoundWorld.BinHeight, 0f), new Vector2(RoundWorld.BinSize, RoundWorld.BinSize), color);
                    text = Strings.Get("bench.bin");
                    break;
                default:
                    outlined = false;
                    break;
            }
            if (!outlined) _world.ClearOutline();
            if (string.IsNullOrEmpty(text))
            {
                if (_tip.gameObject.activeSelf) _tip.gameObject.SetActive(false);
                return;
            }
            _text.SetIfChanged(text);
            var size = _text.GetPreferredValues(text);
            size = new Vector2(size.x + 2f * Pad, size.y + 1.2f * Pad);
            _tip.sizeDelta = size;
            // By the cursor, kept on the screen.
            var r = _root.rect;
            var at = local + Offset;
            at.x = Mathf.Min(at.x, r.xMax - size.x - 8f);
            at.y = Mathf.Max(at.y, r.yMin + size.y + 8f);
            _tip.anchoredPosition = at;
            if (!_tip.gameObject.activeSelf) _tip.gameObject.SetActive(true);
        }

        public void Hide()
        {
            _world.ClearOutline();
            if (_tip.gameObject.activeSelf) _tip.gameObject.SetActive(false);
        }

        private static string Dim(string text) { return "<color=" + Look.Hex(Ui.TextDim) + ">" + text + "</color>"; }
    }
}
