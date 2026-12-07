using System.Collections.Generic;
using ToyLine.Core.Net;

namespace ToyLine.Game
{
    /// <summary>A friend who could be invited (online on the platform).</summary>
    public struct PlatformFriend
    {
        public ulong Id;
        public string Name;
        /// <summary>Playing this game right now (an invite can be accepted at once).</summary>
        public bool InGame;
    }

    /// <summary>Why joining through the platform failed, before the host was reached.</summary>
    public enum PlatformJoinError
    {
        None,
        /// <summary>The lobby is for another version of the game.</summary>
        Version,
        /// <summary>The lobby is full.</summary>
        Full,
        /// <summary>The lobby is gone, or it is not this game's (AppID 480 is shared by many test games).</summary>
        Gone,
    }

    /// <summary>The player accepted an invite (or chose "Join game"): the transport to the host, or why not.</summary>
    public sealed class PlatformJoin
    {
        public ITransport Transport;
        /// <summary>The host, as the transport takes it (on Steam: the host's SteamID).</summary>
        public string Address;
        public PlatformJoinError Error;
    }

    /// <summary>
    /// The store platform behind the game (brief, section 9). M1 has Steam (<c>ToyLine.Steam</c>) and
    /// <see cref="NullPlatformServices"/> without it. Steam gives hosting through its relay, a friends-only lobby, invites
    /// and rich presence; achievements, stats, the store page and the demo flag are stubs until M3.
    /// </summary>
    public interface IPlatformServices
    {
        /// <summary>The platform is running and signed in.</summary>
        bool Available { get; }

        /// <summary>The player's name on the platform; null without one (players are "Player N" then).</summary>
        string PlayerName { get; }

        /// <summary>Once a frame: the platform's callbacks.</summary>
        void Update();

        /// <summary>
        /// Hosting through the platform: a transport that accepts the members of a new lobby, which is created in the
        /// background. Null when the platform is not available.
        /// </summary>
        ITransport Host();

        /// <summary>In a lobby that friends can be invited to.</summary>
        bool CanInvite { get; }

        /// <summary>The platform's own invite dialog (the Steam overlay), when it has one.</summary>
        void InviteFriends();

        /// <summary>Friends who are online, to invite from the lobby screen (in-game first).</summary>
        IReadOnlyList<PlatformFriend> Friends();

        void Invite(ulong friend);

        /// <summary>A join the player asked for through the platform since the last call; null if none.</summary>
        PlatformJoin TakeJoin();

        /// <summary>What friends see the player doing ("Round 5/12 · 3 players"); null clears it.</summary>
        void SetRichPresence(string status);

        /// <summary>The online game is over for this player: leave the platform's lobby.</summary>
        void LeaveGame();

        /// <summary>The game quits (or play mode ends).</summary>
        void Shutdown();

        // ---------------------------------------------------------------- stubs until M3

        void UnlockAchievement(string id);
        void SetStat(string id, int value);
        void OpenStorePage();
        bool IsDemo { get; }
    }
}
