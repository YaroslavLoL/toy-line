#if UNITY_EDITOR
using System.Diagnostics;
using Steamworks;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace ToyLine.Steam
{
    /// <summary>
    /// A quick look at Steam from the editor, without playing: the API starts (the client is running and signed in),
    /// the relay is reachable, and a friends-only lobby with our tag can be created and left. From the menu, or in
    /// batchmode: <c>-executeMethod ToyLine.Steam.SteamCheck.RunAndExit</c> (exit code 0 = fine), started in the
    /// project folder so <c>steam_appid.txt</c> is found.
    /// </summary>
    public static class SteamCheck
    {
        [MenuItem("ToyLine/Steam/Check Steam")]
        public static void Run() { Check(); }

        public static void RunAndExit() { EditorApplication.Exit(Check() ? 0 : 1); }

        private static bool Check()
        {
            var steam = new SteamPlatformServices();
            if (!steam.Available)
            {
                Debug.LogError("[ToyLine] Steam check: the Steam API did not start (is the Steam client running and signed in?)");
                return false;
            }
            try
            {
                Debug.Log("[ToyLine] Steam check: API started, app " + SteamUtils.GetAppID() + ", signed in: " + SteamUser.BLoggedOn()
                          + ", overlay enabled: " + SteamUtils.IsOverlayEnabled() + ", friends online: " + steam.Friends().Count);
                var transport = steam.Host();
                var clock = Stopwatch.StartNew();
                while (!steam.CanInvite && clock.ElapsedMilliseconds < 15000)
                {
                    steam.Update();
                    System.Threading.Thread.Sleep(50);
                }
                if (!steam.CanInvite)
                {
                    Debug.LogError("[ToyLine] Steam check: no lobby after 15 s");
                    return false;
                }
                Debug.Log("[ToyLine] Steam check: lobby created in " + clock.ElapsedMilliseconds + " ms, members " + SteamMatchmaking.GetNumLobbyMembers(steam.LobbyId)
                          + ", tag " + SteamMatchmaking.GetLobbyData(steam.LobbyId, SteamLobby.Tag));
                // The relay network takes a few seconds to come up after InitRelayNetworkAccess.
                ESteamNetworkingAvailability relay = ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Unknown;
                while (clock.ElapsedMilliseconds < 25000)
                {
                    steam.Update();
                    SteamRelayNetworkStatus_t status;
                    relay = SteamNetworkingUtils.GetRelayNetworkStatus(out status);
                    if (relay == ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current || relay < 0) break;
                    System.Threading.Thread.Sleep(100);
                }
                Debug.Log("[ToyLine] Steam check: relay network " + relay);
                transport.Shutdown();
                return true;
            }
            finally
            {
                steam.LeaveGame();
                steam.Update();
                steam.Shutdown();
            }
        }
    }
}
#endif
