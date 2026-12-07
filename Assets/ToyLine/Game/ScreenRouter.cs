using System.Collections.Generic;
using ToyLine.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// Owns the run, its host and clock, and the UI. Shows the menu when there is no run, otherwise the screen for
    /// <see cref="RunSession.Phase"/>; the pause overlay sits on top of everything.
    /// Esc pauses (solo only): the clock and the active screen stop and <see cref="Time.timeScale"/> drops to 0.
    /// </summary>
    public sealed class ScreenRouter : MonoBehaviour
    {
        public static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

        private readonly Dictionary<Phase, GameScreen> _screens = new Dictionary<Phase, GameScreen>();
        private float _gameSpeed = 1f;
        private LocalHost _host;

        public GameData Data { get; private set; }
        public RunSession Run { get { return _host != null ? _host.Run : null; } }
        /// <summary>Where screens send the player's actions. M0: the <see cref="LocalHost"/>.</summary>
        public ICommandSink Sink { get { return _host; } }
        public LocalHost Host { get { return _host; } }
        public GameClock Clock { get; private set; }
        public GameInput Input { get; private set; }
        public Canvas Canvas { get; private set; }
        public bool IsPaused { get; private set; }
        public GameScreen Active { get; private set; }

        public MenuScreen Menu { get; private set; }
        public RoundScreen Round { get; private set; }
        public EndScreen End { get; private set; }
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
            Input = new GameInput();
            Canvas = BuildCanvas();
            EnsureEventSystem();

            var canvasRoot = (RectTransform)Canvas.transform;
            var screens = Ui.Rect(canvasRoot, "Screens").Stretch();
            Menu = Add(new MenuScreen(), screens);
            Round = Add(new RoundScreen(), screens);
            _screens[Phase.Build] = Round;
            _screens[Phase.Battle] = Round;
            End = Add(new EndScreen(), screens);
            _screens[Phase.Won] = End;
            _screens[Phase.Lost] = End;

            Pause = new PauseOverlay();
            Pause.Build(this, canvasRoot);
            Sync();
        }

        /// <summary>A solo run (M0): one player, the local host applies the commands at once.</summary>
        public void NewRun(ulong seed)
        {
            _host = new LocalHost(new RunSession(seed, 1, Data.Balance, Data.Catalog));
            Clock = new GameClock(_host, Data.Balance.TicksPerSecond);
            SetPaused(false);
            Sync();
        }

        /// <summary>Drops the run (M0 has no save) and shows the main menu.</summary>
        public void ToMenu()
        {
            _host = null;
            Clock = null;
            SetPaused(false);
            Sync();
        }

        public void TogglePause() { SetPaused(!IsPaused); }

        public void SetPaused(bool paused)
        {
            IsPaused = paused && Run != null;
            Time.timeScale = IsPaused ? 0f : _gameSpeed;
            if (IsPaused) Pause.Show(Run);
            else Pause.Hide();
        }

        /// <summary>Makes the visible screen match the run's phase. Screens call it right after they change the run.</summary>
        public void Sync()
        {
            GameScreen wanted = Run == null ? Menu : _screens[Run.Phase];
            if (Run != null && Active != null && Active != Menu && Active.Holds) wanted = Active;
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
            if (Input.Pause.WasPressedThisFrame()) TogglePause();
            if (!IsPaused && Clock != null) Clock.Advance(Time.deltaTime);
            Sync();
            if (!IsPaused) Active.Tick(Time.deltaTime);
        }

        private void OnDestroy()
        {
            if (Input != null) Input.Dispose();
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
