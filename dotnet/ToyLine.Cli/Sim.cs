using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ToyLine.Core;

namespace ToyLine.Cli
{
    /// <summary>`sim`: whole runs played by bots, the brief's §5 targets checked, Reports/balance.md and balance.csv written.</summary>
    internal static class Sim
    {
        public static readonly string[] AllBots = { "random", "greedy", "synergy" };

        private sealed class Outcome
        {
            public bool Won;
            public int EndRound;
            public int Rejected;
            public Family Family;
            public IReadOnlyList<RoundRecord> Rounds;
        }

        private sealed class Group
        {
            public string Bot;
            public int Players;
            public List<Outcome> Runs = new List<Outcome>();

            public IEnumerable<RoundRecord> Battles { get { return Runs.SelectMany(r => r.Rounds).Where(b => b.Toys > 0); } }
        }

        public static int Run(PartCatalog cat, BalanceConfig cfg, int runs, int[] players, ulong seed, string outDir, string[] bots, bool quiet)
        {
            var sw = Stopwatch.StartNew();
            var groups = new List<Group>();
            foreach (var bot in bots)
            {
                foreach (int p in players)
                {
                    var g = new Group { Bot = bot, Players = p };
                    var outcomes = new Outcome[runs];
                    Parallel.For(0, runs, i =>
                    {
                        ulong runSeed = Rng.Derive(seed, p, i);
                        ulong policySeed = Rng.Derive(seed, p, i, 1);
                        var team = BotRunner.Team(bot, p, runSeed);
                        int rejected;
                        var s = BotRunner.Play(runSeed, team, policySeed, cfg, cat, out rejected);
                        outcomes[i] = new Outcome
                        {
                            Won = s.Phase == Phase.Won,
                            EndRound = s.Round,
                            Rejected = rejected,
                            Family = team[0] is SynergyBot ? ((SynergyBot)team[0]).Family : Family.Tin,
                            Rounds = s.History,
                        };
                    });
                    g.Runs.AddRange(outcomes);
                    groups.Add(g);
                    var lossLine = LossByRound(new[] { g }, cfg.Rounds).Skip(1).Select(x => x.HasValue ? x.Value.ToString("0").PadLeft(3) : "  —");
                    string families = bot == "synergy"
                        ? "  T/P/W " + string.Join("/", Families.All.Select(f => WinPct(g.Runs.Where(r => r.Family == f)).ToString("0")))
                        : "";
                    var gBattles = g.Battles.ToList();
                    Console.WriteLine("{0,-8} {1}p: wins {2,5:0.0}%  battle {3,4:0.0} s  timeouts {4,4:0.0}%  lose/round{5}{6}  ({7:0.0} s)",
                        bot, p, WinPct(g.Runs), BattleMedianSeconds(gBattles, cfg), TimeoutPct(gBattles), string.Join("", lossLine), families, sw.Elapsed.TotalSeconds);
                }
            }
            int determinismRuns = 1000;
            int mismatches = Determinism(cat, cfg, seed, determinismRuns);
            Console.WriteLine("determinism: {0} SynergyBot runs ×2 + Replay, {1} mismatches  ({2:0.0} s)", determinismRuns, mismatches, sw.Elapsed.TotalSeconds);
            sw.Stop();

            Directory.CreateDirectory(outDir);
            var md = Markdown(groups, cfg, runs, seed, players, sw.Elapsed, determinismRuns, mismatches);
            File.WriteAllText(Path.Combine(outDir, "balance.md"), md);
            File.WriteAllText(Path.Combine(outDir, "balance.csv"), Csv(groups, cfg));
            if (!quiet)
            {
                Console.WriteLine();
                Console.WriteLine(md);
            }
            Console.WriteLine("Wrote " + Path.Combine(outDir, "balance.md") + " and balance.csv in " + Duration(sw.Elapsed));
            return 0;
        }

