using System;
using System.Collections.Generic;

namespace ToyLine.Core.Net
{
    /// <summary>
    /// A client's own hero ahead of the host (plan M1.5, "Свій герой реагує одразу"). The client's run is the
    /// confirmed one: it moves only by the host's steps, a little behind the host. The inputs the client has sent and
    /// the host has not applied yet (as of the steps applied, <see cref="NetClient.InputAck"/>) will be applied one a
    /// tick right after the confirmed tick, so playing them on a copy of the confirmed fight shows where the hero will
    /// be, without waiting for the round trip. The other players keep their last confirmed intents (without a dash),
    /// and the AI moves everyone else in the copy as it will on the host. Only the own hero is drawn from the copy; at
    /// most <see cref="MaxTicks"/> inputs are played, so a long hitch does not run the copy far ahead.
    /// </summary>
    public sealed class HeroPrediction
    {
        public const int MaxTicks = 15;

        private readonly List<int> _seqs = new List<int>();
        private readonly List<Intent> _sent = new List<Intent>();
        private Intent[] _inputs = new Intent[0];

        /// <summary>Inputs sent and not applied by the host yet.</summary>
        public int Pending { get { return _seqs.Count; } }

        /// <summary>An input went to the host.</summary>
        public void Sent(int seq, Intent intent)
        {
            if (seq <= 0) return;
            _seqs.Add(seq);
            _sent.Add(intent);
        }

        /// <summary>The host has applied our inputs up to <paramref name="seq"/> (in the steps applied so far).</summary>
        public void Acked(int seq)
        {
            int n = 0;
            while (n < _seqs.Count && _seqs[n] <= seq) n++;
            if (n == 0) return;
            _seqs.RemoveRange(0, n);
            _sent.RemoveRange(0, n);
        }

        /// <summary>A new fight or a new run: nothing sent before counts any more.</summary>
        public void Clear()
        {
            _seqs.Clear();
            _sent.Clear();
        }

        /// <summary>
        /// Plays the pending inputs on a copy of <paramref name="run"/>'s fight, then <paramref name="next"/> (what the
        /// keys say now, not sent yet) for one tick more. <paramref name="now"/> is the hero after the inputs sent,
        /// <paramref name="ahead"/> after <paramref name="next"/> too: the screen draws the hero between them. False when
        /// there is no fight going on or the player has no hero in it.
        /// </summary>
        public bool Predict(RunSession run, int player, Intent next, out Fighter now, out Fighter ahead)
        {
            now = null;
            ahead = null;
            if (run == null || run.Phase != Phase.Battle || run.Fight == null || run.Fight.IsOver) return false;
            if (run.Fight.HeroOf(player) == null) return false;
            var sim = run.Fight.Clone();
            if (_inputs.Length != run.PlayerCount) _inputs = new Intent[run.PlayerCount];
            for (int p = 0; p < _inputs.Length; p++)
            {
                _inputs[p] = run.IntentOf(p);
                _inputs[p].Dash = false;
            }
            int n = Math.Min(_sent.Count, MaxTicks);
            for (int i = 0; i < n; i++)
            {
                _inputs[player] = _sent[i];
                sim.Step(_inputs);
            }
            now = sim.HeroOf(player).Copy();
            _inputs[player] = next;
            sim.Step(_inputs);
            ahead = sim.HeroOf(player).Copy();
            return true;
        }
    }
}
