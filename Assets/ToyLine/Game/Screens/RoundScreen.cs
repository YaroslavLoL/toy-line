using ToyLine.Core;
using ToyLine.Core.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using Ping = ToyLine.Core.Net.Ping;

namespace ToyLine.Game
{
    /// <summary>
    /// The round, on a 3D table (M1.5-D3): the board far away, the belt in the middle, the benches along the players'
    /// edge, the HUD over the top of the screen; the camera is aimed so the table fills the screen under the HUD at any
    /// aspect. Build: the mouse grabs, places, merges, scraps and moves toys through
    /// <see cref="BuildInput"/>; Space is Ready. Battle: <see cref="BattleReplay"/> plays the result back at ×1 or ×2,
    /// then Continue. The last battle of a run is shown too: the screen holds until Continue, then the router shows the
    /// end screen. Online (M1-T6) the other benches are the teammates', their cursors and pings show, Continue and ×2
    /// are votes, and Esc opens a menu without pausing.
    /// </summary>
    public sealed class RoundScreen : GameScreen
    {
        private BattleReport _shown;
        private BattleReport _dismissed;
        private double _battleTime;
        private float _soloSpeed = 1f;

        public RoundWorld World { get; private set; }
        public HudView Hud { get; private set; }
        public TableView Table { get; private set; }
        public BeltView Belt { get; private set; }
        public BenchView Bench { get; private set; }
        public CursorsView Cursors { get; private set; }
        public HandView Hand { get; private set; }
        public HoverView Hover { get; private set; }
        public BuildInput Builder { get; private set; }
        /// <summary>The battle on screen, null in Build.</summary>
        public BattleReplay Replay { get; private set; }

        /// <summary>Playback speed: the player's choice solo, ×2 online only when everyone voted for it.</summary>
        public float BattleSpeed
        {
            get { return Session != null && Session.Online ? (Session.Fast ? 2f : 1f) : _soloSpeed; }
        }

        private GameSession Session { get { return Router.Session; } }

        /// <summary>The run ended in a battle the player has not dismissed yet: keep showing it.</summary>
        public override bool Holds
        {
            get { return Run != null && Run.IsOver && Run.LastBattle != null && Run.LastBattle != _dismissed; }
        }

        protected override void OnBuild(RectTransform root)
        {
            var cfg = Router.Data.Balance;
            var camera = Router.Canvas.worldCamera;
            World = new RoundWorld(Router.transform, cfg.Board, cfg.Build.Frames, cfg.MaxPlayers);
            Table = new TableView(root, World, camera, cfg.TicksPerSecond);
            Belt = new BeltView(root, World, camera);
            Bench = new BenchView(root, World, camera, cfg.Build.Frames, cfg.MaxPlayers);
            Hover = new HoverView(root, World);
            Hud = new HudView(root, ToggleReady, Next, SetSpeed, () => Router.TogglePause());
            Cursors = new CursorsView(root);
            Hand = new HandView(root, World);
            Builder = new BuildInput(this);
            _soloSpeed = 1f;
        }

        public override void OnShow()
        {
            _shown = null;
            _dismissed = null;
            Replay = null;
            World.Visible = true;
            Table.ClearBattle();
            Builder.Cancel();
            Hud.SetOnline(Session.Online);
            Hand.Color = Look.PlayerColor(Session.LocalPlayer);
            Tick(0f);
        }

        public override void OnHide()
        {
            Hand.Hide();
            Hover.Hide();
            Cursors.Hide();
            Builder.Cancel();
            World.Visible = false;
        }

        public override void Tick(float dt)
        {
            var run = Run;
            Aim();
            Feedback();
            if (run.Phase == Phase.Build) BuildFrame();
            else BattleFrame(run, dt);
            PrimaryButton = run.Phase == Phase.Build ? Hud.ReadyButton : Hud.ContinueButton;
            Hand.Tick(Time.unscaledDeltaTime);
        }

        /// <summary>
        /// Keeps the table framed under the HUD: the HUD is <see cref="HudView.Height"/> reference pixels tall, scaled
        /// like the canvas (half by width, half by height, from 1920×1080).
        /// </summary>
        private void Aim()
        {
            var camera = Router.Canvas.worldCamera;
            if (camera == null) return;
            float w = camera.pixelWidth, h = camera.pixelHeight;
            if (w < 1f || h < 1f) return;
            float scale = Mathf.Sqrt(w / ScreenRouter.ReferenceResolution.x * (h / ScreenRouter.ReferenceResolution.y));
            World.Aim(camera, HudView.Height * scale / h);
        }

        /// <summary>Plays the battle on screen to its end at once (tests).</summary>
        public void FinishBattle()
        {
            if (Replay == null) return;
            Replay.PlayToEnd(e => Table.OnEvent(e, Replay));
            Table.Animate(10f, Replay);
            ShowBattleHud(Run);
        }

        /// <summary>Late answers from the host (shake, "snatched!") and the others' pings.</summary>
        private void Feedback()
        {
            HandFeedback f;
            while (Session.TakeFeedback(out f))
            {
                if (f == HandFeedback.Snatched) Hand.Snatched();
                else Hand.Shake();
            }
            ToyLine.Core.Net.Ping ping;
            while (Session.TakePing(out ping)) Hand.Ping(FromReference(new Vector2(ping.X, ping.Y)), Look.PlayerColor(ping.Player));
        }

        // ---------------------------------------------------------------- Build

