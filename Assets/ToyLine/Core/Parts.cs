using System;
using System.Collections.Generic;
using System.Linq;

namespace ToyLine.Core
{
    public enum Slot { Head, Body, Tool }

    /// <summary>Part families. M2 adds two more; code iterates <see cref="Families.All"/>, never hard-codes three.</summary>
    public enum Family { Tin, Plush, Wood }

    /// <summary>Whom a toy attacks; set by its head. None only on non-head parts.</summary>
    public enum Behavior { None, Brawler, Guard, Sniper }

    /// <summary>What a tool does. Aura tools also attack when their damage is above 0 (the Drum).</summary>
    public enum ToolKind { None, Attack, Heal, Aura }

    public static class Families
    {
        public static readonly Family[] All = (Family[])Enum.GetValues(typeof(Family));
        public static int Count { get { return All.Length; } }
    }

    /// <summary>
    /// One part as <c>parts.json</c> describes it. Only the fields of its slot may be set:
    /// Head — behavior and bonuses; Body — hp, armor, moveTicks, regen; Tool — kind, damage, range, interval, heal.
    /// </summary>
    public sealed class PartDef
    {
        public string Id;
        public string Name;
        public Family Family;
        public Slot Slot;
        public string SpriteId;

        // Head
        public Behavior Behavior;
        public int HpBonus;
        public int ArmorBonus;
        public int DamageBonus;

        // Body
        public int Hp;
        public int Armor;
        /// <summary>Ticks per cell of movement (lower is faster).</summary>
        public int MoveTicks;
        /// <summary>HP restored every <c>battle.regenTicks</c>.</summary>
        public int Regen;

        // Tool
        public ToolKind Kind;
        public int Damage;
        /// <summary>Chebyshev distance in cells; for Heal tools also the healing radius.</summary>
        public int Range;
        public int Interval;
        public int Heal;

        public override string ToString() { return Id; }
    }

    /// <summary>A part with its star level (1–3), as installed on a frame or a toy.</summary>
    public struct PartStack
    {
        public PartDef Def;
        public int Stars;

        public PartStack(PartDef def, int stars)
        {
            Def = def;
            Stars = stars;
        }

        public bool IsEmpty { get { return Def == null; } }
        public override string ToString() { return Def == null ? "-" : Def.Id + "*" + Stars; }
    }

    public sealed class PartCatalog
    {
        private sealed class File
        {
            public List<PartDef> Parts = new List<PartDef>();
        }

        public const int MaxStars = 3;

        private readonly Dictionary<string, PartDef> _byId = new Dictionary<string, PartDef>(StringComparer.Ordinal);

        public IReadOnlyList<PartDef> All { get; private set; }

        private PartCatalog(List<PartDef> parts)
        {
            All = parts;
            foreach (var p in parts) _byId.Add(p.Id, p);
        }

        public PartDef Get(string id)
        {
            PartDef def;
            if (!_byId.TryGetValue(id, out def)) throw new KeyNotFoundException("Unknown part " + id);
            return def;
        }

        public bool Contains(string id) { return id != null && _byId.ContainsKey(id); }

        public IEnumerable<PartDef> Of(Slot slot) { return All.Where(p => p.Slot == slot); }

        public static PartCatalog FromJson(string json)
        {
            var file = Json.Deserialize<File>(json);
            if (file == null || file.Parts == null || file.Parts.Count == 0) throw new FormatException("parts.json: no parts");
            var errors = Validate(file.Parts);
            if (errors.Count > 0) throw new FormatException("parts.json: " + string.Join("; ", errors));
            foreach (var p in file.Parts) if (string.IsNullOrEmpty(p.SpriteId)) p.SpriteId = p.Id;
            return new PartCatalog(file.Parts);
        }

        /// <summary>All problems found, so one run of the tests lists every bad row.</summary>
        public static List<string> Validate(IList<PartDef> parts)
        {
            var errors = new List<string>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in parts)
            {
                string who = string.IsNullOrEmpty(p.Id) ? "(no id)" : p.Id;
                if (string.IsNullOrEmpty(p.Id)) errors.Add("a part has no id");
                else if (!ids.Add(p.Id)) errors.Add(who + ": duplicate id");
                if (string.IsNullOrEmpty(p.Name)) errors.Add(who + ": no name");

                bool headFields = p.Behavior != Behavior.None || p.HpBonus != 0 || p.ArmorBonus != 0 || p.DamageBonus != 0;
                bool bodyFields = p.Hp != 0 || p.Armor != 0 || p.MoveTicks != 0 || p.Regen != 0;
                bool toolFields = p.Kind != ToolKind.None || p.Damage != 0 || p.Range != 0 || p.Interval != 0 || p.Heal != 0;
                switch (p.Slot)
                {
                    case Slot.Head:
                        if (p.Behavior == Behavior.None) errors.Add(who + ": a head needs a behavior");
                        if (p.HpBonus < 0 || p.ArmorBonus < 0 || p.DamageBonus < 0) errors.Add(who + ": negative bonus");
                        if (bodyFields || toolFields) errors.Add(who + ": a head may only set behavior and bonuses");
                        break;
                    case Slot.Body:
                        if (p.Hp <= 0) errors.Add(who + ": a body needs hp > 0");
                        if (p.MoveTicks <= 0) errors.Add(who + ": a body needs moveTicks > 0");
                        if (p.Armor < 0 || p.Regen < 0) errors.Add(who + ": negative armor or regen");
                        if (headFields || toolFields) errors.Add(who + ": a body may only set hp, armor, moveTicks, regen");
                        break;
                    case Slot.Tool:
                        if (p.Kind == ToolKind.None) errors.Add(who + ": a tool needs a kind");
                        if (p.Range < 1) errors.Add(who + ": a tool needs range >= 1");
                        if (p.Interval < 1) errors.Add(who + ": a tool needs interval >= 1");
                        if (p.Kind == ToolKind.Attack && p.Damage <= 0) errors.Add(who + ": an attack tool needs damage > 0");
                        if (p.Kind == ToolKind.Heal && (p.Heal <= 0 || p.Damage != 0)) errors.Add(who + ": a heal tool needs heal > 0 and no damage");
                        if (p.Kind != ToolKind.Heal && p.Heal != 0) errors.Add(who + ": only heal tools heal");
                        if (p.Damage < 0) errors.Add(who + ": negative damage");
                        if (headFields || bodyFields) errors.Add(who + ": a tool may only set kind, damage, range, interval, heal");
                        break;
                }
            }
            foreach (var family in Families.All)
            {
                foreach (Slot slot in Enum.GetValues(typeof(Slot)))
                {
                    if (!parts.Any(p => p.Family == family && p.Slot == slot)) errors.Add(family + " has no " + slot);
                }
            }
            return errors;
        }
    }
}
