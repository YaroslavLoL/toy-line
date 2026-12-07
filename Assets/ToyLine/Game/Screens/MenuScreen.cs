using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>Main menu: the seed of the next run (empty = random), Play, Quit. M0 is solo.</summary>
    public sealed class MenuScreen : GameScreen
    {
        public TMP_InputField SeedField { get; private set; }
        public Button PlayButton { get; private set; }
        public Button QuitButton { get; private set; }

        protected override void OnBuild(RectTransform root)
        {
            var column = Ui.Column(root, "Column", 24f).At(Ui.Center, new Vector2(1100f, 700f));
            Ui.Label(column, "Title", Strings.Get("game.title"), Ui.TitleSize).Size(1100f, 150f);
            Ui.Label(column, "Tagline", Strings.Get("game.tagline"), Ui.Body, color: Ui.TextDim).Size(1100f, 56f);
            Ui.Gap(column, 48f);

            var seedRow = Ui.Row(column, "SeedRow", 16f);
            Ui.Label(seedRow, "SeedLabel", Strings.Get("menu.seed"), Ui.Body, TextAlignmentOptions.MidlineRight).Size(110f, 72f);
            SeedField = Ui.InputField(seedRow, "SeedField", Strings.Get("menu.seed_hint"), new Vector2(300f, 72f));
            SeedField.contentType = TMP_InputField.ContentType.Custom;
            SeedField.characterValidation = TMP_InputField.CharacterValidation.Digit;
            SeedField.characterLimit = 9;

            Ui.Gap(column, 8f);
            PlayButton = Ui.Button(column, "Play", Strings.Get("menu.play"), StartRun, new Vector2(560f, 104f), Ui.Primary, Ui.H2);
            QuitButton = Ui.Button(column, "Quit", Strings.Get("menu.quit"), ScreenRouter.QuitGame, new Vector2(560f, 80f));
            PrimaryButton = PlayButton;

            var build = Ui.Label(root, "Build", Strings.Get("menu.build"), Ui.Small, TextAlignmentOptions.BottomRight, Ui.TextDim);
            build.rectTransform.At(new Vector2(1f, 0f), new Vector2(600f, 48f), new Vector2(-32f, 24f));
        }

        /// <summary>The seed typed in the field; a random one if the field is empty.</summary>
        public ulong Seed
        {
            get
            {
                ulong seed;
                return ulong.TryParse(SeedField.text, NumberStyles.None, CultureInfo.InvariantCulture, out seed) ? seed : RandomSeed();
            }
        }

        private void StartRun() { Router.NewRun(Seed); }

        private static ulong RandomSeed() { return (ulong)new System.Random().Next(1, 1000000000); }
    }
}
