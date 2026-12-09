using System;
using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// The bar along the top of the round: round, springs, the Build timer or the fight's (the countdown, then the time
    /// left), toys against the limit or the enemies still standing, the team's synergies, Ready / Continue and Pause.
    /// </summary>
    public sealed class HudView
    {
        public const float Height = 88f;

        private readonly TMP_Text _round;
        private readonly TMP_Text _springs;
        private readonly TMP_Text _status;
        private readonly TMP_Text _toys;
        private readonly TMP_Text _synergy;

        public HudView(RectTransform parent, Action ready, Action next, Action pause)
        {
            Root = Ui.Panel(parent, "Hud", Ui.SurfaceDark, blocksClicks: true).rectTransform.Band(true, Height);
            var row = Ui.Row(Root, "Row", 24f, TextAnchor.MiddleLeft, new RectOffset(32, 24, 0, 0)).Stretch();
            _round = Ui.Label(row, "Round", "", Ui.H2 - 8f, TextAlignmentOptions.MidlineLeft).Size(210f, 80f);
            _springs = Ui.Label(row, "Springs", "", Ui.Body, TextAlignmentOptions.MidlineLeft, Look.Player).Size(190f, 80f);
            _status = Ui.Label(row, "Status", "", Ui.Body, TextAlignmentOptions.MidlineLeft).Size(250f, 80f);
            _toys = Ui.Label(row, "Toys", "", Ui.Body, TextAlignmentOptions.MidlineLeft, Ui.TextDim).Size(200f, 80f);
            _synergy = Ui.Label(row, "Synergy", "", Ui.Small, TextAlignmentOptions.MidlineLeft, Ui.TextDim).Size(360f, 80f, flexibleWidth: 1f);
            ReadyButton = Ui.Button(row, "Ready", Strings.Get("hud.ready"), ready, new Vector2(230f, 64f), Ui.Primary);
            ContinueButton = Ui.Button(row, "Continue", Strings.Get("hud.continue"), next, new Vector2(230f, 64f), Ui.Primary);
            PauseButton = Ui.Button(row, "Pause", Strings.Get("hud.pause"), pause, new Vector2(200f, 60f), fontSize: Ui.Small + 2f);
        }

        public RectTransform Root { get; private set; }
        public Button ReadyButton { get; private set; }
        public Button ContinueButton { get; private set; }
        public Button PauseButton { get; private set; }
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
        }

        /// <summary>
        /// The fight and its result. Online, Continue is a vote, with the count ("Continue 2/3"); once pressed it stays dim.
        /// </summary>
        public void ShowFight(RunSession run, GameSession session)
        {
            Common(run);
            var fight = run.Fight;
            int tps = run.Config.TicksPerSecond;
            _status.color = Ui.Text;
            if (run.Phase == Phase.Battle && fight != null)
            {
                if (fight.InCountdown)
                {
                    _status.SetIfChanged(Strings.Format("hud.countdown", (run.Config.Arena.CountdownTicks - fight.Tick + tps - 1) / tps));
                }
                else
                {
                    int left = Math.Max(0, run.Config.Arena.MaxTicks - fight.Tick);
                    _status.SetIfChanged(Strings.Format(fight.InOvertime ? "hud.overtime" : "hud.fight", (left + tps - 1) / tps));
                    if (fight.InOvertime || left <= 10 * tps) _status.color = Look.Enemy;
                }
            }
            else if (fight != null && fight.Result != null && fight.Result.TeamWon)
            {
                _status.SetIfChanged(Strings.Get("hud.battle_won"));
                _status.color = Look.HpTeam;
            }
            else
            {
                _status.SetIfChanged(Strings.Get("hud.battle_lost"));
                _status.color = Look.Enemy;
            }
            _toys.SetIfChanged(Strings.Format("hud.enemies", EnemiesLeft(fight)));
            bool result = run.Phase != Phase.Battle;
            ReadyButton.SetVisible(false);
            ContinueButton.SetVisible(result);
            if (session.Online && !run.IsOver)
            {
                Ui.LabelOf(ContinueButton).SetIfChanged(Strings.Format("hud.continue_votes", session.ContinueVotes, session.Voters));
                ContinueButton.targetGraphic.color = session.VotedContinue ? Ui.ButtonColor : Ui.Primary;
            }
            else
            {
                Ui.LabelOf(ContinueButton).SetIfChanged(Strings.Get("hud.continue"));
                ContinueButton.targetGraphic.color = Ui.Primary;
            }
        }

        private static int EnemiesLeft(ArenaSim fight)
        {
            int n = 0;
            if (fight == null) return n;
            foreach (var f in fight.Fighters)
                if (f.Side == Side.Enemy && f.Hp > 0) n++;
            return n;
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
                string name = Look.FamilyName(f);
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
