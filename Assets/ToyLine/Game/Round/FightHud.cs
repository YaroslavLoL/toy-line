using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// The fight's own HUD under the top bar (M1.5-A5). Bottom left: the local hero's card (name, HP, the dash's
    /// recharge, "Autopilot" or "Down" with the seconds until it gets up by itself); next to it a card per teammate's
    /// hero (name, HP, down or left). Over them the hint "Hold E to wind up {name}" when a downed teammate lies in
    /// reach. In the middle the countdown 3-2-1, then "Fight!", and when the fight is over the banner: victory or
    /// defeat. The timer and the enemies left stay in the top bar (<see cref="HudView"/>). Nothing here takes clicks.
    /// </summary>
    public sealed class FightHud
    {
        /// <summary>The bottom band the cards take, in reference pixels: the camera keeps the arena above it.</summary>
        public const float Height = 128f;
        private const float GoSeconds = 0.8f;
        private static readonly Color CardColor = new Color(0.09f, 0.10f, 0.12f, 0.86f);
        private static readonly Color DashColor = new Color32(120, 170, 240, 255);

        private sealed class Card
        {
            public RectTransform Root;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI State;
            public RectTransform HpFill;
            public Image HpImage;
            public TextMeshProUGUI HpText;
            public RectTransform DashFill;
            public TextMeshProUGUI DashText;
        }

        private readonly RectTransform _root;
        private readonly Card _hero;
        private readonly List<Card> _mates = new List<Card>();
        private readonly RectTransform _hint;
        private readonly TextMeshProUGUI _hintText;
        private readonly TextMeshProUGUI _big;

        public FightHud(RectTransform parent, int maxPlayers)
        {
            _root = Ui.Rect(parent, "Fight HUD").Stretch();
            _hero = NewCard(_root, "Hero", new Vector2(440f, 108f), new Vector2(24f, 16f), true);
            for (int i = 1; i < maxPlayers; i++)
                _mates.Add(NewCard(_root, "Mate " + i, new Vector2(236f, 76f), new Vector2(480f + (i - 1) * 252f, 16f), false));

            _hint = Ui.Panel(_root, "Hint", CardColor).rectTransform.At(new Vector2(0.5f, 0f), new Vector2(620f, 56f), new Vector2(0f, Height + 24f));
            _hintText = Ui.Label(_hint, "Text", "", Ui.Body, TextAlignmentOptions.Center, Ui.Primary);
            _hintText.rectTransform.Stretch(12f, 0f, 12f, 0f);
            _hint.gameObject.SetActive(false);

            _big = Ui.Label(_root, "Big", "", Ui.TitleSize, TextAlignmentOptions.Center);
            _big.fontStyle = FontStyles.Bold;
            _big.rectTransform.At(Ui.Center, new Vector2(1100f, 180f), new Vector2(0f, 120f));
            _root.gameObject.SetActive(false);
        }

        public bool Visible { get { return _root.gameObject.activeSelf; } }
        public string HeroName { get { return _hero.Name.text; } }
        public string HeroHpText { get { return _hero.HpText.text; } }
        public string HeroState { get { return _hero.State.text; } }
        public float HeroHpFill { get { return _hero.HpFill.anchorMax.x; } }
        public float DashFill { get { return _hero.DashFill.anchorMax.x; } }
        public string DashText { get { return _hero.DashText.text; } }
        public string HintText { get { return _hint.gameObject.activeSelf ? _hintText.text : ""; } }
        public string BigText { get { return _big.text; } }

        /// <summary>The teammates' cards shown, and the text of one (name · state).</summary>
        public int MatesShown { get { int n = 0; foreach (var m in _mates) if (m.Root.gameObject.activeSelf) n++; return n; } }
        public string MateText(int i) { return _mates[i].Name.text + " · " + _mates[i].State.text; }

        public void Hide()
        {
            if (_root.gameObject.activeSelf) _root.gameObject.SetActive(false);
        }

        public void Show(RunSession run, GameSession session)
        {
            var fight = run.Fight;
            if (fight == null)
            {
                Hide();
                return;
            }
            if (!_root.gameObject.activeSelf) _root.gameObject.SetActive(true);
            var a = run.Config.Arena;
            int tps = run.Config.TicksPerSecond;
            int me = session.LocalPlayer;

            var hero = fight.HeroOf(me);
            _hero.Root.gameObject.SetActive(hero != null);
            if (hero != null)
            {
                Fill(_hero, session.NameOf(me), hero, run, tps);
                float dash = a.DashCooldownTicks > 0 ? 1f - hero.DashCooldown / (float)a.DashCooldownTicks : 1f;
                _hero.DashFill.anchorMax = new Vector2(Mathf.Clamp01(dash), 1f);
                _hero.DashText.SetIfChanged(Strings.Get(hero.DashCooldown == 0 ? "hud.dash_ready" : "hud.dash"));
            }

            int slot = 0;
            for (int p = 0; p < run.PlayerCount && slot < _mates.Count; p++)
            {
                if (p == me) continue;
                var mate = fight.HeroOf(p);
                if (mate == null) continue;
                var card = _mates[slot++];
                card.Root.gameObject.SetActive(true);
                Fill(card, session.NameOf(p), mate, run, tps);
            }
            for (; slot < _mates.Count; slot++) _mates[slot].Root.gameObject.SetActive(false);

            Hint(run, session, fight, hero);
            Banner(run, fight, tps);
        }

        private static void Fill(Card card, string name, Fighter hero, RunSession run, int tps)
        {
            card.Name.SetIfChanged(name);
            card.Name.color = TableView.OwnerColor(run, hero.Owner);
            float hp = hero.Stats.MaxHp > 0 ? Mathf.Clamp01(hero.Hp / (float)hero.Stats.MaxHp) : 0f;
            card.HpFill.anchorMax = new Vector2(hp, 1f);
            if (card.HpText != null) card.HpText.SetIfChanged(Strings.Format("hud.hero_hp", hero.Hp, hero.Stats.MaxHp));
            string state = "";
            var a = run.Config.Arena;
            if (run.Players[hero.Owner].Left) state = Strings.Get("hud.left");
            else if (hero.Down) state = Strings.Format("hud.down", Mathf.Max(0, (a.SelfWindTicks - hero.DownTicks + tps - 1) / tps));
            else if (hero.Ai) state = Strings.Get("hud.autopilot");
            card.State.SetIfChanged(state);
            card.State.color = hero.Down ? Look.Enemy : Ui.TextDim;
            card.HpImage.color = hero.Down ? Look.Left : Look.HpTeam;
        }

        /// <summary>"Hold E to wind up {name}": the local hero stands, steers, and a downed teammate lies in reach.</summary>
        private void Hint(RunSession run, GameSession session, ArenaSim fight, Fighter hero)
        {
            string text = "";
            if (run.Phase == Phase.Battle && hero != null && hero.Standing && !hero.Ai)
            {
                long reach2 = (long)fight.Arena.WindReach * fight.Arena.WindReach;
                foreach (var f in fight.Fighters)
                {
                    if (!f.Hero || !f.Down || !f.Alive || f.Side != Side.Team || f.Id == hero.Id) continue;
                    long dx = f.X - hero.X, dy = f.Y - hero.Y;
                    if (dx * dx + dy * dy > reach2) continue;
                    text = Strings.Format(f.WindProgress > 0 ? "hud.winding" : "hud.wind_hint", session.NameOf(f.Owner));
                    break;
                }
            }
            bool show = text.Length > 0;
            if (_hint.gameObject.activeSelf != show) _hint.gameObject.SetActive(show);
            if (show) _hintText.SetIfChanged(text);
        }

        /// <summary>3-2-1 in the countdown, "Fight!" for a moment, then nothing until the banner of the result.</summary>
        private void Banner(RunSession run, ArenaSim fight, int tps)
        {
            int countdown = run.Config.Arena.CountdownTicks;
            string text = "";
            var color = Ui.Text;
            if (fight.IsOver)
            {
                bool won = fight.Result.TeamWon;
                text = Strings.Get(won ? "fight.won" : "fight.lost");
                color = won ? Look.HpTeam : Look.Enemy;
            }
            else if (fight.InCountdown)
            {
                text = ((countdown - fight.Tick + tps - 1) / tps).ToString();
            }
            else if (fight.Tick - countdown < GoSeconds * tps)
            {
                text = Strings.Get("fight.go");
                color = Ui.Primary;
            }
            _big.SetIfChanged(text);
            _big.color = color;
        }

        private static Card NewCard(RectTransform parent, string name, Vector2 size, Vector2 at, bool full)
        {
            var c = new Card();
            c.Root = Ui.Panel(parent, name, CardColor).rectTransform.At(Vector2.zero, size, at);
            float pad = 14f, width = size.x - 2f * pad;
            c.Name = Ui.Label(c.Root, "Name", "", full ? Ui.Small + 4f : Ui.Small, TextAlignmentOptions.MidlineLeft);
            c.Name.rectTransform.At(new Vector2(0f, 1f), new Vector2(width * 0.6f, 32f), new Vector2(pad, -6f));
            c.Name.textWrappingMode = TextWrappingModes.NoWrap;
            c.Name.overflowMode = TextOverflowModes.Ellipsis;
            c.State = Ui.Label(c.Root, "State", "", Ui.Small - 4f, TextAlignmentOptions.MidlineRight, Ui.TextDim);
            c.State.rectTransform.At(new Vector2(1f, 1f), new Vector2(width * 0.5f, 32f), new Vector2(-pad, -6f));
            c.State.textWrappingMode = TextWrappingModes.NoWrap;

            float hpHeight = full ? 26f : 14f;
            var hp = Ui.Panel(c.Root, "Hp", Look.HpBack).rectTransform.At(new Vector2(0f, 1f), new Vector2(width, hpHeight), new Vector2(pad, -42f));
            c.HpImage = Ui.Panel(hp, "Fill", Look.HpTeam);
            c.HpFill = c.HpImage.rectTransform;
            Bar(c.HpFill);
            if (full)
            {
                c.HpText = Ui.Label(hp, "Text", "", Ui.Small - 4f, TextAlignmentOptions.Center);
                c.HpText.rectTransform.Stretch();
                var dash = Ui.Panel(c.Root, "Dash", Look.HpBack).rectTransform.At(new Vector2(0f, 1f), new Vector2(width * 0.55f, 10f), new Vector2(pad, -84f));
                c.DashFill = Ui.Panel(dash, "Fill", DashColor).rectTransform;
                Bar(c.DashFill);
                c.DashText = Ui.Label(c.Root, "Dash text", "", Ui.Small - 6f, TextAlignmentOptions.MidlineRight, Ui.TextDim);
                c.DashText.rectTransform.At(new Vector2(1f, 1f), new Vector2(width * 0.42f, 28f), new Vector2(-pad, -75f));
                c.DashText.textWrappingMode = TextWrappingModes.NoWrap;
            }
            c.Root.gameObject.SetActive(false);
            return c;
        }

        /// <summary>A fill that grows from the left: its anchorMax.x is the fraction shown.</summary>
        private static void Bar(RectTransform fill)
        {
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.pivot = new Vector2(0f, 0.5f);
            fill.offsetMin = new Vector2(2f, 2f);
            fill.offsetMax = new Vector2(-2f, -2f);
        }
    }
}
