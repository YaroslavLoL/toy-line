using ToyLine.Core.Net;

namespace ToyLine.Game
{
    /// <summary>
    /// What the online handshake compares (M1-T1): the hash of the data files and the determinism probe of this build.
    /// The probe plays a whole bot run, so both are computed once per data asset and kept.
    /// </summary>
    public static class GameVersion
    {
        private static GameData _for;
        private static ulong _dataHash;
        private static ulong _probe;

        public static ulong DataHash(GameData data)
        {
            Compute(data);
            return _dataHash;
        }

        public static ulong Probe(GameData data)
        {
            Compute(data);
            return _probe;
        }

        private static void Compute(GameData data)
        {
            if (_for == data) return;
            _dataHash = Core.Net.DataHash.Of(data.PartsJson, data.BalanceJson, data.ArenasJson);
            _probe = DeterminismProbe.Compute(data.Balance, data.Catalog);
            _for = data;
        }
    }
}
