using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// End of the run: VICTORY or DEFEAT and the round it ended in. Solo: New Run (back to the menu). Online the host
    /// takes everyone back to the lobby; a client waits for that, or leaves.
    /// </summary>
    public sealed class EndScreen : GameScreen
    {
        private TMP_Text _title;
        private TMP_Text _round;
        private TMP_Text _waiting;

        public Button NewRunButton { get; private set; }
        public Button BackToLobbyButton { get; private set; }
        public Button LeaveButton { get; private set; }
        public string TitleText { get { return _title.text; } }
        public string RoundText { get { return _round.text; } }

        protected override void OnBuild(RectTransform root)
        {
            var column = Card(root, new Vector2(900f, 600f));
            _title = Ui.Label(column, "Title", "", Ui.TitleSize).Size(800f, 150f);
            _round = Ui.Label(column, "Round", "", Ui.H2, color: Ui.TextDim).Size(800f, 64f);
            Ui.Gap(column, 24f);
            NewRunButton = Ui.Button(column, "NewRun", Strings.Get("end.new_run"), () => Router.ToMenu(), new Vector2(480f, 104f), Ui.Primary, Ui.H2);
            BackToLobbyButton = Ui.Button(column, "BackToLobby", Strings.Get("end.back_to_lobby"), () => Router.Session.BackToLobby(), new Vector2(480f, 104f), Ui.Primary, Ui.H2);
            _waiting = Ui.Label(column, "Waiting", Strings.Get("end.waiting_host"), Ui.Body, color: Ui.TextDim).Size(800f, 56f);
            LeaveButton = Ui.Button(column, "Leave", Strings.Get("end.leave"), () => Router.ToMenu(), new Vector2(480f, 80f));
            PrimaryButton = NewRunButton;
        }

        public override void OnShow()
        {
            bool won = Run.Phase == Phase.Won;
            _title.SetIfChanged(Strings.Get(won ? "end.victory" : "end.defeat"));
            _title.color = won ? Ui.Good : Ui.Bad;
            _round.SetIfChanged(Strings.Format("end.round", Run.Round, Run.Config.Rounds));
            var session = Router.Session;
            bool online = session.Online;
            NewRunButton.SetVisible(!online);
            BackToLobbyButton.SetVisible(online && session.IsHost);
            _waiting.SetVisible(online && !session.IsHost);
            LeaveButton.SetVisible(online && !session.IsHost);
            PrimaryButton = !online ? NewRunButton : session.IsHost ? BackToLobbyButton : LeaveButton;
        }
    }
}
