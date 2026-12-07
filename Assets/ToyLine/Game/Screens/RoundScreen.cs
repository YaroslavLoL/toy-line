using ToyLine.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ToyLine.Game
{
    /// <summary>
    /// The round (M0-T8), 1920×1080 grey placeholders: the table on top, the belt in the middle, the benches at the
    /// bottom, the HUD above everything. Build: the mouse grabs, places, merges, scraps and moves toys through
    /// <see cref="BuildInput"/>. Battle: <see cref="BattleReplay"/> plays the result back at ×1 or ×2, then Continue.
    /// The last battle of a run is shown too: the screen holds until Continue, then the router shows the end screen.
    /// </summary>
    public sealed class RoundScreen : GameScreen
    {
        public const float TableTop = HudView.Height + 20f;
        public const float BeltTop = 668f;
        public const float BeltHeight = 78f;
        public const float BeltMargin = 60f;
        public const float BenchBottom = 14f;

        private BattleReport _shown;
        private BattleReport _dismissed;
        private double _battleTime;

        public HudView Hud { get; private set; }
        public TableView Table { get; private set; }
        public BeltView Belt { get; private set; }
        public BenchView Bench { get; private set; }
        public HandView Hand { get; private set; }
        public BuildInput Builder { get; private set; }
        /// <summary>The battle on screen, null in Build.</summary>
        public BattleReplay Replay { get; private set; }
        public float BattleSpeed { get; private set; }

        /// <summary>The run ended in a battle the player has not dismissed yet: keep showing it.</summary>
        public override bool Holds
        {
            get { return Run != null && Run.IsOver && Run.LastBattle != null && Run.LastBattle != _dismissed; }
        }

        protected override void OnBuild(RectTransform root)
        {
            var cfg = Router.Data.Balance;
            Table = new TableView(root, cfg.Board, cfg.TicksPerSecond, TableTop);
            Belt = new BeltView(root, BeltTop, BeltHeight, BeltMargin);
            Bench = new BenchView(root, cfg.Build.Frames, cfg.MaxPlayers, BenchBottom);
            Hud = new HudView(root, ToggleReady, Next, SetSpeed, () => Router.TogglePause());
            Hand = new HandView(root);
            Builder = new BuildInput(this);
            BattleSpeed = 1f;
        }

        public override void OnShow()
        {
            _shown = null;
            _dismissed = null;
            Replay = null;
            Table.ClearBattle();
            Builder.Cancel();
            Tick(0f);
        }

        public override void OnHide()
        {
            Hand.Hide();
            Builder.Cancel();
        }

        public override void Tick(float dt)
        {
            var run = Run;
            if (run.Phase == Phase.Build) BuildFrame();
            else BattleFrame(run, dt);
            PrimaryButton = run.Phase == Phase.Build ? Hud.ReadyButton : Hud.ContinueButton;
            Hand.Tick(Time.unscaledDeltaTime);
        }

        /// <summary>Plays the battle on screen to its end at once (tests).</summary>
        public void FinishBattle()
        {
            if (Replay == null) return;
            Replay.PlayToEnd(e => Table.OnEvent(e, Replay));
            Table.Animate(10f, Replay);
            Hud.ShowBattle(Run, Replay, BattleSpeed);
        }

        // ---------------------------------------------------------------- Build

        private void BuildFrame()
        {
            var run = Run;
            int me = Sink.LocalPlayer;
            if (Replay != null)
            {
                Replay = null;
                Table.ClearBattle();
            }
            Vector2 pointer;
            bool hasPointer = ReadMouse(out pointer);

            Table.ShowToys(run, me, Builder.Dragging == BuildInput.DragKind.Toy ? Builder.DraggedToy : -1);
            float fraction = Router.Clock != null ? (float)(Router.Clock.Pending * run.Config.TicksPerSecond) : 0f;
            Belt.Show(run, Mathf.Clamp01(fraction));
            Bench.Show(run, me);
            Hud.ShowBuild(run, me);

            if (hasPointer)
            {
                var moving = Builder.Dragging == BuildInput.DragKind.Toy ? run.FindToy(Builder.DraggedToy) : null;
                Hand.Show(ToLocal(pointer), run.Players[me].Hand, moving != null ? moving.Parts : null);
            }
            else
            {
                Hand.Hide();
            }
        }

        /// <summary>Feeds the mouse to <see cref="BuildInput"/>. False when there is no mouse.</summary>
        private bool ReadMouse(out Vector2 position)
        {
            var mouse = Mouse.current;
            position = Vector2.zero;
            if (mouse == null) return false;
            position = mouse.position.ReadValue();
            if (mouse.leftButton.wasPressedThisFrame) Builder.Press(position);
            if (mouse.leftButton.wasReleasedThisFrame) Builder.Release(position);
            if (mouse.rightButton.wasPressedThisFrame) Ping(position);
            return true;
        }

        public void Ping(Vector2 screen) { Hand.Ping(ToLocal(screen)); }

        private Vector2 ToLocal(Vector2 screen)
        {
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, screen, Router.Canvas.worldCamera, out local);
            return local;
        }

        private void ToggleReady()
        {
            int me = Sink.LocalPlayer;
            if (Run.Phase != Phase.Build) return;
            Sink.Send(Command.SetReady(me, !Run.Players[me].Ready));
        }

        // ---------------------------------------------------------------- Battle

        private void BattleFrame(RunSession run, float dt)
        {
            if (run.LastBattle == null) return;
            if (run.LastBattle != _shown) StartBattle(run);
            Hand.Hide();
            Builder.Cancel();
            float battleDt = dt * BattleSpeed;
            _battleTime += battleDt;
            Replay.AdvanceTo((int)(_battleTime * run.Config.TicksPerSecond), e => Table.OnEvent(e, Replay));
            Table.Animate(battleDt, Replay);
            Hud.ShowBattle(run, Replay, BattleSpeed);
        }

        private void StartBattle(RunSession run)
        {
            _shown = run.LastBattle;
            _battleTime = 0;
            Replay = new BattleReplay(_shown);
            Table.ShowBattle(Replay, run);
            Belt.Clear();
            Bench.Show(run, Sink.LocalPlayer);
        }

        private void SetSpeed(float speed) { BattleSpeed = speed; }

        /// <summary>Continue after the battle: the next round, or the end screen after the last battle of the run.</summary>
        private void Next()
        {
            if (Replay == null || !Replay.IsDone) return;
            if (Run.IsOver) _dismissed = Run.LastBattle;
            else Sink.Continue();
            Router.Sync();
        }
    }
}
