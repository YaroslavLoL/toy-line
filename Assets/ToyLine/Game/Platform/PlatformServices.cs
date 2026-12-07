using System;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// Picks the platform at start. The Steam assembly references Game, not the other way round, so it registers its
    /// <see cref="Factory"/> when it loads; a build or editor without it, batchmode (the tests) and the <c>-nosteam</c>
    /// command-line switch get <see cref="NullPlatformServices"/>.
    /// </summary>
    public static class PlatformServices
    {
        public static Func<IPlatformServices> Factory;

        public static IPlatformServices Create()
        {
            if (Factory == null || Application.isBatchMode || Array.IndexOf(Environment.GetCommandLineArgs(), "-nosteam") >= 0)
                return new NullPlatformServices();
            try
            {
                return Factory();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ToyLine] Platform services failed to start, going on without them: " + e);
                return new NullPlatformServices();
            }
        }
    }
}
