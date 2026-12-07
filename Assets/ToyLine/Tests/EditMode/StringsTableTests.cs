using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    /// <summary>
    /// <c>Data/Strings.csv</c> is the only source of player-facing text (M0-T7, as in Blind Lot). The game code names
    /// keys as string literals shaped like <c>menu.play</c>; these tests read the code as text, so they also run under
    /// dotnet. Part names are data (<c>parts.json</c>), not rows of the table. The one exception are family names,
    /// built in code from the prefix and the enum: <c>family.&lt;family&gt;</c> (M0-T8).
    /// </summary>
    public class StringsTableTests
    {
        private static readonly Regex KeyLiteral = new Regex(@"""([a-z][a-z0-9_]*(?:\.[a-z0-9_]+)+)""");
        private const string FamilyPrefix = "family.";

        private static Dictionary<string, string> ReadTable()
        {
            var table = new Dictionary<string, string>();
            var lines = File.ReadAllLines(Path.Combine(TestData.DataDir, "Strings.csv"));
            Assert.AreEqual("key,en", lines[0], "Header row");
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                int comma = lines[i].IndexOf(',');
                Assert.Greater(comma, 0, "Line " + (i + 1) + " has no key");
                string key = lines[i].Substring(0, comma);
                string value = lines[i].Substring(comma + 1);
                if (value.StartsWith("\"", StringComparison.Ordinal))
                {
                    Assert.IsTrue(value.Length >= 2 && value.EndsWith("\"", StringComparison.Ordinal), "Line " + (i + 1) + ": unclosed quote (multi-line values are not allowed; write \\n)");
                    value = value.Substring(1, value.Length - 2).Replace("\"\"", "\"");
                }
                Assert.IsFalse(table.ContainsKey(key), "Duplicate key " + key);
                table.Add(key, value);
            }
            return table;
        }

        private static Dictionary<string, List<string>> KeysInGameCode()
        {
            string gameDir = Path.Combine(Directory.GetParent(TestData.DataDir).FullName, "Game");
            var used = new Dictionary<string, List<string>>();
            foreach (var file in Directory.GetFiles(gameDir, "*.cs", SearchOption.AllDirectories))
            {
                foreach (Match m in KeyLiteral.Matches(File.ReadAllText(file)))
                {
                    List<string> files;
                    if (!used.TryGetValue(m.Groups[1].Value, out files)) used[m.Groups[1].Value] = files = new List<string>();
                    files.Add(Path.GetFileName(file));
                }
            }
            return used;
        }

        [Test]
        public void EveryKeyTheGameUsesIsInTheTable()
        {
            var table = ReadTable();
            var missing = KeysInGameCode().Where(kv => !table.ContainsKey(kv.Key))
                .Select(kv => kv.Key + " (" + string.Join(", ", kv.Value.Distinct()) + ")").ToList();
            CollectionAssert.IsEmpty(missing, "Keys used in Assets/ToyLine/Game but missing from Strings.csv");
        }

        [Test]
        public void EveryRowIsUsedByTheGame()
        {
            var used = KeysInGameCode();
            var unused = ReadTable().Keys.Where(k => !k.StartsWith(FamilyPrefix, StringComparison.Ordinal) && !used.ContainsKey(k)).ToList();
            CollectionAssert.IsEmpty(unused, "Rows of Strings.csv that no game code names");
        }

        [Test]
        public void EveryFamilyHasExactlyOneName()
        {
            var families = Families.All.Select(f => FamilyPrefix + f.ToString().ToLowerInvariant()).OrderBy(k => k).ToList();
            var rows = ReadTable().Keys.Where(k => k.StartsWith(FamilyPrefix, StringComparison.Ordinal)).OrderBy(k => k).ToList();
            CollectionAssert.AreEqual(families, rows, "family.* rows of Strings.csv must match the Family enum");
        }

        [Test]
        public void ValuesAreNonEmptyValidFormatPatterns()
        {
            var args = Enumerable.Range(0, 10).Select(i => (object)i).ToArray();
            foreach (var kv in ReadTable())
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(kv.Value), kv.Key + " is empty");
                Assert.DoesNotThrow(() => string.Format(kv.Value, args), kv.Key + " is not a valid format pattern: " + kv.Value);
            }
        }
    }
}
