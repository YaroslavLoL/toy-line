using System;
using Steamworks;
using ToyLine.Core.Net;
using ToyLine.Game;

namespace ToyLine.Steam
{
    /// <summary>
    /// The Steam lobby of one online game: friends-only, up to 4, tagged <c>toyline</c> = protocol version (AppID 480
    /// is shared by many test games, so the tag is how a lobby is known to be ours). The host creates it; a friend
    /// enters it from an invite and connects to its owner. While in a lobby, rich presence carries
    /// <c>connect = +connect_lobby &lt;id&gt;</c> for "Join game" in the friends list.
    /// </summary>
    internal sealed class SteamLobby
    {
        public const string Tag = "toyline";
        public const string ConnectPrefix = "+connect_lobby";

        private CallResult<LobbyCreated_t> _created;
        private CallResult<LobbyEnter_t> _entered;
        private int _attempt;

        /// <summary>The lobby we are in; <see cref="CSteamID.Nil"/> if none (or still being created or entered).</summary>
        public CSteamID Id { get; private set; }

        public bool InLobby { get { return Id.IsValid(); } }

        public SteamLobby()
        {
            Id = CSteamID.Nil;
            _created = CallResult<LobbyCreated_t>.Create();
            _entered = CallResult<LobbyEnter_t>.Create();
        }

        public void Create(int maxPlayers)
        {
            Leave();
            int attempt = ++_attempt;
            _created.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, maxPlayers), (r, ioFailure) =>
            {
                if (attempt != _attempt) return;
                if (ioFailure || r.m_eResult != EResult.k_EResultOK)
                {
                    UnityEngine.Debug.LogWarning("[ToyLine] Steam lobby was not created: " + (ioFailure ? "I/O failure" : r.m_eResult.ToString()));
                    return;
                }
                var id = new CSteamID(r.m_ulSteamIDLobby);
                SteamMatchmaking.SetLobbyData(id, Tag, Protocol.Version.ToString());
                Entered(id);
            });
        }

        /// <summary>Enters a friend's lobby; <paramref name="done"/> gets its owner (the host) or why not.</summary>
        public void Join(CSteamID lobby, Action<CSteamID, PlatformJoinError> done)
        {
            Leave();
            int attempt = ++_attempt;
            _entered.Set(SteamMatchmaking.JoinLobby(lobby), (r, ioFailure) =>
            {
                if (attempt != _attempt) return;
                var response = (EChatRoomEnterResponse)r.m_EChatRoomEnterResponse;
                if (ioFailure || response != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
                {
                    done(CSteamID.Nil, response == EChatRoomEnterResponse.k_EChatRoomEnterResponseFull ? PlatformJoinError.Full : PlatformJoinError.Gone);
                    return;
                }
                var id = new CSteamID(r.m_ulSteamIDLobby);
                string tag = SteamMatchmaking.GetLobbyData(id, Tag);
                if (string.IsNullOrEmpty(tag))
                {
                    SteamMatchmaking.LeaveLobby(id);
                    done(CSteamID.Nil, PlatformJoinError.Gone);
                    return;
                }
                if (tag != Protocol.Version.ToString())
                {
                    SteamMatchmaking.LeaveLobby(id);
                    done(CSteamID.Nil, PlatformJoinError.Version);
                    return;
                }
                Entered(id);
                done(SteamMatchmaking.GetLobbyOwner(id), PlatformJoinError.None);
            });
        }

        public bool IsMember(CSteamID user)
        {
            if (!InLobby) return false;
            int n = SteamMatchmaking.GetNumLobbyMembers(Id);
            for (int i = 0; i < n; i++)
                if (SteamMatchmaking.GetLobbyMemberByIndex(Id, i) == user) return true;
            return false;
        }

        public void Leave()
        {
            _attempt++;
            if (!InLobby) return;
            SteamMatchmaking.LeaveLobby(Id);
            Id = CSteamID.Nil;
            SteamFriends.SetRichPresence("connect", "");
        }

        /// <summary>The lobby id in "+connect_lobby 1234" (a launch argument or a rich-presence join); Nil if none.</summary>
        public static CSteamID ParseConnect(string text)
        {
            if (string.IsNullOrEmpty(text)) return CSteamID.Nil;
            var parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i + 1 < parts.Length; i++)
            {
                ulong id;
                if (parts[i] == ConnectPrefix && ulong.TryParse(parts[i + 1], out id)) return new CSteamID(id);
            }
            return CSteamID.Nil;
        }

        private void Entered(CSteamID id)
        {
            Id = id;
            SteamFriends.SetRichPresence("connect", ConnectPrefix + " " + id.m_SteamID);
        }
    }
}