        /// <summary>
        /// Brief §5: SynergyBot runs (1–4 players in turn), each played twice and rebuilt from its log with
        /// <see cref="RunSession.Replay"/>; returns how many did not end in the same state.
        /// </summary>
        private static int Determinism(PartCatalog cat, BalanceConfig cfg, ulong seed, int runs)
        {
            int mismatches = 0;
            Parallel.For(0, runs, i =>
            {
                int players = i % cfg.MaxPlayers + 1;
                ulong runSeed = Rng.Derive(seed, 0xD7, i);
                ulong policySeed = Rng.Derive(seed, 0xD7, i, 1);
                var a = BotRunner.Play(runSeed, BotRunner.Team("synergy", players, runSeed), policySeed, cfg, cat);
                var b = BotRunner.Play(runSeed, BotRunner.Team("synergy", players, runSeed), policySeed, cfg, cat);
                var replay = RunSession.Replay(runSeed, players, cfg, cat, a.Log);
                if (a.StateHash() != b.StateHash() || a.StateHash() != replay.StateHash()) Interlocked.Increment(ref mismatches);
            });
            return mismatches;
        }

        // ------------------------------------------------------------------ metrics

        private static double Pct(int part, int whole) { return whole == 0 ? 0 : 100.0 * part / whole; }

        private static double WinPct(IEnumerable<Outcome> runs)
        {
            var list = runs.ToList();
            return Pct(list.Count(r => r.Won), list.Count);
        }

        private static double? MedianLossRound(Group g)
        {
            var rounds = g.Runs.Where(r => !r.Won).Select(r => (double)r.EndRound).OrderBy(x => x).ToList();
            return rounds.Count == 0 ? (double?)null : Median(rounds);
        }

        private static double Median(List<double> sorted)
        {
            int n = sorted.Count;
            return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
        }

        /// <summary>Chance to lose round r among runs that reached it; null when no run reached it.</summary>
        private static double?[] LossByRound(IEnumerable<Group> groups, int rounds)
        {
            var reached = new int[rounds + 1];
            var lost = new int[rounds + 1];
            foreach (var g in groups)
            {
                foreach (var run in g.Runs)
                {
                    foreach (var r in run.Rounds)
                    {
                        reached[r.Round]++;
                        if (!r.Won) lost[r.Round]++;
                    }
                }
            }
            var result = new double?[rounds + 1];
            for (int r = 1; r <= rounds; r++) result[r] = reached[r] == 0 ? (double?)null : Pct(lost[r], reached[r]);
            return result;
        }

        private static double BattleMedianSeconds(IEnumerable<RoundRecord> battles, BalanceConfig cfg)
        {
            var ticks = battles.Select(b => (double)b.BattleTicks).OrderBy(x => x).ToList();
            return ticks.Count == 0 ? 0 : Median(ticks) / cfg.TicksPerSecond;
        }

        private static double TimeoutPct(IEnumerable<RoundRecord> battles)
        {
            var list = battles.ToList();
            return Pct(list.Count(b => b.Timeout), list.Count);
        }

        private static double SynergyPct(IEnumerable<RoundRecord> battles, Family f)
        {
            var list = battles.ToList();
            return Pct(list.Count(b => b.Synergy[(int)f] > 0), list.Count);
        }

        // ------------------------------------------------------------------ targets

        private sealed class Target
        {
            public string Name;
            public string Value;
            /// <summary>null: not checked (the groups it needs were not simulated).</summary>
            public bool? Pass;
        }

