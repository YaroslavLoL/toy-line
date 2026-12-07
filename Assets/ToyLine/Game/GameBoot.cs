using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// Entry point of the Main scene. The scene holds only the camera and this object; everything else is built from
    /// code (T7: screens, T8: the round). For now it loads the Core data, so a broken parts.json or balance.json fails
    /// at start.
    /// </summary>
    public sealed class GameBoot : MonoBehaviour
    {
        [SerializeField] private GameData data;

        public GameData Data { get { return data; } }

        private void Awake()
        {
            if (data == null || !data.IsComplete)
            {
                Debug.LogError("[ToyLine] GameBoot needs a complete GameData asset: run ToyLine ▸ Setup ▸ Run Project Setup");
                enabled = false;
                return;
            }
            Debug.Log("[ToyLine] Core " + CoreInfo.Version + ": " + data.Catalog.All.Count + " parts, " + data.Balance.Rounds + " rounds");
        }
    }
}