        private void BuildFrame()
        {
            var run = Run;
            int me = Session.LocalPlayer;
            if (Replay != null)
            {
                Replay = null;
                Table.ClearBattle();
            }
            Vector2 pointer;
            bool hasPointer = ReadMouse(out pointer);
            if (!Router.MenuOpen && Input.Ready.WasPressedThisFrame()) ToggleReady();

            Table.ShowToys(run, me, Builder.Dragging == BuildInput.DragKind.Toy ? Builder.DraggedToy : -1);
            Belt.Show(run, Mathf.Clamp01(Session.TickFraction), Session.Takes);
            Bench.Show(run, me, Session.NameOf);
            Hud.ShowBuild(run, me);

            var hand = Session.Hand;
            if (hasPointer)
            {
                var local = ToLocal(pointer);
                var moving = Builder.Dragging == BuildInput.DragKind.Toy ? run.FindToy(Builder.DraggedToy) : null;
                var toyAt = Vector3.zero;
                bool lifted = moving != null && Builder.DragPosition(pointer, out toyAt);
                Hand.Show(local, Router.Canvas.worldCamera.ScreenPointToRay(pointer), hand, lifted ? moving.Parts : null, toyAt);
                if (Router.MenuOpen) Hover.Hide();
                else Hover.Show(Builder.TargetAt(pointer), this, run, local, Hand.Color);
                Session.SendCursor(ToReference(local), hand);
            }
            else
            {
                Hand.Hide();
                Hover.Hide();
            }
            if (Session.Online) Cursors.Show(Session.Cursors, run, Session, FromReference, Time.unscaledDeltaTime);
        }

        /// <summary>Feeds the mouse to <see cref="BuildInput"/> (not while the online menu is open). False when there is no mouse.</summary>
        private bool ReadMouse(out Vector2 position)
        {
            var mouse = Mouse.current;
            position = Vector2.zero;
            if (mouse == null) return false;
            position = mouse.position.ReadValue();
            if (Router.MenuOpen) return true;
            if (mouse.leftButton.wasPressedThisFrame) Builder.Press(position);
            if (mouse.leftButton.wasReleasedThisFrame) Builder.Release(position);
            if (mouse.rightButton.wasPressedThisFrame) Ping(position);
            return true;
        }

        /// <summary>Right click: a "!" here for everyone, on whatever is under the pointer (a part, a toy or a cell).</summary>
        public void Ping(Vector2 screen)
        {
            var local = ToLocal(screen);
            Hand.Ping(local);
            var camera = Router.Canvas.worldCamera;
            var target = PingTarget.Cell;
            int id = -1;
            bool build = Run.Phase == Phase.Build;
            int part = build ? Belt.PartAt(screen, camera) : 0;
            int toy = build ? Builder.ToyUnder(screen) : -1;
            int x, y;
            if (part != 0)
            {
                target = PingTarget.Part;
                id = part;
            }
            else if (toy >= 0)
            {
                target = PingTarget.Toy;
                id = toy;
            }
            else if (Table.CellAt(screen, camera, out x, out y))
            {
                id = y * Run.Config.Board.Columns + x;
            }
            Session.SendPing(target, id, ToReference(local));
        }

        private Vector2 ToLocal(Vector2 screen)
        {
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, screen, Router.Canvas.worldCamera, out local);
            return local;
        }

        /// <summary>Local units of this screen → reference units (1920×1080, origin bottom-left), the same on every machine.</summary>
        public Vector2 ToReference(Vector2 local)
        {
            var r = Root.rect;
            return new Vector2((local.x - r.xMin) / r.width * ScreenRouter.ReferenceResolution.x, (local.y - r.yMin) / r.height * ScreenRouter.ReferenceResolution.y);
        }

        public Vector2 FromReference(Vector2 reference)
        {
            var r = Root.rect;
            return new Vector2(r.xMin + reference.x / ScreenRouter.ReferenceResolution.x * r.width, r.yMin + reference.y / ScreenRouter.ReferenceResolution.y * r.height);
        }

        private void ToggleReady()
        {
            int me = Session.LocalPlayer;
            if (Run.Phase != Phase.Build) return;
            var result = Session.Send(Command.SetReady(me, !Run.Players[me].Ready));
            if (!result.Accepted) Hand.Shake();
        }

        // ---------------------------------------------------------------- Battle

        private void BattleFrame(RunSession run, float dt)
        {
            Cursors.Hide();
            Hover.Hide();
            if (run.LastBattle == null) return;
            if (run.LastBattle != _shown) StartBattle(run);
            Hand.Hide();
            Builder.Cancel();
            float battleDt = dt * BattleSpeed;
            _battleTime += battleDt;
            Replay.AdvanceTo((int)(_battleTime * run.Config.TicksPerSecond), e => Table.OnEvent(e, Replay));
            Table.Animate(battleDt, Replay);
            ShowBattleHud(run);
        }

        private void ShowBattleHud(RunSession run)
        {
            if (Session.Online) Hud.ShowBattle(run, Replay, Session);
            else Hud.ShowBattle(run, Replay, _soloSpeed);
        }

        private void StartBattle(RunSession run)
        {
            _shown = run.LastBattle;
            _battleTime = 0;
            Replay = new BattleReplay(_shown);
            Table.ShowBattle(Replay, run);
            Belt.Clear();
            Bench.Show(run, Session.LocalPlayer, Session.NameOf);
        }

        /// <summary>Solo: ×1 or ×2. Online: the ×2 button turns our vote for ×2 on or off.</summary>
        private void SetSpeed(float speed)
        {
            if (Session.Online) Session.VoteFast(!Session.VotedFast);
            else _soloSpeed = speed;
        }

        /// <summary>
        /// Continue after the battle: the next round (online: our vote for it), or the end screen after the last
        /// battle of the run.
        /// </summary>
        private void Next()
        {
            if (Replay == null || !Replay.IsDone) return;
            if (Run.IsOver) _dismissed = Run.LastBattle;
            else Session.Continue();
            Router.Sync();
        }
    }
}
