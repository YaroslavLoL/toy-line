using System;
using System.Collections.Generic;
using System.Linq;

namespace ToyLine.Core
{
    /// <summary>A generated enemy side: its toys, its boss (if any) and every unit placed on the enemy half.</summary>
    public sealed class Army
    {
        public int Round;
        public int Players;
        public Family Primary;
        public Family? Secondary;
        /// <summary>Budget in stars for the toys (the escort's share on a boss round).</summary>
        public int Budget;
        public int Spent;
        public List<ToyBlueprint> Toys = new List<ToyBlueprint>();
        public BossConfig Boss;
        /// <summary>Boss first (if any), then toys in formation order; ready for <see cref="BattleSim"/>.</summary>
        public List<BattleUnit> Units = new List<BattleUnit>();
    }

    /// <summary>
    /// Builds the round's enemy army from the same parts the players grab (brief §3.5): a budget in stars, one or two
    /// preferred families, ★1 toys while there is budget and room, the rest spent on stars.
    /// </summary>
    public static class ArmyGenerator
    {
        public const int BossSourceId = -1;

        public static Army Generate(int round, int players, BalanceConfig cfg, PartCatalog catalog, ref Rng rng)
        {
            if (round < 1 || round > cfg.Rounds) throw new ArgumentOutOfRangeException("round");
            if (players < 1 || players > cfg.MaxPlayers) throw new ArgumentOutOfRangeException("players");
            var a = cfg.Army;
            var army = new Army { Round = round, Players = players, Boss = cfg.BossFor(round) };
            int budget = cfg.ArmyBudget(round, players);
            if (army.Boss != null) budget = (budget * army.Boss.EscortBudgetPercent + 50) / 100;
            army.Budget = budget;

            army.Primary = Families.All[rng.Range(0, Families.Count)];
            if (Families.Count > 1 && rng.Percent(a.SecondFamilyChancePercent))
            {
                var others = Families.All.Where(f => f != army.Primary).ToList();
                army.Secondary = others[rng.Range(0, others.Count)];
            }

            int maxToys = cfg.ToyLimitAt(round) * players;
            int cells = (cfg.Board.Columns - cfg.Board.TeamColumns) * cfg.Board.Rows - (army.Boss != null ? 1 : 0);
            maxToys = Math.Min(maxToys, cells);

            // Toys at ★1 while the budget lasts.
            var heads = new List<PartStack>();
            var bodies = new List<PartStack>();
            var tools = new List<PartStack>();
            while (budget - army.Spent >= 3 && heads.Count < maxToys)
            {
                heads.Add(new PartStack(Pick(Slot.Head, army, catalog, cfg, ref rng), 1));
                bodies.Add(new PartStack(Pick(Slot.Body, army, catalog, cfg, ref rng), 1));
                tools.Add(new PartStack(Pick(Slot.Tool, army, catalog, cfg, ref rng), 1));
                army.Spent += 3;
            }

            // The rest raises stars on random parts.
            var slots = new[] { heads, bodies, tools };
            var open = new List<int>();
            while (army.Spent < budget)
            {
                open.Clear();
                for (int s = 0; s < 3; s++)
                    for (int i = 0; i < heads.Count; i++)
                        if (slots[s][i].Stars < PartCatalog.MaxStars) open.Add(s * heads.Count + i);
                if (open.Count == 0) break;
                int pick = open[rng.Range(0, open.Count)];
                int slot = pick / heads.Count, index = pick % heads.Count;
                var part = slots[slot][index];
                part.Stars++;
                slots[slot][index] = part;
                army.Spent++;
            }

            for (int i = 0; i < heads.Count; i++) army.Toys.Add(new ToyBlueprint(heads[i], bodies[i], tools[i]));
            Place(army, cfg);
            return army;
        }

        /// <summary>A part for the slot: primary family, secondary family or any family by the config's percentages.</summary>
        private static PartDef Pick(Slot slot, Army army, PartCatalog catalog, BalanceConfig cfg, ref Rng rng)
        {
            int roll = rng.Range(0, 100);
            Family family;
            if (roll < cfg.Army.PrimaryPercent) family = army.Primary;
            else if (army.Secondary.HasValue && roll < cfg.Army.PrimaryPercent + cfg.Army.SecondaryPercent) family = army.Secondary.Value;
            else family = Families.All[rng.Range(0, Families.Count)];
            var options = catalog.All.Where(p => p.Slot == slot && p.Family == family).ToList();
            return options[rng.Range(0, options.Count)];
        }

        /// <summary>Role order front to back: Guard, melee, aura, ranged, healer; generation order within a role.</summary>
        public static int Role(UnitStats s)
        {
            if (s.Behavior == Behavior.Guard) return 0;
            if (s.Kind == ToolKind.Heal) return 4;
            if (s.Kind == ToolKind.Aura) return 2;
            return s.Range <= 1 ? 1 : 3;
        }

        /// <summary>
        /// Mirror of the team's formation: the boss in the middle of the front column, then the toys column by column
        /// from the front (column TeamColumns), top to bottom.
        /// </summary>
        private static void Place(Army army, BalanceConfig cfg)
        {
            int cols = cfg.Board.Columns, rows = cfg.Board.Rows, front = cfg.Board.TeamColumns;
            var taken = new bool[cols, rows];
            if (army.Boss != null)
            {
                int by = rows / 2;
                army.Units.Add(BattleUnit.FromBoss(army.Boss, army.Players, cfg, front, by, BossSourceId));
                taken[front, by] = true;
            }
            var synergy = SynergyLevels.Of(army.Toys, cfg.Synergy);
            var order = Enumerable.Range(0, army.Toys.Count)
                .Select(i => new { Index = i, Stats = UnitStats.From(army.Toys[i], synergy, cfg) })
                .OrderBy(t => Role(t.Stats)).ThenBy(t => t.Index)
                .ToList();
            int x = front, y = 0;
            foreach (var t in order)
            {
                while (taken[x, y])
                {
                    y++;
                    if (y == rows)
                    {
                        y = 0;
                        x++;
                    }
                }
                taken[x, y] = true;
                army.Units.Add(new BattleUnit { Stats = t.Stats, X = x, Y = y, SourceId = t.Index, Label = army.Toys[t.Index].ToString() });
            }
        }
    }
}
