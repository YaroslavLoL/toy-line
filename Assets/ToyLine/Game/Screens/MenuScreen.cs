using System.Globalization;
using System.Net.Sockets;
using ToyLine.Core.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// Main menu: the seed of the next run (empty = random; online the host's), Play Solo, Host Game, Join an address,
    /// Quit. Hosting and joining go over TCP in M1 (localhost and LAN; T8 adds Steam). While joining the menu stays up
    /// with "Connecting to …" and the Join button cancels; if the host refuses or cannot be reached, it says why here.
    /// </summary>
    public sealed class MenuScreen : GameScreen
    {
        private int _hostPort = TcpTransport.DefaultPort;
        private TMP_Text _status;
        private string _error;

        public TMP_InputField SeedField { get; private set; }
        public TMP_InputField AddressField { get; private set; }
        public Button PlayButton { get; private set; }
        public Button HostButton { get; private set; }
        public Button JoinButton { get; private set; }
        public Button QuitButton { get; private set; }

        /// <summary>The line under Join: "Connecting to …", or why the last Host or Join failed.</summary>
        public string StatusText { get { return _status.text; } }

        /// <summary>The port Host Game listens on (0 = any free port; tests).</summary>
        public int HostPort
        {
            get { return _hostPort; }
            set { _hostPort = value; }
        }

        protected override void OnBuild(RectTransform root)
        {
            var column = Ui.Column(root, "Column", 18f).At(Ui.Center, new Vector2(1100f, 900f));
            Ui.Label(column, "Title", Strings.Get("game.title"), Ui.TitleSize).Size(1100f, 130f);
            Ui.Label(column, "Tagline", Strings.Get("game.tagline"), Ui.Body, color: Ui.TextDim).Size(1100f, 56f);
            Ui.Gap(column, 16f);

            var seedRow = Ui.Row(column, "SeedRow", 16f);
            Ui.Label(seedRow, "SeedLabel", Strings.Get("menu.seed"), Ui.Body, TextAlignmentOptions.MidlineRight).Size(110f, 72f);
            SeedField = Ui.InputField(seedRow, "SeedField", Strings.Get("menu.seed_hint"), new Vector2(300f, 72f));
            SeedField.contentType = TMP_InputField.ContentType.Custom;
            SeedField.characterValidation = TMP_InputField.CharacterValidation.Digit;
            SeedField.characterLimit = 9;

            PlayButton = Ui.Button(column, "Play", Strings.Get("menu.play"), StartRun, new Vector2(560f, 104f), Ui.Primary, Ui.H2);
            HostButton = Ui.Button(column, "Host", Strings.Get("menu.host"), HostGame, new Vector2(560f, 80f));
            var joinRow = Ui.Row(column, "JoinRow", 16f);
            AddressField = Ui.InputField(joinRow, "AddressField", Strings.Get("menu.address_hint"), new Vector2(360f, 80f));
            AddressField.characterLimit = 64;
            JoinButton = Ui.Button(joinRow, "Join", Strings.Get("menu.join"), JoinOrCancel, new Vector2(184f, 80f));
            _status = Ui.Label(column, "Status", "", Ui.Small, color: Ui.TextDim).Size(1000f, 72f);
            _status.textWrappingMode = TextWrappingModes.Normal;
            QuitButton = Ui.Button(column, "Quit", Strings.Get("menu.quit"), ScreenRouter.QuitGame, new Vector2(560f, 80f));
            PrimaryButton = PlayButton;

            var build = Ui.Label(root, "Build", Strings.Get("menu.build"), Ui.Small, TextAlignmentOptions.BottomRight, Ui.TextDim);
            build.rectTransform.At(new Vector2(1f, 0f), new Vector2(600f, 48f), new Vector2(-32f, 24f));
        }

        /// <summary>The seed typed in the field; a random one if the field is empty.</summary>
        public ulong Seed
        {
            get
            {
                ulong seed;
                return ulong.TryParse(SeedField.text, NumberStyles.None, CultureInfo.InvariantCulture, out seed) ? seed : RandomSeed();
            }
        }

        /// <summary>Shows why Host or Join failed (null clears it).</summary>
        public void ShowError(string text)
        {
            _error = text;
            Refresh();
        }

        public override void OnShow() { Refresh(); }

        public override void Tick(float dt) { Refresh(); }

        private ClientSession Joining
        {
            get
            {
                var client = Router.Session as ClientSession;
                return client != null && client.State == SessionState.Connecting ? client : null;
            }
        }

        private void Refresh()
        {
            if (_status == null) return;
            var joining = Joining;
            bool idle = joining == null;
            PlayButton.interactable = idle;
            HostButton.interactable = idle;
            SeedField.interactable = idle;
            AddressField.interactable = idle;
            Ui.LabelOf(JoinButton).SetIfChanged(Strings.Get(idle ? "menu.join" : "menu.cancel"));
            if (!idle)
            {
                _status.SetIfChanged(Strings.Format("menu.connecting", joining.Address));
                _status.color = Ui.TextDim;
            }
            else
            {
                _status.SetIfChanged(_error ?? "");
                _status.color = Ui.Bad;
            }
        }

        private void StartRun()
        {
            ShowError(null);
            Router.NewRun(Seed);
        }

        private void HostGame()
        {
            ShowError(null);
            HostSession session;
            try
            {
                session = new HostSession(Router.Data, new TcpTransport(_hostPort), "");
            }
            catch (SocketException)
            {
                ShowError(Strings.Format("menu.error_port", _hostPort));
                return;
            }
            Router.Begin(session);
        }

        private void JoinOrCancel()
        {
            if (Joining != null)
            {
                Router.ToMenu();
                return;
            }
            ShowError(null);
            string host, error;
            int port;
            if (!TcpTransport.TryParseAddress(AddressField.text, out host, out port, out error))
            {
                ShowError(Strings.Get("menu.error_address"));
                return;
            }
            Router.Begin(new ClientSession(Router.Data, new TcpTransport(), "", host + ":" + port));
        }

        private static ulong RandomSeed() { return (ulong)new System.Random().Next(1, 1000000000); }
    }
}
