using System;
using UnityEngine;

namespace ToyLine.Game.Tests
{
    /// <summary>Pumps headless network peers once a frame, on the same real-time clock as the game's session.</summary>
    public sealed class PeerPump : MonoBehaviour
    {
        public event Action<float, long> Each;

        public static long NowMs { get { return (long)(Time.realtimeSinceStartupAsDouble * 1000.0); } }

        private void Update()
        {
            if (Each != null) Each(Time.deltaTime, NowMs);
        }
    }
}
