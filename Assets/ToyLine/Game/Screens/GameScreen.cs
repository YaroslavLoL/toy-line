using ToyLine.Core;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// One screen of the game. <see cref="ScreenRouter"/> shows the screen that matches <see cref="RunSession.Phase"/>
    /// and ticks it every frame while the game is not paused. Screens read the run and send the player's actions to
    /// <see cref="ICommandSink"/>; they keep no rules.
    /// </summary>
    public abstract class GameScreen
    {
        public ScreenRouter Router { get; private set; }
        public RectTransform Root { get; private set; }
        /// <summary>The screen's main action (the one a test or a gamepad would press first).</summary>
        public Button PrimaryButton { get; protected set; }

        protected RunSession Run { get { return Router.Run; } }
        protected ICommandSink Sink { get { return Router.Sink; } }
        protected GameInput Input { get { return Router.Input; } }

        public void Build(ScreenRouter router, RectTransform parent)
        {
            Router = router;
            Root = Ui.Rect(parent, GetType().Name).Stretch();
            OnBuild(Root);
            Root.gameObject.SetActive(false);
        }

        protected abstract void OnBuild(RectTransform root);

        /// <summary>
        /// While true the router keeps this screen up even if the run has moved on: the round screen shows the last
        /// battle of a run although Core already says Won or Lost.
        /// </summary>
        public virtual bool Holds { get { return false; } }

        /// <summary>Called each time the screen becomes the active one.</summary>
        public virtual void OnShow() { }

        /// <summary>Called when another screen takes over.</summary>
        public virtual void OnHide() { }

        /// <summary>Called every frame while the screen is active and the game is not paused.</summary>
        public virtual void Tick(float dt) { }

        /// <summary>A centered card: a dark panel with a vertical layout inside.</summary>
        protected static RectTransform Card(RectTransform root, Vector2 size)
        {
            var panel = Ui.Panel(root, "Card", Ui.Surface).rectTransform.At(Ui.Center, size);
            return Ui.Column(panel, "Column", 24f, TextAnchor.MiddleCenter, new RectOffset(48, 48, 40, 40)).Stretch();
        }
    }
}
