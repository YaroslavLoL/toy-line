using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// The round: Build and Battle. T7 placeholder: round, springs, the Build timer, Ready and, after the battle,
    /// its outcome and Continue. T8 replaces it with the table, the belt and the bench.
    /// </summary>
    public sealed class RoundScreen : GameScreen
    {
        private TMP_Text _title;
        private TMP_Text _springs;
        private TMP_Text _status;

        public Button ReadyButton { get; private set; }
        public Button ContinueButton { get; private set; }
        public Button PauseButton { get; private set; }
        public string TitleText { get { return _title.text; } }
        public string SpringsText { get { return _springs.text; } }
        public string StatusText { get { return _status.text; } }

        protected override void OnBuild(RectTransform root)
        {
            var column = Card(root, new Vector2(1000f, 700f));
            _title = Ui.Label(column, "Title", "", Ui.H1).Size(900f, 90f);
            _springs = Ui.Label(column, "Springs", "", Ui.H2, color: Ui.Primary).Size(900f, 64f);
            _status = Ui.Label(column, "Status", "", Ui.Body).Size(900f, 56f);
            Ui.Label(column, "Note", Strings.Get("round.placeholder"), Ui.Small, color: Ui.TextDim).Size(900f, 40f);
            Ui.Gap(column, 16f);
            ReadyButton = Ui.Button(column, "Ready", Strings.Get("round.ready"), ToggleReady, new Vector2(480f, 96f), Ui.Primary, Ui.H2);
            ContinueButton = Ui.Button(column, "Continue", Strings.Get("round.continue"), ContinueToNextRound, new Vector2(480f, 96f), Ui.Primary, Ui.H2);
            PauseButton = Ui.Button(column, "Pause", Strings.Get("round.pause"), () => Router.TogglePause(), new Vector2(480f, 72f));
        }

        public override void OnShow() { Refresh(); }

        public override void Tick(float dt) { Refresh(); }

        private void Refresh()
        {
            var run = Run;
            _title.SetIfChanged(Strings.Format("round.title", run.Round, run.Config.Rounds));
            _springs.SetIfChanged(Strings.Format("round.springs", run.Lives));
            bool build = run.Phase == Phase.Build;
            if (build)
            {
                int seconds = (run.TicksLeft + run.Config.TicksPerSecond - 1) / run.Config.TicksPerSecond;
                _status.SetIfChanged(Strings.Format("round.build", seconds));
                bool ready = run.Players[Sink.LocalPlayer].Ready;
                Ui.LabelOf(ReadyButton).SetIfChanged(Strings.Get(ready ? "round.unready" : "round.ready"));
            }
            else if (run.LastBattle != null)
            {
                bool won = run.LastBattle.Result.Winner == Side.Team;
                _status.SetIfChanged(Strings.Get(won ? "round.battle_won" : "round.battle_lost"));
            }
            ReadyButton.SetVisible(build);
            ContinueButton.SetVisible(!build);
            PrimaryButton = build ? ReadyButton : ContinueButton;
        }

        private void ToggleReady()
        {
            int me = Sink.LocalPlayer;
            Sink.Send(Command.SetReady(me, !Run.Players[me].Ready));
            Refresh();
        }

        private void ContinueToNextRound()
        {
            Sink.Continue();
            Router.Sync();
        }
    }
}
