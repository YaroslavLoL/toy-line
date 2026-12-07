using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using ToyLine.Core;

namespace ToyLine.Cli
{
    public static class Program
    {
        private const string Usage =
@"Toy Line CLI (core " + CoreInfo.Version + @")

  sim     --runs 2000 --players 1,2,3,4 --seed 1 --out Reports/
                                                  bot runs, brief §5 targets -> balance.md, balance.csv (use -c Release);
                                                  --bots random,greedy,synergy picks bots, --quiet prints only the summary
  bench   --fights 200 --per-side 24 --seed 1     battle speed: median and p95 ms per full battle (use -c Release)
  help    this text

Paths are relative to the repository root (found by walking up to Assets/ToyLine).";

        public static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string command = args.Length > 0 ? args[0] : "help";
            var opts = ParseOptions(args.Skip(1).ToArray());
            switch (command)
            {
                case "sim":
                    return Sim.Run(LoadCatalog(), LoadConfig(), Int(opts, "runs", 2000), Ints(opts, "players", "1,2,3,4"),
                        (ulong)Int(opts, "seed", 1), Path.Combine(RepoRoot(), Str(opts, "out", "Reports")),
                        Str(opts, "bots", string.Join(",", Sim.AllBots)).Split(','), opts.ContainsKey("quiet"));
                case "bench":
                    return Bench(LoadCatalog(), LoadConfig(), Int(opts, "fights", 200), Int(opts, "per-side", 24), (ulong)Int(opts, "seed", 1));
                case "help":
                case "--help":
                case "-h":
                    Console.WriteLine(Usage);
                    return 0;
                default:
                    Console.Error.WriteLine("Unknown command: " + command);
                    Console.Error.WriteLine(Usage);
                    return 1;
            }
        }

        private static int Bench(PartCatalog cat, BalanceConfig cfg, int fights, int perSide, ulong seed)
        {
            int maxPerSide = cfg.Board.TeamColumns * cfg.Board.Rows;
            if (perSide < 1 || perSide > maxPerSide) throw new ArgumentException("--per-side must be 1.." + maxPerSide);
            var rng = new Rng(seed);
            var heads = cat.Of(Slot.Head).ToList();
            var bodies = cat.Of(Slot.Body).ToList();
            var tools = cat.Of(Slot.Tool).ToList();
            Func<ToyBlueprint> toy = () => new ToyBlueprint(
                new PartStack(heads[rng.Range(0, heads.Count)], rng.Range(1, 4)),
                new PartStack(bodies[rng.Range(0, bodies.Count)], rng.Range(1, 4)),
                new PartStack(tools[rng.Range(0, tools.Count)], rng.Range(1, 4)));

            // Warm up the JIT.
            for (int i = 0; i < 20; i++) Fight(cfg, toy, perSide);
            var times = new List<double>();
            int timeouts = 0, teamWins = 0;
            long ticks = 0;
            for (int i = 0; i < fights; i++)
            {
                var sw = Stopwatch.StartNew();
                var result = Fight(cfg, toy, perSide);
                times.Add(sw.Elapsed.TotalMilliseconds);
                if (result.Timeout) timeouts++;
                if (result.TeamWon) teamWins++;
                ticks += result.Ticks;
            }
            times.Sort();
            Console.WriteLine("{0} fights, {1} v {2}: median {3:0.000} ms, p95 {4:0.000} ms, mean length {5:0.0} s, timeouts {6}, team wins {7}",
                fights, perSide, perSide, times[times.Count / 2], times[(int)(times.Count * 0.95)],
                ticks / (double)fights / cfg.TicksPerSecond, timeouts, teamWins);
            return 0;
        }

        private static BattleResult Fight(BalanceConfig cfg, Func<ToyBlueprint> toy, int perSide)
        {
            var teamToys = Enumerable.Range(0, perSide).Select(_ => toy()).ToList();
            var enemyToys = Enumerable.Range(0, perSide).Select(_ => toy()).ToList();
            var teamSyn = SynergyLevels.Of(teamToys, cfg.Synergy);
            var enemySyn = SynergyLevels.Of(enemyToys, cfg.Synergy);
            int rows = cfg.Board.Rows, front = cfg.Board.TeamColumns - 1;
            var team = new List<BattleUnit>();
            var enemies = new List<BattleUnit>();
            for (int i = 0; i < perSide; i++)
            {
                team.Add(BattleUnit.FromToy(teamToys[i], teamSyn, cfg, front - i / rows, i % rows, i));
                enemies.Add(BattleUnit.FromToy(enemyToys[i], enemySyn, cfg, front + 1 + i / rows, i % rows, i));
            }
            return BattleSim.Run(team, enemies, cfg);
        }

        // ------------------------------------------------------------------ helpers

        private static string DataDir()
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Assets", "ToyLine", "Data");
                if (Directory.Exists(candidate)) return candidate;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Assets/ToyLine/Data not found above " + Directory.GetCurrentDirectory());
        }

        /// <summary>The folder that holds Assets/ (two levels above Assets/ToyLine/Data).</summary>
        private static string RepoRoot() { return Directory.GetParent(DataDir()).Parent.Parent.FullName; }

        private static PartCatalog LoadCatalog() { return PartCatalog.FromJson(File.ReadAllText(Path.Combine(DataDir(), "parts.json"))); }

        private static BalanceConfig LoadConfig() { return BalanceConfig.FromJson(File.ReadAllText(Path.Combine(DataDir(), "balance.json"))); }

        private static Dictionary<string, string> ParseOptions(string[] args)
        {
            var opts = new Dictionary<string, string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--")) throw new ArgumentException("Unexpected argument " + args[i]);
                string key = args[i].Substring(2);
                string value = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
                opts[key] = value;
            }
            return opts;
        }

        private static string Str(Dictionary<string, string> opts, string key, string fallback)
        {
            string value;
            return opts.TryGetValue(key, out value) ? value : fallback;
        }

        private static int[] Ints(Dictionary<string, string> opts, string key, string fallback)
        {
            return Str(opts, key, fallback).Split(',').Select(x => int.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToArray();
        }

        private static int Int(Dictionary<string, string> opts, string key, int fallback)
        {
            string value;
            return opts.TryGetValue(key, out value) ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;
        }
    }
}