        private static List<Target> Targets(List<Group> groups, BalanceConfig cfg, int determinismRuns, int mismatches)
        {
            var list = new List<Target>();
            Func<string, int, Group> find = (bot, p) => groups.FirstOrDefault(g => g.Bot == bot && g.Players == p);

            var random1 = find("random", 1);
            var greedy1 = find("greedy", 1);
            var synergy1 = find("synergy", 1);
            var median = random1 == null ? null : MedianLossRound(random1);
            list.Add(new Target
            {
                Name = "RandomBot solo: median losing round 4–6",
                Value = median.HasValue ? median.Value.ToString("0.#") : "—",
                Pass = median.HasValue ? median >= 4 && median <= 6 : (bool?)null,
            });
            list.Add(WinTarget("RandomBot solo: wins < 2%", random1, 0, 2, true));
            list.Add(WinTarget("GreedyBot solo: wins 10–25%", greedy1, 10, 25, false));
            list.Add(WinTarget("SynergyBot solo: wins 35–55%", synergy1, 35, 55, false));

            foreach (int p in new[] { 2, 3, 4 })
            {
                var team = find("synergy", p);
                bool ok = team != null && synergy1 != null;
                double diff = ok ? WinPct(team.Runs) - WinPct(synergy1.Runs) : 0;
                list.Add(new Target
                {
                    Name = "SynergyBot × " + p + ": wins within ±10 pp of solo",
                    Value = ok ? Signed(diff) + " pp" : "—",
                    Pass = ok ? Math.Abs(diff) <= 10 : (bool?)null,
                });
            }

            var synergyRuns = groups.Where(g => g.Bot == "synergy").SelectMany(g => g.Runs).ToList();
            if (synergyRuns.Count > 0)
            {
                double mean = WinPct(synergyRuns);
                var parts = new List<string>();
                double worst = 0;
                foreach (var f in Families.All)
                {
                    double d = WinPct(synergyRuns.Where(r => r.Family == f)) - mean;
                    parts.Add(f + " " + Signed(d));
                    worst = Math.Max(worst, Math.Abs(d));
                }
                list.Add(new Target { Name = "SynergyBot by family: each within ±10 pp of the mean", Value = string.Join(", ", parts) + " pp", Pass = worst <= 10 });
                var solo = groups.FirstOrDefault(g => g.Bot == "synergy" && g.Players == 1);
                if (solo != null)
                {
                    double soloMean = WinPct(solo.Runs);
                    var soloParts = new List<string>();
                    double soloWorst = 0;
                    foreach (var f in Families.All)
                    {
                        double d = WinPct(solo.Runs.Where(r => r.Family == f)) - soloMean;
                        soloParts.Add(f + " " + Signed(d));
                        soloWorst = Math.Max(soloWorst, Math.Abs(d));
                    }
                    list.Add(new Target { Name = "… the same, solo only (the M0 fun check is solo; not a brief target)", Value = string.Join(", ", soloParts) + " pp", Pass = soloWorst <= 10 });
                }
            }
            else
            {
                list.Add(new Target { Name = "SynergyBot by family: each within ±10 pp of the mean", Value = "—" });
            }

            var battles = groups.SelectMany(g => g.Battles).ToList();
            double battleMedian = BattleMedianSeconds(battles, cfg);
            list.Add(new Target
            {
                Name = "Median battle 15–35 s (all bots, team ≥ 1 toy)",
                Value = battleMedian.ToString("0.0") + " s",
                Pass = battles.Count > 0 ? battleMedian >= 15 && battleMedian <= 35 : (bool?)null,
            });
            double timeouts = TimeoutPct(battles);
            list.Add(new Target { Name = "Timeouts < 5%", Value = timeouts.ToString("0.0") + "%", Pass = battles.Count > 0 ? timeouts < 5 : (bool?)null });

            var loss = LossByRound(groups.Where(g => g.Bot == "synergy"), cfg.Rounds);
            Func<int, int, double?> mean4 = (from, to) =>
            {
                var xs = Enumerable.Range(from, to - from + 1).Select(r => loss[r]).ToList();
                return xs.Any(x => !x.HasValue) ? null : xs.Average(x => x.Value);
            };
            double? early = mean4(1, 4), middle = mean4(5, 8), late = mean4(9, 12);
            bool known = early.HasValue && middle.HasValue && late.HasValue;
            list.Add(new Target
            {
                Name = "SynergyBot: losing gets likelier (mean of rounds 1–4 < 5–8 < 9–12)",
                Value = known ? early.Value.ToString("0.0") + "% < " + middle.Value.ToString("0.0") + "% < " + late.Value.ToString("0.0") + "%" : "—",
                Pass = known ? early < middle && middle < late : (bool?)null,
            });
            bool bossKnown = Enumerable.Range(1, cfg.Rounds).All(r => loss[r].HasValue);
            bool bossOk = bossKnown && loss[6] > loss[5] && loss[6] > loss[7] && Enumerable.Range(1, cfg.Rounds - 1).All(r => loss[12] >= loss[r]);
            list.Add(new Target
            {
                Name = "SynergyBot: bosses are the hardest (round 6 above 5 and 7, round 12 the top)",
                Value = bossKnown ? "r5 " + F(loss[5]) + ", r6 " + F(loss[6]) + ", r7 " + F(loss[7]) + ", r12 " + F(loss[12]) + ", top other " + F(Enumerable.Range(1, 11).Max(r => loss[r])) : "—",
                Pass = bossKnown ? bossOk : (bool?)null,
            });

            list.Add(new Target
            {
                Name = "Determinism: " + determinismRuns + " SynergyBot runs (1–4 players), each twice and through Replay, end in the same state",
                Value = mismatches + " mismatches",
                Pass = mismatches == 0,
            });
            int rejected = groups.Sum(g => g.Runs.Sum(r => r.Rejected));
            list.Add(new Target { Name = "Bots send no rejected commands", Value = rejected.ToString(), Pass = rejected == 0 });
            return list;
        }

