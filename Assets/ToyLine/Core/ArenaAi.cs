using System;

namespace ToyLine.Core
{
    /// <summary>
    /// How fighters nobody controls decide (enemies, helpers, heroes of players who left or bots). A2: the nearest
    /// standing enemy, straight there, strike when in reach; a healer goes to the most hurt ally. A3 adds paths around
    /// obstacles, the heads' behaviours and the bosses.
    /// </summary>
    internal sealed class ArenaAi
    {
        private readonly ArenaSim _sim;

        public ArenaAi(ArenaSim sim)
        {
            _sim = sim;
        }

        public ArenaAi CopyFor(ArenaSim sim) { return new ArenaAi(sim); }

        public Intent Think(Fighter f, int tick)
        {
            if (f.Stats.Kind == ToolKind.Heal) return Heal(f);
            var target = Target(f, tick);
            if (target == null) return Intent.Idle;
            var intent = new Intent { AimX = target.X, AimY = target.Y };
            long d2 = Geometry.Dist2(f.X, f.Y, target.X, target.Y);
            long reach = f.Stats.Range <= 1
                ? _sim.MeleeReach(f) + target.Radius - 1
                : (long)_sim.ShotRange(f) * _sim.Arena.RangedStopPercent / 100;
            if (d2 <= reach * reach)
            {
                intent.Attack = f.Stats.Damage > 0;
                return intent;
            }
            Geometry.Normalize(target.X - f.X, target.Y - f.Y, 1000, out intent.MoveX, out intent.MoveY);
            return intent;
        }

        /// <summary>The nearest standing enemy; kept until it falls or retargetTicks pass. Ties go to the lower id.</summary>
        private Fighter Target(Fighter f, int tick)
        {
            var fighters = _sim.Fighters;
            if (f.Target >= 0 && fighters[f.Target].Standing && tick % _sim.Config.Battle.RetargetTicks != 0) return fighters[f.Target];
            Fighter best = null;
            long bestD = long.MaxValue;
            foreach (var e in fighters)
            {
                if (!e.Standing || e.Side == f.Side) continue;
                long d = Geometry.Dist2(f.X, f.Y, e.X, e.Y);
                if (d < bestD) { best = e; bestD = d; }
            }
            f.Target = best != null ? best.Id : -1;
            return best;
        }

        /// <summary>To the ally with the lowest share of HP (not itself); heal when in reach. Nobody hurt: stay.</summary>
        private Intent Heal(Fighter f)
        {
            Fighter best = null;
            long bestShare = long.MaxValue;
            foreach (var a in _sim.Fighters)
            {
                if (!a.Standing || a.Side != f.Side || a == f || a.Hp >= a.Stats.MaxHp) continue;
                long share = (long)a.Hp * 1000 / a.Stats.MaxHp;
                if (share < bestShare) { best = a; bestShare = share; }
            }
            if (best == null) return Intent.Idle;
            var intent = new Intent { AimX = best.X, AimY = best.Y };
            long reach = _sim.HealReach(f, best) - 1;
            if (Geometry.Dist2(f.X, f.Y, best.X, best.Y) <= reach * reach)
            {
                intent.Attack = true;
                return intent;
            }
            Geometry.Normalize(best.X - f.X, best.Y - f.Y, 1000, out intent.MoveX, out intent.MoveY);
            return intent;
        }

        /// <summary>After everyone has acted (A3: Jack's ring).</summary>
        public void AfterTick(int tick)
        {
        }
    }
}
