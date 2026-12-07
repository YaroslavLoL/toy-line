using System.Collections.Generic;
using ToyLine.Core.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// Before a run online: up to 4 players with their color, name and Ready. A client toggles Ready; the host starts
    /// when everyone is ready (with the menu's seed) and sees the address friends type to join. Leave goes back to the
    /// menu (a host closes the game for all).
    /// </summary>
    public sealed class LobbyScreen : GameScreen
    {
        private readonly List<Image> _swatches = new List<Image>();
        private readonly List<TMP_Text> _names = new List<TMP_Text>();
        private readonly List<TMP_Text> _states = new List<TMP_Text>();
        private TMP_Text _status;
        private TMP_Text _address;

        public Button ReadyButton { get; private set; }
        public Button StartButton { get; private set; }
        public Button LeaveButton { get; private set; }
        public string StatusText { get { return _status.text; } }
        /// <summary>For the host on TCP: the address to tell friends.</summary>
        public string AddressText { get { return _address.text; } }
        public string NameText(int row) { return _names[row].text; }
        public string StateText(int row) { return _states[row].text; }

        protected override void OnBuild(RectTransform root)
        {
            var column = Card(root, new Vector2(1000f, 900f));
            Ui.Label(column, "Title", Strings.Get("lobby.title"), Ui.H1).Size(900f, 100f);
            _address = Ui.Label(column, "Address", "", Ui.Body, color: Ui.Primary).Size(900f, 56f);
            int seats = Router.Data.Balance.MaxPlayers;
            for (int i = 0; i < seats; i++)
            {
                var row = Ui.Row(column, "Seat " + (i + 1), 20f, TextAnchor.MiddleLeft).Size(900f, 76f);
                var swatch = Ui.Panel(row, "Color", Look.PlayerColor(i));
                swatch.Size(40f, 40f);
                _swatches.Add(swatch);
                _names.Add(Ui.Label(row, "Name", "", Ui.Body, TextAlignmentOptions.MidlineLeft).Size(560f, 70f));
                _states.Add(Ui.Label(row, "State", "", Ui.Body, TextAlignmentOptions.MidlineRight, Ui.TextDim).Size(260f, 70f));
            }
            _status = Ui.Label(column, "Status", "", Ui.Small, color: Ui.TextDim).Size(900f, 48f);
            var buttons = Ui.Row(column, "Buttons", 24f).Size(900f, 100f);
            ReadyButton = Ui.Button(buttons, "Ready", Strings.Get("lobby.ready"), ToggleReady, new Vector2(300f, 96f), Ui.Primary, Ui.H2);
            StartButton = Ui.Button(buttons, "Start", Strings.Get("lobby.start"), StartRun, new Vector2(300f, 96f), Ui.Primary, Ui.H2);
            LeaveButton = Ui.Button(buttons, "Leave", Strings.Get("lobby.leave"), () => Router.ToMenu(), new Vector2(260f, 96f));
        }

        public override void OnShow() { Tick(0f); }

        public override void Tick(float dt)
        {
            var session = Router.Session;
            var players = session.Players;
            for (int i = 0; i < _names.Count; i++)
            {
                LobbyPlayer p = i < players.Count ? players[i] : null;
                _swatches[i].color = p != null ? Look.PlayerColor(p.Index) : Ui.SurfaceDark;
                if (p == null)
                {
                    _names[i].SetIfChanged(Strings.Get("lobby.empty"));
                    _names[i].color = Ui.TextDim;
                    _states[i].SetIfChanged("");
                    continue;
                }
                string name = p.Index == session.LocalPlayer ? Strings.Format("lobby.you", p.Name) : p.Name;
                if (p.Index == NetHost.HostPlayer) name = Strings.Format("lobby.host", name);
                _names[i].SetIfChanged(name);
                _names[i].color = Ui.Text;
                bool ready = p.Index == NetHost.HostPlayer || p.Ready;
                _states[i].SetIfChanged(Strings.Get(ready ? "lobby.ready" : "lobby.not_ready"));
                _states[i].color = ready ? Ui.Good : Ui.TextDim;
            }

            _address.SetIfChanged(session.InviteAddress != null ? Strings.Format("lobby.address", session.InviteAddress) : "");
            bool connecting = !session.IsHost && session.LocalPlayer < 0;
            ReadyButton.SetVisible(!session.IsHost && !connecting);
            Ui.LabelOf(ReadyButton).SetIfChanged(Strings.Get(session.Ready ? "lobby.not_ready" : "lobby.ready"));
            StartButton.SetVisible(session.IsHost);
            StartButton.interactable = session.CanStart;
            _status.SetIfChanged(connecting ? Strings.Get("lobby.connecting") : session.IsHost && !session.CanStart ? Strings.Get("lobby.waiting") : "");
            PrimaryButton = session.IsHost ? StartButton : ReadyButton;
        }

        private void ToggleReady() { Router.Session.SetReady(!Router.Session.Ready); }

        private void StartRun() { Router.Session.StartRun(Router.Menu.Seed); }
    }
}
