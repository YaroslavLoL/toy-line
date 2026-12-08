using System;

namespace ToyLine.Core
{
    /// <summary>
    /// Everything a run is played by: the balance, the parts and the arena maps. Online, every machine has the same
    /// (the handshake compares their hash).
    /// </summary>
    public sealed class Rules
    {
        public Rules(BalanceConfig balance, PartCatalog parts, ArenaCatalog arenas)
        {
            if (balance == null) throw new ArgumentNullException("balance");
            if (parts == null) throw new ArgumentNullException("parts");
            if (arenas == null) throw new ArgumentNullException("arenas");
            Balance = balance;
            Parts = parts;
            Arenas = arenas;
        }

        public BalanceConfig Balance { get; private set; }
        public PartCatalog Parts { get; private set; }
        public ArenaCatalog Arenas { get; private set; }

        /// <summary>The same parts and maps with another balance (tests and tuning).</summary>
        public Rules With(BalanceConfig balance)
        {
            return new Rules(balance, Parts, Arenas);
        }

        /// <summary>Parses and checks the three data files.</summary>
        public static Rules FromJson(string partsJson, string balanceJson, string arenasJson)
        {
            var balance = BalanceConfig.FromJson(balanceJson);
            return new Rules(balance, PartCatalog.FromJson(partsJson), ArenaCatalog.FromJson(arenasJson, balance.Arena));
        }
    }
}
