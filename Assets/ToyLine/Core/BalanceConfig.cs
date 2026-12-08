using System;
using System.Collections.Generic;

namespace ToyLine.Core
{
    /// <summary>A value that changes at given rounds: the entry with the largest <c>FromRound</c> ≤ round applies.</summary>
    public sealed class ByRound<T>
    {
        public int FromRound;
        public T Value;
    }

    public sealed class BuildConfig
    {
        /// <summary>Length of the Build phase in ticks (35 s).</summary>
        public int Ticks;
        /// <summary>All players Ready ends Build early, but not before this tick (10 s).</summary>
        public int ReadyMinTicks;
        public int Frames;
    }

    public sealed class BeltConfig
    {
        /// <summary>Parts disappear at X ≥ Length (belt units).</summary>
        public int Length;
        /// <summary>Belt units per tick.</summary>
        public int SpeedPerTick;
        /// <summary>Ticks between spawns for 1, 2, 3, 4 players.</summary>
        public int[] SpawnIntervalTicks;
        /// <summary>Weights of Head, Body, Tool.</summary>
        public int[] SlotWeights;
        /// <summary>Weights of ★1, ★2, ★3 by round.</summary>
        public List<ByRound<int[]>> StarWeights;
    }

    /// <summary>What every fight shares with the toys' stats (the arena's own numbers are in <see cref="ArenaConfig"/>).</summary>
    public sealed class BattleConfig
    {
        /// <summary>The AI picks its target again this often.</summary>
        public int RetargetTicks;
        public int RegenTicks;
        /// <summary>Attack interval multiplier (percent) under a Drum's aura.</summary>
        public int AuraIntervalPercent;
        public int MinInterval;
    }

    public sealed class SynergyConfig
    {
        /// <summary>Toys of a family needed for levels 1, 2, 3.</summary>
        public int[] Thresholds;
        public int[] TinArmor;
        public int[] PlushRegen;
        /// <summary>Attack interval reduction in percent for levels 1–3.</summary>
        public int[] WoodIntervalPercent;
        /// <summary>HP bonus of a toy whose three parts share one family.</summary>
        public int FullSetHpPercent;
    }

    public sealed class ArmyConfig
    {
        /// <summary>Budget in stars = (BudgetBase + BudgetPerRound × (round − 1)) × playerScale.</summary>
        public int BudgetBase;
        public int BudgetPerRound;
        /// <summary>playerScale in percent for 1, 2, 3, 4 players.</summary>
        public int[] PlayerScalePercent;
        /// <summary>Boss HP and damage by player count, %: one boss has to threaten a bigger team, not only last longer.</summary>
        public int[] BossScalePercent;
        /// <summary>The army fields up to the team's toy limit × players × this percent toys (fewer if its grid is full).</summary>
        public int ToyCapPercent;
        public int SecondFamilyChancePercent;
        /// <summary>Chance per part to come from the primary family / the secondary family; the rest is any family.</summary>
        public int PrimaryPercent;
        public int SecondaryPercent;
    }

    public sealed class BossConfig
    {
        public string Id;
        public string Name;
        public int Round;
        public Behavior Behavior;
        /// <summary>Scaled by playerScale.</summary>
        public int Hp;
        public int Armor;
        public int Damage;
        public int Range;
        public int Interval;
        public int MoveTicks;
        /// <summary>Escort budget in percent of the round's army budget.</summary>
        public int EscortBudgetPercent;
        /// <summary>Jack-in-the-Box: jumps next to the farthest team toy every this many ticks (0 = never).</summary>
        public int JumpEveryTicks;
        /// <summary>Tin General: while it lives, every enemy's attack interval is multiplied by this percent (0 = no aura).</summary>
        public int ArmyIntervalPercent;
    }

    public sealed class BalanceConfig
    {
        public int Rounds;
        public int Lives;
        public int TicksPerSecond;
        public int MaxPlayers;
        public BuildConfig Build;
        public BeltConfig Belt;
        /// <summary>Toys a player may field, by round.</summary>
        public List<ByRound<int>> ToyLimit;
        /// <summary>The arena fight (M1.5).</summary>
        public ArenaConfig Arena;
        public HeroConfig Hero;
        public BattleConfig Battle;
        public SynergyConfig Synergy;
        public ArmyConfig Army;
        public List<BossConfig> Bosses;

        public static BalanceConfig FromJson(string json)
        {
            var cfg = Json.Deserialize<BalanceConfig>(json);
            var errors = cfg.Validate();
            if (errors.Count > 0) throw new FormatException("balance.json: " + string.Join("; ", errors));
            return cfg;
        }

        public static T At<T>(List<ByRound<T>> table, int round)
        {
            T value = default(T);
            int best = int.MinValue;
            bool found = false;
            foreach (var row in table)
            {
                if (row.FromRound <= round && row.FromRound > best)
                {
                    best = row.FromRound;
                    value = row.Value;
                    found = true;
                }
            }
            if (!found) throw new ArgumentOutOfRangeException("round", "No entry for round " + round);
            return value;
        }

