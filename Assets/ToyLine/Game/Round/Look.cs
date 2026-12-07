using System.Text;
using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// The M0 grey look of the round: colored rectangles and labels. Part and boss names are data (<c>parts.json</c>,
    /// <c>balance.json</c>); stars are drawn as asterisks.
    /// </summary>
    public static class Look
    {
        /// <summary>Player 1's color (the host, or the solo player): yellow.</summary>
        public static readonly Color Player = new Color32(250, 214, 60, 255);

        /// <summary>Colors by player index (M1-T4): yellow, teal, pink, green. Cursor, hand, toys' borders, bench title.</summary>
        private static readonly Color[] PlayerColors =
        {
            new Color32(250, 214, 60, 255),
            new Color32(64, 200, 190, 255),
            new Color32(240, 120, 180, 255),
            new Color32(126, 214, 104, 255),
        };

        public static Color PlayerColor(int player)
        {
            return player >= 0 && player < PlayerColors.Length ? PlayerColors[player] : Color.gray;
        }

        /// <summary>A player who left: their bench and toys go grey.</summary>
        public static readonly Color Left = new Color32(110, 114, 122, 255);
        public static readonly Color Enemy = new Color32(236, 98, 86, 255);
        public static readonly Color TeamHalf = new Color32(52, 58, 69, 255);
        public static readonly Color EnemyHalf = new Color32(62, 48, 52, 255);
        public static readonly Color Slot = new Color32(33, 37, 45, 255);
        public static readonly Color Belt = new Color32(26, 29, 35, 255);
        public static readonly Color Tile = new Color32(24, 27, 33, 255);
        public static readonly Color HpBack = new Color32(20, 20, 24, 255);
        public static readonly Color HpTeam = new Color32(118, 204, 124, 255);
        public static readonly Color HpEnemy = new Color32(236, 98, 86, 255);
        public const string StarHex = "#F5C542";

        /// <summary>Family colors in <see cref="Families.All"/> order: Tin, Plush, Wood. A new family needs a color here.</summary>
        private static readonly Color[] FamilyColors =
        {
            new Color32(150, 178, 206, 255),
            new Color32(236, 146, 182, 255),
            new Color32(210, 156, 96, 255),
        };

        public static Color Family(Family family)
        {
            int i = (int)family;
            return i < FamilyColors.Length ? FamilyColors[i] : Color.gray;
        }

        /// <summary>"Tin", "Plush", "Wood": the family's name from <c>Strings.csv</c> (rows <c>family.*</c>).</summary>
        public static string FamilyName(Family family) { return Strings.Get("family." + family.ToString().ToLowerInvariant()); }

        public static string Hex(Color c) { return "#" + ColorUtility.ToHtmlStringRGB(c); }

        public static string Stars(int stars) { return "<color=" + StarHex + ">" + new string('*', stars) + "</color>"; }

        /// <summary>"Saw **" with the name in its family's color.</summary>
        public static string Part(PartStack part)
        {
            if (part.IsEmpty) return "";
            return "<color=" + Hex(Family(part.Def.Family)) + ">" + part.Def.Name + "</color> " + Stars(part.Stars);
        }

        /// <summary>Three lines: head, body, tool.</summary>
        public static string Toy(ToyBlueprint toy)
        {
            var sb = new StringBuilder();
            sb.Append(Part(toy.Head)).Append('\n').Append(Part(toy.Body)).Append('\n').Append(Part(toy.Tool));
            return sb.ToString();
        }

        /// <summary>Tile background: the toy's family, dimmed; neutral for a toy of three families.</summary>
        public static Color ToyBack(ToyBlueprint toy)
        {
            var family = toy.Family;
            return family.HasValue ? Color.Lerp(Tile, Family(family.Value), 0.28f) : Tile;
        }
    }
}
