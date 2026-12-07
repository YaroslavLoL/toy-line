using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>End of the run: VICTORY or DEFEAT, the round it ended in, New Run (back to the menu).</summary>
    public sealed class EndScreen : GameScreen
    {
        private TMP_Text _title;
        private TMP_Text _round;

        public Button NewRunButton { get; private set; }
        public string TitleText { get { return _title.text; } }
        public string RoundText { get { return _round.text; } }

        protected override void OnBuild(RectTransform root)
        {
            var column = Card(root, new Vector2(900f, 560f));
            _title = Ui.Label(column, "Title", "", Ui.TitleSize).Size(800f, 150f);
            _round = Ui.Label(column, "Round", "", Ui.H2, color: Ui.TextDim).Size(800f, 64f);
            Ui.Gap(column, 24f);
            NewRunButton = Ui.Button(column, "NewRun", Strings.Get("end.new_run"), () => Router.ToMenu(), new Vector2(480f, 104f), Ui.Primary, Ui.H2);
            PrimaryButton = NewRunButton;
        }

        public override void OnShow()
        {
            bool won = Run.Phase == Phase.Won;
            _title.SetIfChanged(Strings.Get(won ? "end.victory" : "end.defeat"));
            _title.color = won ? Ui.Good : Ui.Bad;
            _round.SetIfChanged(Strings.Format("end.round", Run.Round, Run.Config.Rounds));
        }
    }
}
