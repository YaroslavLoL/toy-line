using System;
using System.Collections.Generic;

namespace ToyLine.Core
{
    public static class Stars
    {
        /// <summary>★1 ×1, ★2 ×1.5, ★3 ×2.25; integers, half rounded up. Only for non-negative values.</summary>
        public static int Scale(int value, int stars)
        {
            if (value < 0) throw new ArgumentOutOfRangeException("value");
            switch (stars)
            {
                case 1: return value;
                case 2: return (value * 3 + 1) / 2;
                case 3: return (value * 9 + 2) / 4;
                default: throw new ArgumentOutOfRangeException("stars", "Stars must be 1–" + PartCatalog.MaxStars);
            }
        }
    }

    /// <summary>A complete toy: head, body and tool with their stars.</summary>
    public sealed class ToyBlueprint
    {
        public PartStack Head;
        public PartStack Body;
        public PartStack Tool;

        public ToyBlueprint(PartStack head, PartStack body, PartStack tool)
        {
            if (head.Def == null || head.Def.Slot != Slot.Head) throw new ArgumentException("head");
            if (body.Def == null || body.Def.Slot != Slot.Body) throw new ArgumentException("body");
            if (tool.Def == null || tool.Def.Slot != Slot.Tool) throw new ArgumentException("tool");
            Head = head;
            Body = body;
            Tool = tool;
        }

        /// <summary>The family two or three of its parts share; null for a toy of three families.</summary>
        public Family? Family
        {
            get
            {
                Family h = Head.Def.Family, b = Body.Def.Family, t = Tool.Def.Family;
                if (h == b || h == t) return h;
                if (b == t) return b;
                return null;
            }
        }

        public bool IsFullSet { get { return Head.Def.Family == Body.Def.Family && Body.Def.Family == Tool.Def.Family; } }

        /// <summary>Sum of the three parts' stars: what a toy costs an army budget.</summary>
        public int StarCost { get { return Head.Stars + Body.Stars + Tool.Stars; } }

        public PartStack Get(Slot slot)
        {
            return slot == Slot.Head ? Head : slot == Slot.Body ? Body : Tool;
        }

        public override string ToString() { return Head + "+" + Body + "+" + Tool; }
    }

    /// <summary>Synergy level (0 = none) of each family for one side of a battle.</summary>
    public sealed class SynergyLevels
    {
        private readonly int[] _levels = new int[Families.Count];
        private readonly int[] _counts = new int[Families.Count];

        public int Level(Family family) { return _levels[(int)family]; }
        public int Count(Family family) { return _counts[(int)family]; }

        /// <summary>Counts the toys of every family on one side (all players together) and turns counts into levels.</summary>
        public static SynergyLevels Of(IEnumerable<ToyBlueprint> toys, SynergyConfig cfg)
        {
            var s = new SynergyLevels();
            foreach (var toy in toys)
            {
                var family = toy.Family;
                if (family.HasValue) s._counts[(int)family.Value]++;
            }
            for (int f = 0; f < s._counts.Length; f++)
            {
                int level = 0;
                foreach (int threshold in cfg.Thresholds) if (s._counts[f] >= threshold) level++;
                s._levels[f] = level;
            }
            return s;
        }

        public static readonly SynergyLevels None = new SynergyLevels();
    }

    /// <summary>A fighter's numbers at the start of a battle. Dynamic effects (Drum aura, boss aura) apply in the battle.</summary>
    public sealed class UnitStats
    {
        public int MaxHp;
        public int Armor;
        /// <summary>0 for a unit that does not attack (a healer).</summary>
        public int Damage;
        public int Range;
        /// <summary>Attack interval in ticks, Wood synergy included, at least battle.minInterval.</summary>
        public int Interval;
        public int MoveTicks;
        /// <summary>HP restored every battle.regenTicks.</summary>
        public int Regen;
        public int Heal;
        public ToolKind Kind;
        public Behavior Behavior;
        public Family? Family;

        public static UnitStats From(ToyBlueprint toy, SynergyLevels synergy, BalanceConfig cfg)
        {
            var head = toy.Head;
            var body = toy.Body;
            var tool = toy.Tool;
            var family = toy.Family;
            int level = family.HasValue ? synergy.Level(family.Value) : 0;
            var syn = cfg.Synergy;

            int hp = Stars.Scale(body.Def.Hp, body.Stars) + Stars.Scale(head.Def.HpBonus, head.Stars);
            if (toy.IsFullSet) hp = hp * (100 + syn.FullSetHpPercent) / 100;

            int armor = Stars.Scale(body.Def.Armor, body.Stars) + Stars.Scale(head.Def.ArmorBonus, head.Stars);
            if (family == Core.Family.Tin && level > 0) armor += syn.TinArmor[level - 1];

            int damage = tool.Def.Damage > 0 ? Stars.Scale(tool.Def.Damage, tool.Stars) + Stars.Scale(head.Def.DamageBonus, head.Stars) : 0;

            int interval = tool.Def.Interval;
            if (family == Core.Family.Wood && level > 0) interval = interval * (100 - syn.WoodIntervalPercent[level - 1]) / 100;
            interval = Math.Max(cfg.Battle.MinInterval, interval);

            int regen = Stars.Scale(body.Def.Regen, body.Stars);
            if (family == Core.Family.Plush && level > 0) regen += syn.PlushRegen[level - 1];

            return new UnitStats
            {
                MaxHp = hp,
                Armor = armor,
                Damage = damage,
                Range = tool.Def.Range,
                Interval = interval,
                MoveTicks = body.Def.MoveTicks,
                Regen = regen,
                Heal = Stars.Scale(tool.Def.Heal, tool.Stars),
                Kind = tool.Def.Kind,
                Behavior = head.Def.Behavior,
                Family = family,
            };
        }
    }
}