        public int ToyLimitAt(int round) { return At(ToyLimit, round); }
        public int[] StarWeightsAt(int round) { return At(Belt.StarWeights, round); }
        public int SpawnIntervalTicks(int players) { return Belt.SpawnIntervalTicks[players - 1]; }
        public int PlayerScalePercent(int players) { return Army.PlayerScalePercent[players - 1]; }
        public int BossScalePercent(int players) { return Army.BossScalePercent[players - 1]; }

        /// <summary>Round's army budget in stars, playerScale applied, rounded half up.</summary>
        public int ArmyBudget(int round, int players)
        {
            int baseBudget = Army.BudgetBase + Army.BudgetPerRound * (round - 1);
            return (baseBudget * PlayerScalePercent(players) + 50) / 100;
        }

        public BossConfig BossFor(int round)
        {
            if (Bosses == null) return null;
            foreach (var b in Bosses) if (b.Round == round) return b;
            return null;
        }

        public List<string> Validate()
        {
            var e = new List<string>();
            if (Rounds < 1) e.Add("rounds < 1");
            if (Lives < 1) e.Add("lives < 1");
            if (TicksPerSecond < 1) e.Add("ticksPerSecond < 1");
            if (MaxPlayers < 1) e.Add("maxPlayers < 1");
            if (Build == null || Build.Ticks < 1 || Build.ReadyMinTicks < 0 || Build.Frames < 1) e.Add("build invalid");
            if (Belt == null) e.Add("belt missing");
            else
            {
                if (Belt.Length < 1 || Belt.SpeedPerTick < 1) e.Add("belt length/speed invalid");
                if (Belt.SpawnIntervalTicks == null || Belt.SpawnIntervalTicks.Length < MaxPlayers) e.Add("belt.spawnIntervalTicks needs one entry per player count");
                else foreach (var t in Belt.SpawnIntervalTicks) if (t < 1) e.Add("belt.spawnIntervalTicks < 1");
                if (Belt.SlotWeights == null || Belt.SlotWeights.Length != 3) e.Add("belt.slotWeights needs Head, Body, Tool");
                CheckTable(e, "belt.starWeights", Belt.StarWeights, w => w != null && w.Length == PartCatalog.MaxStars);
            }
            CheckTable(e, "toyLimit", ToyLimit, v => v >= 1);
            if (Arena == null) e.Add("arena missing");
            else
            {
                var arena = Arena.Validate();
                e.AddRange(arena);
                if (arena.Count == 0 && ToyLimit != null)
                    foreach (var row in ToyLimit)
                        if (row.Value > 1 + Formation.MaxHelpers(Arena)) e.Add("toyLimit from round " + row.FromRound + ": more toys than the start zone holds");
            }
            if (Hero == null) e.Add("hero missing");
            else e.AddRange(Hero.Validate());
            if (Battle == null || Battle.RetargetTicks < 1 || Battle.RegenTicks < 1 || Battle.MinInterval < 1) e.Add("battle invalid");
            if (Synergy == null) e.Add("synergy missing");
            else
            {
                int levels = Synergy.Thresholds == null ? 0 : Synergy.Thresholds.Length;
                if (levels == 0) e.Add("synergy.thresholds empty");
                if (Synergy.TinArmor == null || Synergy.TinArmor.Length != levels) e.Add("synergy.tinArmor needs one value per level");
                if (Synergy.PlushRegen == null || Synergy.PlushRegen.Length != levels) e.Add("synergy.plushRegen needs one value per level");
                if (Synergy.WoodIntervalPercent == null || Synergy.WoodIntervalPercent.Length != levels) e.Add("synergy.woodIntervalPercent needs one value per level");
            }
            if (Army == null || Army.PlayerScalePercent == null || Army.PlayerScalePercent.Length < MaxPlayers) e.Add("army.playerScalePercent needs one entry per player count");
            if (Army == null || Army.BossScalePercent == null || Army.BossScalePercent.Length < MaxPlayers) e.Add("army.bossScalePercent needs one entry per player count");
            if (Army != null && Army.ToyCapPercent < 1) e.Add("army.toyCapPercent < 1");
            if (Bosses != null)
            {
                foreach (var b in Bosses)
                {
                    if (b.Round < 1 || b.Round > Rounds) e.Add("boss " + b.Id + ": round out of range");
                    if (b.Hp < 1 || b.Range < 1 || b.Interval < 1 || b.MoveTicks < 1 || b.Behavior == Behavior.None) e.Add("boss " + b.Id + ": invalid stats");
                }
            }
            return e;
        }

        private static void CheckTable<T>(List<string> errors, string name, List<ByRound<T>> table, Func<T, bool> valid)
        {
            if (table == null || table.Count == 0) { errors.Add(name + " empty"); return; }
            bool hasFirst = false;
            foreach (var row in table)
            {
                if (row.FromRound == 1) hasFirst = true;
                if (!valid(row.Value)) errors.Add(name + ": bad value from round " + row.FromRound);
            }
            if (!hasFirst) errors.Add(name + " must start at round 1");
        }
    }
}
