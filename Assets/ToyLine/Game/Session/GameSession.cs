using System.Collections.Generic;
using ToyLine.Core;
using ToyLine.Core.Net;
using UnityEngine;
using Cursor = ToyLine.Core.Net.Cursor;
using Ping = ToyLine.Core.Net.Ping;

namespace ToyLine.Game
{
    public enum SessionState
    {
        /// <summary>Joining: the host has not answered yet (the menu shows it, with Cancel).</summary>
        Connecting,
        /// <summary>Online, between runs: the lobby screen.</summary>
        Lobby,
        /// <summary>A run is on: the round screens.</summary>
        Run,
        /// <summary>Online and over (the host left, the link broke): a message, then the menu.</summary>
        Ended,
    }

    /// <summary>A late answer the hand shows (a client's): the host refused an action, or a teammate grabbed the part first.</summary>
    public enum HandFeedback
    {
        Refused,
        Snatched,
    }

    /// <summary>
    /// One game as the screens see it: solo (<see cref="SoloSession"/>), hosting (<see cref="HostSession"/>) or joined
    /// (<see cref="ClientSession"/>). Screens read <see cref="Run"/> and send what the player does here; they never
    /// learn which kind it is beyond <see cref="Online"/> and <see cref="IsHost"/>. The router calls <see cref="Update"/>
    /// once a frame: it pumps the network and turns time into ticks.
    /// </summary>
    public abstract class GameSession : ICommandSink
    {
        /// <summary>Own cursor at most this often (brief: 20 times a second).</summary>
        public const int CursorIntervalMs = 50;

        private readonly Queue<Ping> _pings = new Queue<Ping>();
        private readonly Queue<HandFeedback> _feedback = new Queue<HandFeedback>();
        private long _lastCursor = long.MinValue;

        protected GameSession(GameData data)
        {
            Data = data;
        }

        public GameData Data { get; private set; }

        /// <summary>The current run (online: also the last one while back in the lobby); null before the first.</summary>
        public abstract RunSession Run { get; }
        public abstract SessionState State { get; }
        public abstract int LocalPlayer { get; }
        public virtual bool Online { get { return false; } }
        public virtual bool IsHost { get { return true; } }

        /// <summary>Why an online game ended (for the message screen).</summary>
        public virtual string EndReason { get { return null; } }

        /// <summary>The game ended because the host quit or could no longer be reached.</summary>
        public virtual bool HostLeft { get { return false; } }

        /// <summary>
        /// Joining failed before the lobby (refused, or the host could not be reached): what to tell the player, in
        /// the menu. Null otherwise.
        /// </summary>
        public virtual string JoinError { get { return null; } }

        /// <summary>The address others type to join this game (a host on TCP); null if there is none.</summary>
        public virtual string InviteAddress { get { return null; } }

        /// <summary>How far the run is into its next tick (0..1), to move the belt between ticks.</summary>
        public abstract float TickFraction { get; }

        /// <summary>The solo/host clock (null on a client: the host's steps pace it).</summary>
        public virtual GameClock Clock { get { return null; } }

        /// <summary>
        /// <paramref name="dt"/>: game time since the last frame (scaled; 0 while paused). The network runs on real
        /// time (<see cref="NowMs"/>), so latency and timeouts do not depend on the game speed.
        /// </summary>
        public abstract void Update(float dt);

        protected static long NowMs { get { return (long)(Time.realtimeSinceStartupAsDouble * 1000.0); } }

        // ---------------------------------------------------------------- the player's actions

        public abstract CommandResult Send(Command command);

        /// <summary>After a fight's result: solo moves on at once; online it is the player's Continue vote.</summary>
        public abstract void Continue();

        /// <summary>What the local player holds, as the screen should show it (a client shows a grab at once).</summary>
        public virtual PartStack Hand { get { return Run.Players[LocalPlayer].Hand; } }

        /// <summary>A belt part the local player has grabbed and the run does not show as taken yet.</summary>
        public virtual bool Takes(int instanceId) { return false; }

        // ---------------------------------------------------------------- the hero

        private ArenaSim _aimFight;
        private int _aimSentTick = -1;

        /// <summary>
        /// What the keys say for the local player's hero this frame, while they steer it. Solo and hosting it goes
        /// as a Steer command whenever it changes; a change of aim alone at most once a fight tick, so the log keeps
        /// what the fight sees, not every mouse move. A client sends it to the host once a tick instead
        /// (<see cref="ClientSession"/>).
        /// </summary>
        public virtual void Steer(Intent intent)
        {
            var run = Run;
            var fight = run != null ? run.Fight : null;
            if (fight == null) return;
            int me = LocalPlayer;
            var held = run.IntentOf(me);
            if (intent.Equals(held)) return;
            bool aimOnly = intent.MoveX == held.MoveX && intent.MoveY == held.MoveY && intent.Attack == held.Attack
                && intent.Dash == held.Dash && intent.Wind == held.Wind;
            if (aimOnly && fight == _aimFight && fight.Tick == _aimSentTick) return;
            if (!Send(Command.Steer(me, intent)).Accepted) return;
            _aimFight = fight;
            _aimSentTick = fight.Tick;
        }

