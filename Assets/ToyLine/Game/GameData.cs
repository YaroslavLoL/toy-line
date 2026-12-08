using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>The game's data files as TextAssets. The Core objects are built from them on first use.</summary>
    [CreateAssetMenu(menuName = "ToyLine/Game Data", fileName = "GameData")]
    public sealed class GameData : ScriptableObject
    {
        [SerializeField] private TextAsset parts;
        [SerializeField] private TextAsset balance;
        [SerializeField] private TextAsset arenas;
        [SerializeField] private TextAsset strings;

        private PartCatalog _catalog;
        private BalanceConfig _balance;
        private ArenaCatalog _arenas;
        private Rules _rules;

        public PartCatalog Catalog { get { return _catalog ?? (_catalog = PartCatalog.FromJson(parts.text)); } }
        public BalanceConfig Balance { get { return _balance ?? (_balance = BalanceConfig.FromJson(balance.text)); } }
        /// <summary>The arena maps; needs <see cref="Balance"/>'s arena section to check them.</summary>
        public ArenaCatalog Arenas { get { return _arenas ?? (_arenas = ArenaCatalog.FromJson(arenas.text, Balance.Arena)); } }
        /// <summary>Parts, balance and maps together: what a run is played by.</summary>
        public Rules Rules { get { return _rules ?? (_rules = new Rules(Balance, Catalog, Arenas)); } }
        public string StringsCsv { get { return strings.text; } }
        public string PartsJson { get { return parts.text; } }
        public string BalanceJson { get { return balance.text; } }
        public string ArenasJson { get { return arenas.text; } }

        public bool IsComplete { get { return parts != null && balance != null && arenas != null && strings != null; } }

        private void OnEnable()
        {
            // Rebuild from the files after a domain reload or an edit in the inspector.
            _catalog = null;
            _balance = null;
            _arenas = null;
            _rules = null;
        }

        private void OnValidate() { OnEnable(); }
    }
}