        private static Target WinTarget(string name, Group g, double min, double max, bool below)
        {
            if (g == null) return new Target { Name = name, Value = "—" };
            double w = WinPct(g.Runs);
            return new Target { Name = name, Value = w.ToString("0.0") + "%", Pass = below ? w < max : w >= min && w <= max };
        }

        private static string Signed(double x) { return (x >= 0 ? "+" : "−") + Math.Abs(x).ToString("0.0"); }

        private static string F(double? pct) { return pct.HasValue ? pct.Value.ToString("0.0") + "%" : "—"; }

        private static string Duration(TimeSpan t) { return t.TotalMinutes >= 1 ? (int)t.TotalMinutes + " min " + t.Seconds + " s" : t.TotalSeconds.ToString("0.0") + " s"; }

        // ------------------------------------------------------------------ output

        private static string Markdown(List<Group> groups, BalanceConfig cfg, int runs, ulong seed, int[] players, TimeSpan elapsed, int determinismRuns, int mismatches)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Balance report");
            sb.AppendLine();
            sb.AppendLine(string.Format("Core {0} · seed {1} · {2} runs per bot and team size ({3} players) · {4} runs + {5} determinism runs in {6}",
                CoreInfo.Version, seed, runs, string.Join(", ", players), groups.Sum(g => g.Runs.Count), determinismRuns, Duration(elapsed)));
            sb.AppendLine();
            sb.AppendLine("Generated by `dotnet run -c Release --project dotnet/ToyLine.Cli -- sim`. Bots react every 12–24 ticks (0.6–1.2 s).");
            sb.AppendLine();

            sb.AppendLine("## Targets (brief §5)");
            sb.AppendLine();
            sb.AppendLine("| Target | Value | |");
            sb.AppendLine("|---|---|---|");
            foreach (var t in Targets(groups, cfg, determinismRuns, mismatches))
                sb.AppendLine("| " + t.Name + " | " + t.Value + " | " + (t.Pass == null ? "n/a" : t.Pass.Value ? "✅" : "❌") + " |");
            sb.AppendLine();