        /// <summary>The player does not steer their hero this frame (it is down, on autopilot, or the fight is over).</summary>
        public virtual void NotSteering() { }

        /// <summary>
        /// Counts the moments the hero's intent is read: a press shorter than that is held until the next one, so a
        /// click or a tap on Space is never lost. Solo and hosting it is the fight's tick; a client counts the inputs it
        /// has sent.
        /// </summary>
        public virtual int InputTick
        {
            get
            {
                var fight = Run != null ? Run.Fight : null;
                return fight != null ? fight.Tick : 0;
            }
        }

        /// <summary>
        /// Where the local player's hero will be once the host has the inputs on their way (a client: the confirmed
        /// fight is behind by the round trip): <paramref name="now"/> with the inputs sent, <paramref name="ahead"/> one
        /// input later, and <paramref name="k"/> of the way between them to draw it. False solo and hosting, where the
        /// hero moves at once.
        /// </summary>
        public virtual bool PredictHero(out Fighter now, out Fighter ahead, out float k)
        {
            now = null;
            ahead = null;
            k = 0f;
            return false;
        }

        // ---------------------------------------------------------------- online

        /// <summary>Everyone in the game by player index (name, ready, still connected). Solo: just the player.</summary>
        public abstract IReadOnlyList<LobbyPlayer> Players { get; }

        public string NameOf(int player)
        {
            var players = Players;
            if (players != null)
                foreach (var p in players)
                    if (p.Index == player && !string.IsNullOrEmpty(p.Name)) return p.Name;
            return "Player " + (player + 1);
        }

        public virtual int ContinueVotes { get { return 0; } }
        public virtual int Voters { get { return 1; } }
        public virtual bool VotedContinue { get { return false; } }

        /// <summary>Other players' cursors, in reference canvas units (1920×1080).</summary>
        public virtual IReadOnlyDictionary<int, Cursor> Cursors { get { return NoCursors; } }

        private static readonly Dictionary<int, Cursor> NoCursors = new Dictionary<int, Cursor>();

        /// <summary>Our cursor and what is in hand; sent at most every <see cref="CursorIntervalMs"/> (unreliable).</summary>
        public void SendCursor(Vector2 reference, PartStack held)
        {
            if (!Online) return;
            long now = NowMs;
            if (now - _lastCursor < CursorIntervalMs) return;
            _lastCursor = now;
            WriteCursor(Mathf.RoundToInt(reference.x), Mathf.RoundToInt(reference.y), held.IsEmpty ? null : held.Def.Id, held.IsEmpty ? 0 : held.Stars);
        }

        protected virtual void WriteCursor(int x, int y, string held, int stars) { }

        /// <summary>A "!" for the others (cosmetic, not a Core command); the screen shows our own at once.</summary>
        public void SendPing(PingTarget target, int id, Vector2 reference)
        {
            if (!Online) return;
            WritePing(new Ping { Player = LocalPlayer, Target = target, Id = id, X = Mathf.RoundToInt(reference.x), Y = Mathf.RoundToInt(reference.y) });
        }

        protected virtual void WritePing(Ping ping) { }

        protected void Pinged(Ping ping) { _pings.Enqueue(ping); }

        /// <summary>The others' pings to show since the last call.</summary>
        public bool TakePing(out Ping ping)
        {
            if (_pings.Count > 0)
            {
                ping = _pings.Dequeue();
                return true;
            }
            ping = null;
            return false;
        }

        protected void Feedback(HandFeedback f) { _feedback.Enqueue(f); }

        public bool TakeFeedback(out HandFeedback f)
        {
            if (_feedback.Count > 0)
            {
                f = _feedback.Dequeue();
                return true;
            }
            f = default(HandFeedback);
            return false;
        }

        // ---------------------------------------------------------------- lobby and leaving

        /// <summary>Host: everyone is ready.</summary>
        public virtual bool CanStart { get { return false; } }
        public virtual void SetReady(bool ready) { }
        public virtual bool Ready { get { return false; } }
        public virtual void StartRun(ulong seed) { }

        /// <summary>Host, after a run: everyone back to the lobby.</summary>
        public virtual void BackToLobby() { }

        /// <summary>The player quits this game (a host ends it for everyone). Safe to call more than once.</summary>
        public virtual void Leave() { }
    }
}
