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
        [SerializeField] private TextAsset strings;

        private PartCatalog _catalog;
        private BalanceConfig _balance;

        public PartCatalog Catalog { get { return _catalog ?? (_catalog = PartCatalog.FromJson(parts.text)); } }
        public BalanceConfig Balance { get { return _balance ?? (_balance = BalanceConfig.FromJson(balance.text)); } }
        public string StringsCsv { get { return strings.text; } }
        public string PartsJson { get { return parts.text; } }
        public string BalanceJson { get { return balance.text; } }

        public bool IsComplete { get { return parts != null && balance != null && strings != null; } }

        private void OnEnable()
        {
            // Rebuild from the files after a domain reload or an edit in the inspector.
            _catalog = null;
            _balance = null;
        }

        private void OnValidate() { OnEnable(); }
    }
}
