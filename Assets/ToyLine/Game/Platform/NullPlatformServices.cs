using System.Collections.Generic;
using ToyLine.Core.Net;

namespace ToyLine.Game
{
    /// <summary>No platform: solo, and hosting and joining over TCP only.</summary>
    public sealed class NullPlatformServices : IPlatformServices
    {
        private static readonly List<PlatformFriend> NoFriends = new List<PlatformFriend>();

        public bool Available { get { return false; } }
        public string PlayerName { get { return null; } }
        public void Update() { }
        public ITransport Host() { return null; }
        public bool CanInvite { get { return false; } }
        public void InviteFriends() { }
        public IReadOnlyList<PlatformFriend> Friends() { return NoFriends; }
        public void Invite(ulong friend) { }
        public PlatformJoin TakeJoin() { return null; }
        public void SetRichPresence(string status) { }
        public void LeaveGame() { }
        public void Shutdown() { }
        public void UnlockAchievement(string id) { }
        public void SetStat(string id, int value) { }
        public void OpenStorePage() { }
        public bool IsDemo { get { return false; } }
    }
}
