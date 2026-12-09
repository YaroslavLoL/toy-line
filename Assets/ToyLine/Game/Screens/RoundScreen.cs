using ToyLine.Core;
using ToyLine.Core.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using Ping = ToyLine.Core.Net.Ping;

namespace ToyLine.Game
{
    /// <summary>
    /// The round, on a 3D table (M1.5-D3): the arena far away, the belt in the middle, the benches along the players'
    /// edge, the HUD over the top of the screen; the camera is aimed so the table fills the screen under the HUD at any
    /// aspect. Build: the mouse grabs, places, merges, swaps and scraps (parts, and toys dropped on the bin) through
    /// <see cref="BuildInput"/>; the toys stand in their start formation on the round's map (<see cref="ArenaView"/>
    /// shows its obstacles); Space is Ready. The fight (M1.5-A5): the camera flies to the arena in
    /// <see cref="FlightSeconds"/> (and back for the next Build), <see cref="ArenaView"/> shows
    /// <see cref="RunSession.Fight"/> in 3D as it ticks, the player steers their hero (<see cref="HeroControl"/>) and
    /// <see cref="FightHud"/> shows their hero, their teammates', the countdown and the result; the result waits for
    /// Continue. Online (M1.5-A6) a client's keys go to the host once a tick and its own hero is drawn where the inputs on
    /// their way will put it (<see cref="GameSession.PredictHero"/>); everyone else as the host's steps say. The last fight of a run
    /// is shown too: the screen holds until Continue, then the router shows the end screen. Online (M1-T6) the other
    /// benches are the teammates', their cursors and pings show, Continue is a vote, and Esc opens a menu without pausing.
    /// </summary>
    public sealed class RoundScreen : GameScreen
    {
        /// <summary>How long the camera takes to fly between the table and the arena (plan: 0.8 s).</summary>
        public const float FlightSeconds = 0.8f;

        private ArenaSim _dismissed;
        /// <summary>0: the camera shows the whole table, 1: the arena.</summary>
        private float _toArena;

        public RoundWorld World { get; private set; }
        public HudView Hud { get; private set; }
        public FightHud FightHud { get; private set; }
        public TableView Table { get; private set; }
        public ArenaView Arena { get; private set; }
        public HeroControl Hero { get; private set; }
        public BeltView Belt { get; private set; }
        public BenchView Bench { get; private set; }
        public CursorsView Cursors { get; private set; }
        public HandView Hand { get; private set; }
        public HoverView Hover { get; private set; }
        public BuildInput Builder { get; private set; }
        private GameSession Session { get { return Router.Session; } }

        /// <summary>The run ended in a fight the player has not dismissed yet: keep showing it.</summary>
        public override bool Holds
        {
            get { return Run != null && Run.IsOver && Run.Fight != null && Run.Fight != _dismissed; }
        }

        protected override void OnBuild(RectTransform root)
        {
            var cfg = Router.Data.Balance;
            var camera = Router.Canvas.worldCamera;
            World = new RoundWorld(Router.transform, cfg.Arena, cfg.Build.Frames, cfg.MaxPlayers);
            Table = new TableView(World);
            Arena = new ArenaView(root, World, camera);
            Belt = new BeltView(root, World, camera);
            Bench = new BenchView(root, World, camera, cfg.Build.Frames, cfg.MaxPlayers);
            Hover = new HoverView(root, World);
            FightHud = new FightHud(root, cfg.MaxPlayers);
            Hud = new HudView(root, ToggleReady, Next, () => Router.TogglePause());
            Cursors = new CursorsView(root, World, Bench, camera);
            Hand = new HandView(root, World);
            Builder = new BuildInput(this);
            Hero = new HeroControl(World);
        }

        /// <summary>Where the camera is between the table (0) and the arena (1).</summary>
        public float ToArena { get { return _toArena; } }

        public override void OnShow()
        {
            _dismissed = null;
            World.Visible = true;
            Arena.ClearFight();
            _toArena = Run != null && Run.Phase != Phase.Build ? 1f : 0f;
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
            FightHud.Hide();
            Arena.ShowAim(false, 0, 0, Color.white);
            World.Visible = false;
        }

        public override void Tick(float dt)
        {
            var run = Run;
            Aim(run);
            Feedback();
            if (run.Phase == Phase.Build) BuildFrame();
            else FightFrame(run, dt);
            PrimaryButton = run.Phase == Phase.Build ? Hud.ReadyButton : Hud.ContinueButton;
            Hand.Tick(Time.unscaledDeltaTime);
            Cursors.TickPings(Time.unscaledDeltaTime);
        }

