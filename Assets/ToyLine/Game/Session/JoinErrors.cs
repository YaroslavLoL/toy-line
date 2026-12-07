using ToyLine.Core.Net;

namespace ToyLine.Game
{
    /// <summary>Why joining failed, in the player's words (the host's <see cref="Reject"/> reasons are for logs).</summary>
    public static class JoinErrors
    {
        public static string Describe(ClientState state, string reason, string address)
        {
            if (state == ClientState.Failed || string.IsNullOrEmpty(reason)) return Strings.Format("menu.error_unreachable", address);
            if (reason.StartsWith(Refusals.Version, System.StringComparison.Ordinal)) return Strings.Get("menu.error_version");
            if (reason.StartsWith(Refusals.Simulates, System.StringComparison.Ordinal)) return Strings.Get("menu.error_simulates");
            if (reason.StartsWith(Refusals.Started, System.StringComparison.Ordinal)) return Strings.Get("menu.error_started");
            if (reason.StartsWith(Refusals.Full, System.StringComparison.Ordinal)) return Strings.Get("menu.error_full");
            return Strings.Format("menu.error_other", reason);
        }

        public static string Describe(PlatformJoinError error)
        {
            switch (error)
            {
                case PlatformJoinError.Version: return Strings.Get("menu.error_version");
                case PlatformJoinError.Full: return Strings.Get("menu.error_full");
                default: return Strings.Get("menu.error_lobby_gone");
            }
        }
    }
}
