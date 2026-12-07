using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// Every player-facing text comes from <c>Data/Strings.csv</c> (<c>key,en</c>). Values are
    /// <see cref="string.Format(IFormatProvider, string, object[])"/> patterns, formatted with the invariant culture.
    /// A missing key logs an error once and shows <c>#key</c>.
    /// </summary>
    public static class Strings
    {
        private static readonly Dictionary<string, string> Table = new Dictionary<string, string>();
        private static readonly HashSet<string> ReportedMissing = new HashSet<string>();

        public static bool IsLoaded { get { return Table.Count > 0; } }
        public static IEnumerable<string> Keys { get { return Table.Keys; } }

        public static void Load(string csv)
        {
            Table.Clear();
            ReportedMissing.Clear();
            var rows = ParseCsv(csv);
            for (int i = 1; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Length == 1 && row[0].Length == 0) continue;
                if (row.Length < 2) throw new FormatException("Strings.csv row " + (i + 1) + ": expected key,en");
                string key = row[0].Trim();
                if (Table.ContainsKey(key)) throw new FormatException("Strings.csv: duplicate key " + key);
                Table.Add(key, row[1].Replace("\\n", "\n"));
            }
        }

        public static bool Has(string key) { return Table.ContainsKey(key); }

        public static string Get(string key)
        {
            string value;
            if (Table.TryGetValue(key, out value)) return value;
            if (ReportedMissing.Add(key)) Debug.LogError("[ToyLine] Missing string: " + key);
            return "#" + key;
        }

        public static string Format(string key, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, Get(key), args);
        }

        /// <summary>RFC 4180 subset: comma-separated, fields may be quoted, "" is a quote inside a quoted field.</summary>
        public static List<string[]> ParseCsv(string text)
        {
            var rows = new List<string[]>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c != '"') field.Append(c);
                    else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                    continue;
                }
                switch (c)
                {
                    case '"': quoted = true; break;
                    case ',': row.Add(field.ToString()); field.Length = 0; break;
                    case '\r': break;
                    case '\n':
                        row.Add(field.ToString()); field.Length = 0;
                        rows.Add(row.ToArray()); row.Clear();
                        break;
                    default: field.Append(c); break;
                }
            }
            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
            }
            return rows;
        }
    }
}
