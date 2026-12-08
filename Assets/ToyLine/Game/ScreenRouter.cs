using System.Collections.Generic;
using ToyLine.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// Owns the game session (solo, hosting or joined) and the UI. Shows the menu when there is no session or while
    /// joining (a failed join goes back to it with the reason), the lobby or the "game over" message for an online
    /// session between or after runs, otherwise the screen for
    /// <see cref="RunSession.Phase"/>; the pause overlay sits on top of everything.
    /// Esc solo pauses: the clock and the active screen stop and <see cref="Time.timeScale"/> drops to 0. Esc online
    /// opens the same overlay as a menu while the game goes on (others are still playing).
    /// </summary>
    public sealed class ScreenRouter : MonoBehaviour
    {
        public static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

        private readonly Dictionary<Phase, GameScreen> _screens = new Dictionary<Phase, GameScreen>();
        private float _gameSpeed = 1f;
        private float _presenceIn;
        private string _presence;

        public GameData Data { get; private set; }
        public GameSession Session { get; private set; }
        /// <summary>Steam, or nothing (<see cref="NullPlatformServices"/>): hosting through it, invites, rich presence.</summary>
        public IPlatformServices Platform { get; private set; }
        public RunSession Run { get { return Session != null ? Session.Run : null; } }
        /// <summary>Where screens send the player's actions: the session.</summary>
        public ICommandSink Sink { get { return Session; } }
        /// <summary>The solo host (M0 tests drive a bot through it); null online.</summary>
        public LocalHost Host { get { var solo = Session as SoloSession; return solo != null ? solo.Host : null; } }
        /// <summary>The clock that ticks the run (solo and host); null on a client.</summary>
        public GameClock Clock { get { return Session != null ? Session.Clock : null; } }
        public GameInput Input { get; private set; }
        public Canvas Canvas { get; private set; }
        public bool IsPaused { get; private set; }
        /// <summary>The online Esc menu is open (the game is not paused).</summary>
        public bool MenuOpen { get; private set; }
        public GameScreen Active { get; private set; }

        public MenuScreen Menu { get; private set; }
        public LobbyScreen Lobby { get; private set; }
        public RoundScreen Round { get; private set; }
        public EndScreen End { get; private set; }
        public EndedScreen Ended { get; private set; }
        public PauseOverlay Pause { get; private set; }

        /// <summary>Time.timeScale while the game is not paused. PlayMode tests raise it to play faster.</summary>
        public float GameSpeed
        {
            get { return _gameSpeed; }
            set
            {
                _gameSpeed = value;
                if (!IsPaused) Time.timeScale = value;
            }
        }

        public GameScreen ScreenFor(Phase phase) { return _screens[phase]; }

        public void Init(GameData data)
        {
            Data = data;
            World3D.Setup(Camera.main, transform);
            Platform = PlatformServices.Create();
            Input = new GameInput();
            Canvas = BuildCanvas();
            EnsureEventSystem();

            var canvasRoot = (RectTransform)Canvas.transform;
            var screens = Ui.Rect(canvasRoot, "Screens").Stretch();
            Menu = Add(new MenuScreen(), screens);
            Lobby = Add(new LobbyScreen(), screens);
            Round = Add(new RoundScreen(), screens);
            _screens[Phase.Build] = Round;
            _screens[Phase.Battle] = Round;
            _screens[Phase.Result] = Round;
            End = Add(new EndScreen(), screens);
            _screens[Phase.Won] = End;
            _screens[Phase.Lost] = End;
            Ended = Add(new EndedScreen(), screens);

            Pause = new PauseOverlay();
            Pause.Build(this, canvasRoot);
            Sync();
        }

        /// <summary>Replaces the platform (tests use a fake one); the old one is shut down.</summary>
        public void SetPlatform(IPlatformServices platform)
        {
            if (Platform != null && Platform != platform) Platform.Shutdown();
            Platform = platform ?? new NullPlatformServices();
            _presence = null;
        }

        /// <summary>A solo run (M0): one player, the local host applies the commands at once.</summary>
        public void NewRun(ulong seed) { Begin(new SoloSession(Data, seed)); }

        /// <summary>Starts showing a session (online ones come from the menu, or from tests). The old one is left.</summary>
        public void Begin(GameSession session)
        {
            if (Session != null && Session != session) Session.Leave();
            Session = session;
            MenuOpen = false;
            SetPaused(false);
            Sync();
        }

        /// <summary>Leaves the session (a host ends it for everyone; M0 has no save) and shows the main menu.</summary>
        public void ToMenu()
        {
            Menu.ShowError(null);
            if (Session != null) Session.Leave();
            Platform.LeaveGame();
            Session = null;
            MenuOpen = false;
            SetPaused(false);
            Sync();
        }

        /// <summary>Esc: pause solo, the menu online (or close either).</summary>
        public void TogglePause()
        {
            if (Session != null && Session.Online)
            {
                SetMenuOpen(!MenuOpen);
                return;
            }
            SetPaused(!IsPaused);
        }

        public void SetPaused(bool paused)
        {
            IsPaused = paused && Run != null && !Session.Online;
            Time.timeScale = IsPaused ? 0f : _gameSpeed;
            if (IsPaused) Pause.Show(Run);
            else if (!MenuOpen) Pause.Hide();
        }

        private void SetMenuOpen(bool open)
        {
            MenuOpen = open && Session != null && Session.Online && Session.State == SessionState.Run;
            if (MenuOpen) Pause.ShowOnline();
            else Pause.Hide();
        }

        /// <summary>Makes the visible screen match the session. Screens call it right after they change the run.</summary>
        public void Sync()
        {
            if (Session != null && Session.JoinError != null)
            {
                // Joining failed before the lobby: back to the menu, which says why.
                Menu.ShowError(Session.JoinError);
                Session.Leave();
                Session = null;
                Platform.LeaveGame();
            }
            GameScreen wanted;
            if (Session == null || Session.State == SessionState.Connecting) wanted = Menu;
            else if (Session.State == SessionState.Ended) wanted = Ended;
            else if (Session.State == SessionState.Lobby) wanted = Lobby;
            else wanted = _screens[Run.Phase];
            if (Session != null && Session.State == SessionState.Run && Active != null && Active != Menu && Active.Holds) wanted = Active;
            if (MenuOpen && (Session == null || Session.State != SessionState.Run)) SetMenuOpen(false);
            if (wanted == Active) return;
            if (Active != null)
            {
                Active.OnHide();
                Active.Root.gameObject.SetActive(false);
            }
            Active = wanted;
            Active.Root.gameObject.SetActive(true);
            Active.OnShow();
        }

        public static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void Update()
        {
            Platform.Update();
            var join = Platform.TakeJoin();
            if (join != null) JoinThroughPlatform(join);
            if (Input.Pause.WasPressedThisFrame() && Run != null && Session.State == SessionState.Run) TogglePause();
            if (Session != null && !IsPaused) Session.Update(Time.deltaTime);
            Sync();
            if (!IsPaused) Active.Tick(Time.deltaTime);
            UpdatePresence();
        }

        /// <summary>
        /// The player accepted an invite or chose "Join game": whatever was on (a solo run, another game) is left, and
        /// the menu shows "Connecting…" until the host answers. The platform has already moved to the new lobby.
        /// </summary>
        private void JoinThroughPlatform(PlatformJoin join)
        {
            if (join.Error != PlatformJoinError.None || join.Transport == null)
            {
                ToMenu();
                Menu.ShowError(JoinErrors.Describe(join.Error));
                return;
            }
            Menu.ShowError(null);
            Begin(new ClientSession(Data, join.Transport, Platform.PlayerName ?? "", join.Address));
        }

        /// <summary>Rich presence, about once a second: what friends see in their friends list.</summary>
        private void UpdatePresence()
        {
            _presenceIn -= Time.unscaledDeltaTime;
            if (_presenceIn > 0f) return;
            _presenceIn = 1f;
            string presence = Presence();
            if (presence == _presence) return;
            _presence = presence;
            Platform.SetRichPresence(presence);
        }

        /// <summary>"Round 5/12 · 3 players", "In the lobby · 2 players", "Solo · Round 3/12"; null in the menu.</summary>
        public string Presence()
        {
            if (Session == null) return null;
            int players = 0;
            foreach (var p in Session.Players) if (p.Connected) players++;
            switch (Session.State)
            {
                case SessionState.Lobby: return Strings.Format("presence.lobby", players, Data.Balance.MaxPlayers);
                case SessionState.Run:
                    if (!Session.Online) return Strings.Format("presence.solo", Run.Round, Run.Config.Rounds);
                    return Strings.Format("presence.round", Run.Round, Run.Config.Rounds, players);
                default: return null;
            }
        }

        private void OnDestroy()
        {
            if (Input != null) Input.Dispose();
            if (Session != null) Session.Leave();
            if (Platform != null) Platform.Shutdown();
            Time.timeScale = 1f;
        }

        private T Add<T>(T screen, RectTransform parent) where T : GameScreen
        {
            screen.Build(this, parent);
            return screen;
        }

        private Canvas BuildCanvas()
        {
            var go = new GameObject("Canvas", typeof(RectTransform)) { layer = Ui.UiLayer };
            go.transform.SetParent(transform, false);
            var canvas = go.AddComponent<Canvas>();
            // Camera space, not overlay: the UI then renders into the camera's target, so a test can capture any
            // resolution into a RenderTexture (T9 screenshots), and effects can sit in front of or behind it.
            var camera = Camera.main;
            canvas.renderMode = camera != null ? RenderMode.ScreenSpaceCamera : RenderMode.ScreenSpaceOverlay;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1f;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        private void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem");
            go.transform.SetParent(transform, false);
            go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }
    }
}