        /// <summary>
        /// Keeps the table framed under the HUD, or the arena between the HUD and the fight's cards, flying between the
        /// two: the bars are <see cref="HudView.Height"/> and <see cref="FightHud.Height"/> reference pixels tall, scaled
        /// like the canvas (half by width, half by height, from 1920×1080).
        /// </summary>
        private void Aim(RunSession run)
        {
            var camera = Router.Canvas.worldCamera;
            if (camera == null) return;
            float w = camera.pixelWidth, h = camera.pixelHeight;
            if (w < 1f || h < 1f) return;
            float target = run.Phase == Phase.Build ? 0f : 1f;
            _toArena = Mathf.MoveTowards(_toArena, target, Time.unscaledDeltaTime / FlightSeconds);
            float scale = Mathf.Sqrt(w / ScreenRouter.ReferenceResolution.x * (h / ScreenRouter.ReferenceResolution.y));
            World.Aim(camera, HudView.Height * scale / h, FightHud.Height * scale / h, _toArena);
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
            while (Session.TakePing(out ping))
            {
                Vector3 at;
                if (Cursors.PointOf(new TablePoint { Bench = ping.Bench, X = ping.X, Y = ping.Y }, out at)) Cursors.Ping(at, Look.PlayerColor(ping.Player));
            }
        }

        // ---------------------------------------------------------------- Build

        private void BuildFrame()
        {
            var run = Run;
            int me = Session.LocalPlayer;
            Vector2 pointer;
            bool hasPointer = ReadMouse(out pointer);
            if (!Router.MenuOpen && Input.Ready.WasPressedThisFrame()) ToggleReady();

            Arena.ClearFight();
            Arena.ShowMap(run.Map);
            Arena.ShowAim(false, 0, 0, Color.white);
            FightHud.Hide();
            Table.ShowToys(run, Builder.Dragging == BuildInput.DragKind.Toy ? Builder.DraggedToy : -1);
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
                TablePoint at;
                Vector3 point;
                if (TableAt(pointer, out at, out point)) Session.SendCursor(at, hand);
            }
            else
            {
                Hand.Hide();
                Hover.Hide();
            }
            if (Session.Online) Cursors.Show(Session.Cursors, run, Session, Time.unscaledDeltaTime);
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

        /// <summary>Right click: a ring and a "!" on the table here for everyone, on whatever is under the pointer (a part, a toy or the table).</summary>
        public void Ping(Vector2 screen)
        {
            TablePoint at;
            Vector3 point;
            if (!TableAt(screen, out at, out point)) return;
            Cursors.Ping(point, Hand.Color);
            var camera = Router.Canvas.worldCamera;
            var target = PingTarget.Cell;
            int id = -1;
            bool build = Run.Phase == Phase.Build;
            int part = build ? Belt.PartAt(screen, camera) : 0;
            int toy = build ? Builder.ToyUnder(screen) : -1;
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
            Session.SendPing(target, id, at);
        }

        /// <summary>
        /// Where a screen point's ray meets the table (at <see cref="RoundWorld.CursorHeight"/>), and that point in the
        /// table coordinates every machine agrees on (<see cref="TablePoint"/>).
        /// </summary>
        public bool TableAt(Vector2 screen, out TablePoint at, out Vector3 point)
        {
            at = default(TablePoint);
            var camera = Router.Canvas.worldCamera;
            if (camera == null || !RoundWorld.OnPlane(camera.ScreenPointToRay(screen), RoundWorld.CursorHeight, out point))
            {
                point = Vector3.zero;
                return false;
            }
            at = World.ToTable(point, Bench.SeatPlayer);
            return true;
        }

        private Vector2 ToLocal(Vector2 screen)
        {
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, screen, Router.Canvas.worldCamera, out local);
            return local;
        }

        private void ToggleReady()
        {
            int me = Session.LocalPlayer;
            if (Run.Phase != Phase.Build) return;
            var result = Session.Send(Command.SetReady(me, !Run.Players[me].Ready));
            if (!result.Accepted) Hand.Shake();
        }

        // ---------------------------------------------------------------- the fight

        private void FightFrame(RunSession run, float dt)
        {
            Cursors.Hide();
            Hover.Hide();
            Hand.Hide();
            Builder.Cancel();
            if (run.Fight == null) return;
            Belt.Clear();
            Table.HideToys();
            Bench.Show(run, Session.LocalPlayer, Session.NameOf);
            Hero.Frame(run, Session, Input, Router.Canvas.worldCamera, Router.MenuOpen);
            Arena.ShowMap(run.Fight.Layout);
            Fighter now, ahead;
            float k;
            if (Hero.Steering && Session.PredictHero(out now, out ahead, out k)) Arena.ShowFight(run, Session.TickFraction, dt, now, ahead, k);
            else Arena.ShowFight(run, Session.TickFraction, dt);
            var aim = Hero.Current;
            Arena.ShowAim(Hero.Steering && Hero.PointerAims, aim.AimX, aim.AimY, Look.PlayerColor(Session.LocalPlayer));
            Hud.ShowFight(run, Session);
            FightHud.Show(run, Session);
        }

        /// <summary>
        /// Continue after the fight's result: the next round (online: our vote for it), or the end screen after the
        /// last fight of the run.
        /// </summary>
        private void Next()
        {
            if (Run.Phase == Phase.Battle || Run.Fight == null) return;
            if (Run.IsOver) _dismissed = Run.Fight;
            else Session.Continue();
            Router.Sync();
        }
    }
}
