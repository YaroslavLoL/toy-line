using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace ToyLine.Core.Net
{
    /// <summary>FNV-1a 64, for hashes that travel (data hash, probe).</summary>
    public static class Fnv
    {
        public const ulong Offset = 14695981039346656037UL;
        private const ulong Prime = 1099511628211UL;

        public static ulong Add(ulong h, ulong value)
        {
            unchecked
            {
                for (int i = 0; i < 8; i++)
                {
                    h ^= (byte)(value >> (8 * i));
                    h *= Prime;
                }
                return h;
            }
        }

        public static ulong Add(ulong h, string text)
        {
            unchecked
            {
                foreach (byte b in Encoding.UTF8.GetBytes(text))
                {
                    h ^= b;
                    h *= Prime;
                }
                return h;
            }
        }
    }

    /// <summary>
    /// The hash of the game's data (parts.json, balance.json, arenas.json) that the handshake compares. It hashes the parsed JSON
    /// in a canonical form (keys sorted, no whitespace), so line endings, indentation and key order in a checkout do
    /// not change it, while any changed value does.
    /// </summary>
    public static class DataHash
    {
        public static ulong Of(params string[] jsonTexts)
        {
            ulong h = Fnv.Offset;
            foreach (var text in jsonTexts)
            {
                var sb = new StringBuilder();
                Canonical(JToken.Parse(text), sb);
                h = Fnv.Add(h, sb.ToString());
                h = Fnv.Add(h, (ulong)sb.Length);
            }
            return h;
        }

        /// <summary>The canonical text that <see cref="Of"/> hashes.</summary>
        public static string CanonicalText(string jsonText)
        {
            var sb = new StringBuilder();
            Canonical(JToken.Parse(jsonText), sb);
            return sb.ToString();
        }

        private static void Canonical(JToken token, StringBuilder sb)
        {
            var obj = token as JObject;
            if (obj != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (var p in obj.Properties().OrderBy(p => p.Name, System.StringComparer.Ordinal))
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(new JValue(p.Name).ToString(Newtonsoft.Json.Formatting.None)).Append(':');
                    Canonical(p.Value, sb);
                }
                sb.Append('}');
                return;
            }
            var array = token as JArray;
            if (array != null)
            {
                sb.Append('[');
                for (int i = 0; i < array.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Canonical(array[i], sb);
                }
                sb.Append(']');
                return;
            }
            sb.Append(token.ToString(Newtonsoft.Json.Formatting.None));
        }
    }

    /// <summary>
    /// A fixed bot run whose result every peer computes at start and sends in <see cref="Hello"/>. A build that
    /// simulates differently (another platform or runtime, a changed rule) gets a different probe and is refused at
    /// the door instead of drifting apart mid-run.
    /// </summary>
    public static class DeterminismProbe
    {
        public const ulong Seed = 1;
        public const int Players = 2;

        /// <summary>
        /// Two SynergyBots play seed 1 to the end, player 0's hero steered by <see cref="ScriptedPilot"/> and player 1's by
        /// the AI; hash of the final state, the command log and every fight.
        /// </summary>
        public static ulong Compute(Rules rules)
        {
            int rejected;
            var run = BotRunner.Play(Seed, BotRunner.Team("synergy", Players, Seed), Seed, rules, out rejected, new[] { true, false });
            ulong h = Fnv.Add(Fnv.Offset, run.StateHash());
            h = Fnv.Add(h, (ulong)run.Log.Count);
            foreach (var r in run.History) h = Fnv.Add(h, r.Checksum);
            return h;
        }
    }
}