            sb.AppendLine("## Bots");
            sb.AppendLine();
            sb.AppendLine("Battles count only when the team has at least one toy. Synergy: share of those battles with the family at level 1 or more.");
            sb.AppendLine();
            sb.AppendLine("| Bot | Players | Wins | Median losing round | Mean rounds played | Median battle | Timeouts | Tin / Plush / Wood synergy | Toys at the last battle |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (var g in groups)
            {
                var battles = g.Battles.ToList();
                var median = MedianLossRound(g);
                sb.AppendLine(string.Format("| {0} | {1} | {2:0.0}% | {3} | {4:0.0} | {5:0.0} s | {6:0.0}% | {7:0} / {8:0} / {9:0}% | {10:0.0} |",
                    g.Bot, g.Players, WinPct(g.Runs), median.HasValue ? median.Value.ToString("0.#") : "—",
                    g.Runs.Average(r => r.Rounds.Count), BattleMedianSeconds(battles, cfg), TimeoutPct(battles),
                    SynergyPct(battles, Family.Tin), SynergyPct(battles, Family.Plush), SynergyPct(battles, Family.Wood),
                    g.Runs.Average(r => r.Rounds.Count == 0 ? 0 : r.Rounds[r.Rounds.Count - 1].Toys)));
            }
            sb.AppendLine();

            var synergy = groups.Where(g => g.Bot == "synergy").ToList();
            if (synergy.Count > 0)
            {
                sb.AppendLine("## SynergyBot wins by family");
                sb.AppendLine();
                sb.AppendLine("| Players | Tin | Plush | Wood | All |");
                sb.AppendLine("|---|---|---|---|---|");
                foreach (var g in synergy)
                    sb.AppendLine(string.Format("| {0} | {1:0.0}% | {2:0.0}% | {3:0.0}% | {4:0.0}% |", g.Players,
                        WinPct(g.Runs.Where(r => r.Family == Family.Tin)), WinPct(g.Runs.Where(r => r.Family == Family.Plush)),
                        WinPct(g.Runs.Where(r => r.Family == Family.Wood)), WinPct(g.Runs)));
                sb.AppendLine();
            }

            sb.AppendLine("## Chance to lose each round");
            sb.AppendLine();
            sb.AppendLine("Of the runs that reached the round. Rounds 6 and 12 are boss rounds.");
            sb.AppendLine();
            sb.Append("| Bot | Players |");
            for (int r = 1; r <= cfg.Rounds; r++) sb.Append(" " + r + " |");
            sb.AppendLine();
            sb.Append("|---|---|");
            for (int r = 1; r <= cfg.Rounds; r++) sb.Append("---|");
            sb.AppendLine();
            foreach (var g in groups)
            {
                var loss = LossByRound(new[] { g }, cfg.Rounds);
                sb.Append("| " + g.Bot + " | " + g.Players + " |");
                for (int r = 1; r <= cfg.Rounds; r++) sb.Append(" " + (loss[r].HasValue ? loss[r].Value.ToString("0") : "—") + " |");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private static string Csv(List<Group> groups, BalanceConfig cfg)
        {
            var sb = new StringBuilder();
            sb.Append("bot,players,family,runs,wins_pct,median_losing_round,battle_median_s,timeouts_pct,synergy_tin_pct,synergy_plush_pct,synergy_wood_pct");
            for (int r = 1; r <= cfg.Rounds; r++) sb.Append(",lose_r" + r + "_pct");
            for (int r = 1; r <= cfg.Rounds; r++) sb.Append(",toys_r" + r);
            for (int r = 1; r <= cfg.Rounds; r++) sb.Append(",stars_r" + r);
            sb.AppendLine();
            foreach (var g in groups)
            {
                Row(sb, g, null, cfg);
                if (g.Bot == "synergy")
                    foreach (var f in Families.All) Row(sb, g, f, cfg);
            }
            return sb.ToString();
        }

        private static void Row(StringBuilder sb, Group whole, Family? family, BalanceConfig cfg)
        {
            var g = new Group { Bot = whole.Bot, Players = whole.Players };
            g.Runs.AddRange(family.HasValue ? whole.Runs.Where(r => r.Family == family.Value) : whole.Runs);
            var battles = g.Battles.ToList();
            var median = MedianLossRound(g);
            var loss = LossByRound(new[] { g }, cfg.Rounds);
            var inv = CultureInfo.InvariantCulture;
            sb.Append(string.Join(",", g.Bot, g.Players.ToString(inv), family.HasValue ? family.Value.ToString() : "all", g.Runs.Count.ToString(inv),
                WinPct(g.Runs).ToString("0.00", inv), median.HasValue ? median.Value.ToString("0.0", inv) : "",
                BattleMedianSeconds(battles, cfg).ToString("0.00", inv), TimeoutPct(battles).ToString("0.00", inv),
                SynergyPct(battles, Family.Tin).ToString("0.00", inv), SynergyPct(battles, Family.Plush).ToString("0.00", inv),
                SynergyPct(battles, Family.Wood).ToString("0.00", inv)));
            for (int r = 1; r <= cfg.Rounds; r++) sb.Append("," + (loss[r].HasValue ? loss[r].Value.ToString("0.00", inv) : ""));
            for (int r = 1; r <= cfg.Rounds; r++)
            {
                var at = g.Runs.SelectMany(x => x.Rounds).Where(x => x.Round == r).ToList();
                sb.Append("," + (at.Count == 0 ? "" : at.Average(x => x.Toys).ToString("0.00", inv)));
            }
            for (int r = 1; r <= cfg.Rounds; r++)
            {
                var at = g.Runs.SelectMany(x => x.Rounds).Where(x => x.Round == r).ToList();
                sb.Append("," + (at.Count == 0 ? "" : at.Average(x => x.ToyStars).ToString("0.0", inv)));
            }
            sb.AppendLine();
        }
    }
}
