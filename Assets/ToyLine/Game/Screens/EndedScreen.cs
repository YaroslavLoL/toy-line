using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>An online game is over without us choosing it: "Host left", or the link broke. Main Menu.</summary>
    public sealed class EndedScreen : GameScreen
    {
        private TMP_Text _title;
        private TMP_Text _reason;

        public Button MenuButton { get; private set; }
        public string TitleText { get { return _title.text; } }
        public string ReasonText { get { return _reason.text; } }

        protected override void OnBuild(RectTransform root)
        {
            var column = Card(root, new Vector2(900f, 520f));
            _title = Ui.Label(column, "Title", "", Ui.H1).Size(800f, 110f);
            _reason = Ui.Label(column, "Reason", "", Ui.Body, color: Ui.TextDim).Size(800f, 120f);
            Ui.Gap(column, 16f);
            MenuButton = Ui.Button(column, "Menu", Strings.Get("ended.menu"), () => Router.ToMenu(), new Vector2(480f, 96f), Ui.Primary, Ui.H2);
            PrimaryButton = MenuButton;
        }

        public override void OnShow()
        {
            var session = Router.Session;
            _title.SetIfChanged(Strings.Get(session.HostLeft ? "ended.host_left" : "ended.title"));
            _reason.SetIfChanged(session.EndReason ?? "");
        }
    }
}
