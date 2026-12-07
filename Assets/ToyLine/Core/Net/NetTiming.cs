namespace ToyLine.Core.Net
{
    /// <summary>Timings of the online protocol (not balance: they live here, not in balance.json).</summary>
    public static class NetTiming
    {
        /// <summary>A side sends <see cref="KeepAlive"/> after this long with nothing else sent to a peer.</summary>
        public const int KeepAliveMs = 1000;

        /// <summary>A peer heard from for this long is gone (frozen machine, pulled cable).</summary>
        public const int TimeoutMs = 10000;

        /// <summary>The host starts the next round this long after the battle would have ended at ×1, even if not everyone pressed Continue.</summary>
        public const int ContinueGraceMs = 15000;

        /// <summary>Every this many Build ticks a <see cref="Step"/> carries the host's state hash (also on the tick that ends Build).</summary>
        public const int HashEveryTicks = 20;
    }
}
