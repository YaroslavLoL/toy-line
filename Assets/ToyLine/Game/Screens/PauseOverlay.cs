using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>Esc menu over the whole screen: blocks clicks underneath, shows the seed for bug reports.</summary>
    public sealed class PauseOverlay
    {
        private TMP_Text _info;

        public RectTransform Root { get; private set; }
        public Button ResumeButton { get; private set; }
        public Button MenuButton { get; private set; }
        public Button QuitButton { get; private set; }
        public bool IsVisible { get { return Root.gameObject.activeSelf; } }
        public string InfoText { get { return _info.text; } }

        public void Build(ScreenRouter router, RectTransform parent)
        {
            Root = Ui.Panel(parent, "Pause", Ui.Shade, blocksClicks: true).rectTransform.Stretch();
            var card = Ui.Panel(Root, "Card", Ui.Surface).rectTransform.At(Ui.Center, new Vector2(760f, 600f));
            var column = Ui.Column(card, "Column", 24f, TextAnchor.MiddleCenter, new RectOffset(48, 48, 40, 40)).Stretch();
            Ui.Label(column, "Title", Strings.Get("pause.title"), Ui.H1).Size(660f, 90f);
            _info = Ui.Label(column, "Info", "", Ui.Small, color: Ui.TextDim).Size(660f, 40f);
            Ui.Gap(column, 16f);
            ResumeButton = Ui.Button(column, "Resume", Strings.Get("pause.resume"), router.TogglePause, new Vector2(480f, 88f), Ui.Primary);
            MenuButton = Ui.Button(column, "Menu", Strings.Get("pause.menu"), router.ToMenu, new Vector2(480f, 80f));
            QuitButton = Ui.Button(column, "Quit", Strings.Get("pause.quit"), ScreenRouter.QuitGame, new Vector2(480f, 80f));
            Root.gameObject.SetActive(false);
        }

        public void Show(RunSession run)
        {
            _info.SetIfChanged(Strings.Format("pause.info", run.Seed, run.Round));
            Root.gameObject.SetActive(true);
            Root.SetAsLastSibling();
        }

        public void Hide() { Root.gameObject.SetActive(false); }
    }
}
