using System;
using System.Collections.Generic;
using System.Linq;

namespace ToyLine.Core
{
    /// <summary>A team fighter's place at the start of a fight: whose it is, which toy (null: the bare wind-up key), hero or helper.</summary>
    public sealed class TeamSpot
    {
        public int Player;
        /// <summary>Null for a player with no toy on the table: their hero is the bare wind-up key.</summary>
        public Toy Toy;
        public bool Hero;
        /// <summary>Start position in arena mils.</summary>
        public int X;
        public int Y;
    }

    /// <summary>An enemy's place at the start of a fight, on the enemy's grid (column 0 is the front).</summary>
    public struct EnemySpot
    {
        public int Column;
        public int Row;
        public int X;
        public int Y;
    }

    /// <summary>
    /// Where fighters stand when a fight starts (plan docs/m15-arena-tasks.md, A4). The team stands in its start zone,
    /// one band per player from the top of the screen (the far edge, y = Depth) down: the hero in front, its helpers in
    /// columns of up to three behind it. The enemy stands in a grid in its zone, the front column first.
    /// </summary>
    public static class Formation
    {
        /// <summary>Mils between neighbouring columns and rows.</summary>
        public const int Step = 1200;
        /// <summary>Most helpers in one column behind a hero.</summary>
        public const int ColumnHelpers = 3;
        /// <summary>The front line stands this far inside its start zone.</summary>
        public const int FrontInset = 500;

        /// <summary>Most helpers one player can line up: columns of <see cref="ColumnHelpers"/> behind the hero until the zone ends.</summary>
        public static int MaxHelpers(ArenaConfig a)
        {
            int front = a.TeamZone - FrontInset;
            int columns = Math.Max(0, (front - a.UnitRadius) / Step);
            return columns * ColumnHelpers;
        }

        /// <summary>
        /// Player <paramref name="player"/>'s fighter number <paramref name="index"/> (0 the hero, 1.. its helpers) of
        /// <paramref name="helpers"/> helpers.
        /// </summary>
        public static void Team(ArenaConfig a, int players, int player, int index, int helpers, out int x, out int y)
        {
            int band = a.Depth / players;
            int centre = a.Depth - band * player - band / 2;
            int front = a.TeamZone - FrontInset;
            if (index == 0)
            {
                x = front;
                y = centre;
                return;
            }
            int h = index - 1, column = h / ColumnHelpers, row = h % ColumnHelpers;
            int inColumn = Math.Min(ColumnHelpers, helpers - column * ColumnHelpers);
            int rowStep = Math.Min(Step, (band - 2 * a.UnitRadius) / (ColumnHelpers - 1));
            x = Math.Max(a.UnitRadius, front - Step * (column + 1));
            y = centre + (inColumn - 1) * rowStep / 2 - row * rowStep;
        }

        /// <summary>
        /// The whole team for <paramref name="toys"/> (any order): every player's hero (their oldest toy, or the bare
        /// key) in player order, then the helpers by toy id.
        /// </summary>
        public static List<TeamSpot> Lineup(ArenaConfig a, int players, IEnumerable<Toy> toys)
        {
            var byOwner = new List<Toy>[players];
            for (int p = 0; p < players; p++) byOwner[p] = new List<Toy>();
            foreach (var t in toys.OrderBy(t => t.ToyId)) byOwner[t.Owner].Add(t);
            var heroes = new List<TeamSpot>();
            var helpers = new List<TeamSpot>();
            for (int p = 0; p < players; p++)
            {
                var own = byOwner[p];
                int count = Math.Max(0, own.Count - 1);
                for (int i = 0; i < Math.Max(1, own.Count); i++)
                {
                    var spot = new TeamSpot { Player = p, Toy = i < own.Count ? own[i] : null, Hero = i == 0 };
                    Team(a, players, p, i, count, out spot.X, out spot.Y);
                    (i == 0 ? heroes : helpers).Add(spot);
                }
            }
            heroes.AddRange(helpers.OrderBy(s => s.Toy.ToyId));
            return heroes;
        }

        /// <summary>Columns of the enemy grid that fit in its zone.</summary>
        public static int EnemyColumns(ArenaConfig a)
        {
            int front = a.Width - a.EnemyZone + FrontInset;
            return 1 + Math.Max(0, (a.Width - a.UnitRadius - front) / Step);
        }

        /// <summary>Rows of the enemy grid that fit in the arena's depth.</summary>
        public static int EnemyRows(ArenaConfig a)
        {
            return 1 + Math.Max(0, (a.Depth - 2 * (a.UnitRadius + 300)) / Step);
        }

        public static EnemySpot Enemy(ArenaConfig a, int column, int row)
        {
            int rows = EnemyRows(a);
            return new EnemySpot
            {
                Column = column,
                Row = row,
                X = a.Width - a.EnemyZone + FrontInset + column * Step,
                Y = a.Depth / 2 + ((rows - 1) * Step) / 2 - row * Step,
            };
        }
    }
}
