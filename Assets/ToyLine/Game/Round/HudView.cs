using System;
using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// The bar along the top of the round: round, springs, the Build timer or the battle state, toys against the limit,
    /// the team's synergies, ×1/×2 during the battle, Ready / Continue and Pause.
    /// </summary>
    public sealed class HudView
    {
        public const float Height = 88f;

        private readonly TMP_Text _round;
        private readonly TMP_Text _springs;
        private readonly TMP_Text _status;
        private readonly TMP_Text _toys;
        private readonly TMP_Text _synergy;

        public HudView(RectTransform parent, Action ready, Action next, Action<float> speed, Action pause)
        {
            Root = Ui.Panel(parent, "Hud", Ui.SurfaceDark, blocksClicks: true).rectTransform.Band(true, Height);
            var row = Ui.Row(Root, "Row", 24f, TextAnchor.MiddleLeft, new RectOffset(32, 24, 0, 0)).Stretch();
            _round = Ui.Label(row, "Round", "", Ui.H2 - 8f, TextAlignmentOptions.MidlineLeft).Size(210f, 80f);
            _springs = Ui.Label(row, "Springs", "", Ui.Body, TextAlignmentOptions.MidlineLeft, Look.Player).Size(190f, 80f);
            _status = Ui.Label(row, "Status", "", Ui.Body, TextAlignmentOptions.MidlineLeft).Size(250f, 80f);
            _toys = Ui.Label(row, "Toys", "", Ui.Body, TextAlignmentOptions.MidlineLeft, Ui.TextDim).Size(150f, 80f);
            _synergy = Ui.Label(row, "Synergy", "", Ui.Small, TextAlignmentOptions.MidlineLeft, Ui.TextDim).Size(360f, 80f, flexibleWidth: 1f);
            Speed1Button = Ui.Button(row, "Speed1", Strings.Get("hud.speed1"), () => speed(1f), new Vector2(84f, 60f));
            Speed2Button = Ui.Button(row, "Speed2", Strings.Get("hud.speed2"), () => speed(2f), new Vector2(150f, 60f));
            ReadyButton = Ui.Button(row, "Ready", Strings.Get("hud.ready"), ready, new Vector2(230f, 64f), Ui.Primary);
            ContinueButton = Ui.Button(row, "Continue", Strings.Get("hud.continue"), next, new Vector2(230f, 64f), Ui.Primary);
            PauseButton = Ui.Button(row, "Pause", Strings.Get("hud.pause"), pause, new Vector2(200f, 60f), fontSize: Ui.Small + 2f);
        }

        public RectTransform Root { get; private set; }
        public Button ReadyButton { get; private set; }
        public Button ContinueButton { get; private set; }
        public Button PauseButton { get; private set; }
        public Button Speed1Button { get; private set; }
        public Button Speed2Button { get; private set; }
        public string RoundText { get { return _round.text; } }
        public string SpringsText { get { return _springs.text; } }
        public string StatusText { get { return _status.text; } }
        public string ToysText { get { return _toys.text; } }
        public string SynergyText { get { return _synergy.text; } }

        /// <summary>Online: the pause button opens the menu without pausing.</summary>
        public void SetOnline(bool online)
        {
            Ui.LabelOf(PauseButton).SetIfChanged(Strings.Get(online ? "hud.menu" : "hud.pause"));
        }

        public void ShowBuild(RunSession run, int me)
        {
            Common(run);
            int tps = run.Config.TicksPerSecond;
            _status.SetIfChanged(Strings.Format("hud.build", (run.TicksLeft + tps - 1) / tps));
            _status.color = run.TicksLeft <= 5 * tps ? Look.Enemy : Ui.Text;
            _toys.SetIfChanged(Strings.Format("hud.toys", run.ToysOf(me), run.ToyLimit));
            bool ready = run.Players[me].Ready;
            Ui.LabelOf(ReadyButton).SetIfChanged(Strings.Get(ready ? "hud.unready" : "hud.ready"));
            ReadyButton.SetVisible(true);
            ContinueButton.SetVisible(false);
            Speed1Button.SetVisible(false);
            Speed2Button.SetVisible(false);
        }

        /// <summary>
        /// Online battle: Continue and ×2 are votes, with the count ("Continue 2/3"); a button you have pressed stays
        /// dim. ×2 plays only when everyone wants it, so there is no ×1 button.
        /// </summary>
        public void ShowBattle(RunSession run, BattleReplay replay, GameSession session)
        {
            ShowBattle(run, replay, session.Fast ? 2f : 1f);
            Ui.LabelOf(ContinueButton).SetIfChanged(Strings.Format("hud.continue_votes", session.ContinueVotes, session.Voters));
            ContinueButton.targetGraphic.color = session.VotedContinue ? Ui.ButtonColor : Ui.Primary;
            Speed1Button.SetVisible(false);
            Ui.LabelOf(Speed2Button).SetIfChanged(Strings.Format("hud.fast_votes", session.FastVotes, session.Voters));
            Speed2Button.targetGraphic.color = session.VotedFast ? Ui.Primary : Ui.ButtonColor;
        }

        public void ShowBattle(RunSession run, BattleReplay replay, float speed)
        {
            Common(run);
            Ui.LabelOf(ContinueButton).SetIfChanged(Strings.Get("hud.continue"));
            ContinueButton.targetGraphic.color = Ui.Primary;
            Ui.LabelOf(Speed2Button).SetIfChanged(Strings.Get("hud.speed2"));
            _status.color = Ui.Text;
            if (!replay.IsDone) _status.SetIfChanged(Strings.Get("hud.battle"));
            else if (replay.Result.TeamWon) { _status.SetIfChanged(Strings.Get("hud.battle_won")); _status.color = Look.HpTeam; }
            else { _status.SetIfChanged(Strings.Get("hud.battle_lost")); _status.color = Look.Enemy; }
            ReadyButton.SetVisible(false);
            ContinueButton.SetVisible(replay.IsDone);
            Speed1Button.SetVisible(!replay.IsDone);
            Speed2Button.SetVisible(!replay.IsDone);
            Speed1Button.targetGraphic.color = speed < 1.5f ? Ui.Primary : Ui.ButtonColor;
            Speed2Button.targetGraphic.color = speed >= 1.5f ? Ui.Primary : Ui.ButtonColor;
        }

        private void Common(RunSession run)
        {
            _round.SetIfChanged(Strings.Format("hud.round", run.Round, run.Config.Rounds));
            _springs.SetIfChanged(Strings.Format("hud.springs", run.Lives, run.Config.Lives));
            _synergy.SetIfChanged(Synergy(run.Synergy));
        }

        /// <summary>"Tin 3 (L1) · Plush 0 · Wood 1": toys of each family on the team, and the level they reach.</summary>
        public static string Synergy(SynergyLevels levels)
        {
            var parts = new List<string>();
            foreach (var f in Families.All)
            {
                string name = Strings.Get("family." + f.ToString().ToLowerInvariant());
                int level = levels.Level(f);
                string text = level > 0
                    ? Strings.Format("hud.synergy_level", name, levels.Count(f), level)
                    : Strings.Format("hud.synergy", name, levels.Count(f));
                parts.Add(level > 0 ? "<color=" + Look.Hex(Look.Family(f)) + ">" + text + "</color>" : text);
            }
            return string.Join("  ·  ", parts);
        }
    }
}
