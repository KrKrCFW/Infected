using UnityEngine;

namespace Infected.Networking
{
    /// <summary>
    /// Client-side lobby input bridge for a networked session. The host runs the authoritative
    /// LobbyController (bot joins, countdown, deployment); a client replica intercepts R / Enter / Esc
    /// and forwards them as lobby action messages instead of mutating local lobby state.
    /// Inert in single-player (ClientActive is false when no Netcode client replica exists).
    /// </summary>
    public static class NetworkedLobbyBridge
    {
        public static bool ClientActive => NetcodeStateSync.IsClientReplica;

        public static void TickClient(LobbyController lobby)
        {
            if (lobby == null || !ClientActive) return;

            if (!lobby.IsDeploying && !lobby.CountdownActive && Input.GetKeyDown(KeyCode.R))
            {
                NetcodeStateSync.Instance.SendLobbyAction("toggle_preference");
            }

            if (lobby.CountdownActive && Input.GetKeyDown(KeyCode.Escape))
            {
                NetcodeStateSync.Instance.SendLobbyAction("cancel");
            }

            if (!lobby.CountdownActive && !lobby.IsDeploying
                && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
            {
                NetcodeStateSync.Instance.SendLobbyAction("start");
            }
        }
    }
}
