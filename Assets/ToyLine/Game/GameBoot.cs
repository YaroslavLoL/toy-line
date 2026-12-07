using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// Entry point of the Main scene: loads the strings table and builds the <see cref="ScreenRouter"/>.
    /// The scene holds only the camera and this object; every screen is built from code.
    /// </summary>
    public sealed class GameBoot : MonoBehaviour
    {
        [SerializeField] private GameData data;

        public GameData Data { get { return data; } }
        public ScreenRouter Router { get; private set; }

        private void Awake()
        {
            if (data == null || !data.IsComplete)
            {
                Debug.LogError("[ToyLine] GameBoot needs a complete GameData asset: run ToyLine ▸ Setup ▸ Run Project Setup");
                enabled = false;
                return;
            }
            Strings.Load(data.StringsCsv);
            Router = gameObject.AddComponent<ScreenRouter>();
            Router.Init(data);
        }
    }
}
