using System.Collections.Generic;
using System.Globalization;
using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// Writes an online game to the player log (M1-T9), so a friend can send it after a playtest: what the
    /// <see cref="Core.Net.NetHost"/> or <see cref="Core.Net.NetClient"/> notes (<c>desync_detected</c>, players who
    /// leave, refusals), each run's start, and a summary of each finished run (desyncs, traffic). Player.log is in
    /// <c>%USERPROFILE%\AppData\LocalLow\Toy Line\Toy Line\</c> on Windows and <c>~/Library/Logs/Toy Line/Toy Line/</c>
    /// on macOS.
    /// </summary>
    internal sealed class NetLog
    {
        private int _written;
        private RunSession _started;
        private RunSession _ended;

        public static void Write(string line)
        {
            Debug.Log("[ToyLine] " + line);
        }

        /// <summary>Writes the lines added to <paramref name="lines"/> since the last call.</summary>
        public void Forward(IReadOnlyList<string> lines)
        {
            for (; _written < lines.Count; _written++) Write("net: " + lines[_written]);
        }

        /// <summary>Notes the start of a run, and true once when it is over.</summary>
        public bool Ended(RunSession run)
        {
            if (run == null) return false;
            if (!ReferenceEquals(run, _started) && !ReferenceEquals(run, _ended) && !run.IsOver)
            {
                _started = run;
                Write("run started: seed " + run.Seed + ", " + run.PlayerCount + " players");
            }
            if (!run.IsOver || ReferenceEquals(run, _ended)) return false;
            _ended = run;
            return true;
        }

        public static string Kb(long bytes)
        {
            return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        }
    }
}
