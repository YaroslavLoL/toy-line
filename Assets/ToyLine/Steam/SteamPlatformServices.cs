using System;
using System.Collections.Generic;
using System.IO;
using Steamworks;
using ToyLine.Core.Net;
using ToyLine.Game;
using UnityEngine;

namespace ToyLine.Steam
{
    /// <summary>
    /// Steam through Steamworks.NET (AppID 480 during M1, see <see cref="DevAppId"/>). Hosting goes through Steam's
    /// relay with a friends-only lobby; friends join by an invite (overlay or the lobby's friends panel) or "Join game"
    /// in the friends list, both only while their game is running: with AppID 480 Steam would start Spacewar, not this
    /// game. Names come from Steam. Achievements, stats, the store page and the demo flag are stubs until M3.
    /// </summary>
    public sealed class SteamPlatformServices : IPlatformServices
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            PlatformServices.Factory = () => new SteamPlatformServices();
        }

        private readonly SteamLobby _lobby;
        private readonly List<PlatformFriend> _friends = new List<PlatformFriend>();
        private Callback<GameLobbyJoinRequested_t> _onLobbyJoin;
        private Callback<GameRichPresenceJoinRequested_t> _onPresenceJoin;
        private PlatformJoin _join;
        private bool _running;

        /// <summary>
        /// Spacewar, Valve's test app, until the game has its own AppID (M3). Steam reads it from
        /// <c>steam_appid.txt</c> in the working folder: the project in the editor, the game's folder for a Windows
        /// build, but <c>/</c> for a Mac app opened in Finder; so it also goes in <c>SteamAppId</c>, the variable Steam
        /// itself sets when it starts a game.
        /// </summary>
        public const uint DevAppId = 480;

        public SteamPlatformServices()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId")) && !File.Exists("steam_appid.txt"))
            {
                Environment.SetEnvironmentVariable("SteamAppId", DevAppId.ToString());
                Environment.SetEnvironmentVariable("SteamGameId", DevAppId.ToString());
            }
            string error;
            var result = SteamAPI.InitEx(out error);
            if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
            {
                Debug.Log("[ToyLine] Steam is not available (" + result + "): " + error);
                return;
            }
            _running = true;
            PlayerName = SteamFriends.GetPersonaName();
            Debug.Log("[ToyLine] Steam started: app " + SteamUtils.GetAppID() + ", overlay " + (SteamUtils.IsOverlayEnabled() ? "on" : "off"));
            SteamMessaging.Init();
            SteamNetworkingUtils.InitRelayNetworkAccess();
            _lobby = new SteamLobby();
            _onLobbyJoin = Callback<GameLobbyJoinRequested_t>.Create(r => JoinLobby(r.m_steamIDLobby));
            _onPresenceJoin = Callback<GameRichPresenceJoinRequested_t>.Create(r => JoinLobby(SteamLobby.ParseConnect(r.m_rgchConnect)));

            // Started from an invite with "+connect_lobby <id>".
            var lobby = SteamLobby.ParseConnect(string.Join(" ", Environment.GetCommandLineArgs()));
            if (lobby.IsValid()) JoinLobby(lobby);
        }

        public bool Available { get { return _running; } }
        public string PlayerName { get; private set; }

        public void Update()
        {
            if (!_running) return;
            SteamAPI.RunCallbacks();
            SteamMessaging.Update();
        }

        public ITransport Host()
        {
            if (!_running) return null;
            _lobby.Create(4);
            return new SteamTransport(_lobby.IsMember);
        }

        public bool CanInvite { get { return _running && _lobby.InLobby; } }

        internal CSteamID LobbyId { get { return _lobby != null ? _lobby.Id : CSteamID.Nil; } }

        public void InviteFriends()
        {
            if (CanInvite) SteamFriends.ActivateGameOverlayInviteDialog(_lobby.Id);
        }

        public IReadOnlyList<PlatformFriend> Friends()
        {
            _friends.Clear();
            if (!_running) return _friends;
            var app = SteamUtils.GetAppID();
            int n = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (int i = 0; i < n; i++)
            {
                var id = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                if (SteamFriends.GetFriendPersonaState(id) == EPersonaState.k_EPersonaStateOffline) continue;
                FriendGameInfo_t game;
                bool inGame = SteamFriends.GetFriendGamePlayed(id, out game) && game.m_gameID.AppID() == app;
                _friends.Add(new PlatformFriend { Id = id.m_SteamID, Name = SteamFriends.GetFriendPersonaName(id), InGame = inGame });
            }
            _friends.Sort((a, b) => a.InGame != b.InGame ? (a.InGame ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return _friends;
        }

        public void Invite(ulong friend)
        {
            if (CanInvite) SteamMatchmaking.InviteUserToLobby(_lobby.Id, new CSteamID(friend));
        }

        public PlatformJoin TakeJoin()
        {
            var join = _join;
            _join = null;
            return join;
        }

        public void SetRichPresence(string status)
        {
            if (_running) SteamFriends.SetRichPresence("status", status ?? "");
        }

        public void LeaveGame()
        {
            if (_running) _lobby.Leave();
        }

        public void Shutdown()
        {
            if (!_running) return;
            _running = false;
            _lobby.Leave();
            SteamFriends.ClearRichPresence();
            if (_onLobbyJoin != null) _onLobbyJoin.Dispose();
            if (_onPresenceJoin != null) _onPresenceJoin.Dispose();
            SteamMessaging.Shutdown();
            SteamAPI.Shutdown();
        }

        public void UnlockAchievement(string id) { }
        public void SetStat(string id, int value) { }
        public void OpenStorePage() { }
        public bool IsDemo { get { return false; } }

        private void JoinLobby(CSteamID lobby)
        {
            if (!lobby.IsValid())
            {
                _join = new PlatformJoin { Error = PlatformJoinError.Gone };
                return;
            }
            if (lobby == _lobby.Id) return; // already in it
            _lobby.Join(lobby, (owner, error) =>
            {
                _join = error != PlatformJoinError.None
                    ? new PlatformJoin { Error = error }
                    : new PlatformJoin { Transport = new SteamTransport(null), Address = owner.m_SteamID.ToString() };
            });
        }
    }
}
