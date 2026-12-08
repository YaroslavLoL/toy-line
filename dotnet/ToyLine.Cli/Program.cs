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

  sim     --runs 500 --players 1,2,3,4 --seed 1 --out Reports/
                                                  bot runs with AI heroes, the A4 targets -> balance.md, balance.csv
                                                  (use -c Release); --bots random,greedy,synergy picks bots,
                                                  --determinism 1000 sets the determinism runs, --quiet prints only the summary
  bench   --fights 200 --per-side 25 --seed 1     arena speed: ms per fight and per tick with every unit up (use -c Release)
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
                    return Sim.Run(LoadRules(), Int(opts, "runs", 500), Ints(opts, "players", "1,2,3,4"),
                        (ulong)Int(opts, "seed", 1), Path.Combine(RepoRoot(), Str(opts, "out", "Reports")),
                        Str(opts, "bots", string.Join(",", Sim.AllBots)).Split(','), Int(opts, "determinism", 1000), opts.ContainsKey("quiet"));
                case "bench":
                    return Bench(LoadRules(), Int(opts, "fights", 200), Int(opts, "per-side", 25), (ulong)Int(opts, "seed", 1));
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

        /// <summary>
        /// Random toys on both sides (the team split among four players, heroes and all on the AI), fought to the end on
        /// the ordinary maps in turn. Prints ms per fight and ms per tick while every unit still stands.
        /// </summary>
        private static int Bench(Rules rules, int fights, int perSide, ulong seed)
        {
            var cfg = rules.Balance;
            int players = Math.Min(cfg.MaxPlayers, perSide);
            int maxTeam = players * (1 + Formation.MaxHelpers(cfg.Arena));
            int maxEnemy = Formation.EnemyColumns(cfg.Arena) * Formation.EnemyRows(cfg.Arena);
            if (perSide < 1 || perSide > Math.Min(maxTeam, maxEnemy)) throw new ArgumentException("--per-side must be 1.." + Math.Min(maxTeam, maxEnemy));
            var rng = new Rng(seed);
            var cat = rules.Parts;
            var heads = cat.Of(Slot.Head).ToList();
            var bodies = cat.Of(Slot.Body).ToList();
            var tools = cat.Of(Slot.Tool).ToList();
            Func<ToyBlueprint> toy = () => new ToyBlueprint(
                new PartStack(heads[rng.Range(0, heads.Count)], rng.Range(1, 4)),
                new PartStack(bodies[rng.Range(0, bodies.Count)], rng.Range(1, 4)),
                new PartStack(tools[rng.Range(0, tools.Count)], rng.Range(1, 4)));
            var maps = rules.Arenas.All.Where(a => !a.Boss).ToList();

            // Warm up the JIT.
            for (int i = 0; i < 10; i++) NewFight(rules, toy, perSide, players, maps[i % maps.Count]).RunWithAi();
            var fightMs = new List<double>();
            double fullTickMs = 0;
            long fullTicks = 0;
            int timeouts = 0, teamWins = 0;
            long ticks = 0;
            for (int i = 0; i < fights; i++)
            {
                var sim = NewFight(rules, toy, perSide, players, maps[i % maps.Count]);
                foreach (var f in sim.Fighters) if (f.Hero) f.Ai = true;
                var total = Stopwatch.StartNew();
                while (!sim.IsOver)
                {
                    bool full = !sim.InCountdown && sim.Fighters.All(f => f.Standing);
                    long t0 = total.ElapsedTicks;
                    sim.Step(null);
                    if (full)
                    {
                        fullTickMs += (total.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency;
                        fullTicks++;
                    }
                }
                fightMs.Add(total.Elapsed.TotalMilliseconds);
                if (sim.Result.Timeout) timeouts++;
                if (sim.Result.TeamWon) teamWins++;
                ticks += sim.Result.Ticks;
            }
            fightMs.Sort();
            Console.WriteLine("{0} fights, {1} v {1}: median {2:0.00} ms, p95 {3:0.00} ms per fight; {4:0.0000} ms per tick with all {5} units up ({6} ticks); mean length {7:0.0} s, timeouts {8}, team wins {9}",
                fights, perSide, fightMs[fightMs.Count / 2], fightMs[(int)(fightMs.Count * 0.95)],
                fullTicks == 0 ? 0 : fullTickMs / fullTicks, 2 * perSide, fullTicks, ticks / (double)fights / cfg.TicksPerSecond, timeouts, teamWins);
            return 0;
        }

        private static ArenaSim NewFight(Rules rules, Func<ToyBlueprint> toy, int perSide, int players, ArenaLayout map)
        {
            var cfg = rules.Balance;
            var teamToys = Enumerable.Range(0, perSide).Select(i => new Toy { ToyId = i + 1, Owner = i % players, Parts = toy() }).ToList();
            var enemyToys = Enumerable.Range(0, perSide).Select(_ => toy()).ToList();
            var teamSyn = SynergyLevels.Of(teamToys.Select(t => t.Parts), cfg.Synergy);
            var enemySyn = SynergyLevels.Of(enemyToys, cfg.Synergy);
            var team = Formation.Lineup(cfg.Arena, players, teamToys)
                .Select(s => ArenaUnit.FromToy(s.Toy.Parts, teamSyn, cfg, s.Player, s.Hero, s.X, s.Y, s.Toy.ToyId)).ToList();
            int rows = Formation.EnemyRows(cfg.Arena);
            var enemies = new List<ArenaUnit>();
            for (int i = 0; i < perSide; i++)
            {
                var spot = Formation.Enemy(cfg.Arena, i / rows, i % rows);
                enemies.Add(ArenaUnit.FromEnemy(UnitStats.From(enemyToys[i], enemySyn, cfg), spot.X, spot.Y, i, enemyToys[i].ToString()));
            }
            return new ArenaSim(cfg, map, team, enemies);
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

        private static Rules LoadRules()
        {
            string dir = DataDir();
            return Rules.FromJson(File.ReadAllText(Path.Combine(dir, "parts.json")), File.ReadAllText(Path.Combine(dir, "balance.json")),
                File.ReadAllText(Path.Combine(dir, "arenas.json")));
        }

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
