using System.Collections.Generic;
using UnityEngine;

namespace Infected.Networking
{
    /// <summary>
    /// Debug/QA overlay shown only while a Netcode session is active. Lists the authoritative roster
    /// (clientId, playerId, name), the local player's replicated role / risk / weakness / task progress,
    /// and the last authority command reply received from the host.
    /// </summary>
    public sealed class NetworkedSessionOverlay : MonoBehaviour
    {
        private GUIStyle boxStyle;
        private GUIStyle labelStyle;

        private void OnGUI()
        {
            if (!NetcodeSessionBootstrap.SessionActive) return;
            NetcodeStateSync sync = NetcodeStateSync.Instance;
            if (sync == null) return;

            if (boxStyle == null)
            {
                boxStyle = new GUIStyle(GUI.skin.box) { fontSize = 13 };
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = false };
            }

            GUILayout.BeginArea(new Rect(12f, 12f, 320f, 380f), boxStyle);
            GUILayout.Label((NetcodeStateSync.IsHostAuthority ? "NETCODE HOST" : "NETCODE CLIENT") + "  roster=" + sync.RosterCount, labelStyle);

            List<RosterEntryDto> entries = new List<RosterEntryDto>(sync.Roster.Values);
            entries.Sort((a, b) => a.playerId.CompareTo(b.playerId));
            for (int i = 0; i < entries.Count; i++)
            {
                RosterEntryDto e = entries[i];
                if (e == null) continue;
                GUILayout.Label($"  [{e.playerId}] {e.displayName} (client {e.clientId})" + (e.isHost ? " HOST" : ""), labelStyle);
            }

            PlayerState local = PlayerState.LocalPlayer;
            if (local != null)
            {
                ClassmateMechanicsPrototype mechanics = local.GetComponent<ClassmateMechanicsPrototype>();
                int done = local.Tasks != null ? local.Tasks.TasksCompleted : 0;
                int req = local.Tasks != null ? local.Tasks.TasksRequired : 0;
                GUILayout.Label($"You: playerId {local.PlayerId} '{local.DisplayName}' role={local.Role} risk={local.InfectionRisk:0} weakness={(mechanics != null ? mechanics.Weakness * 100f : 0f):0}% tasks={done}/{req}", labelStyle);
            }

            DayCycleManager cycle = DayCycleManager.Instance;
            if (cycle != null)
            {
                GUILayout.Label($"Cycle: day {cycle.CurrentDay} {cycle.CurrentPhase} ({cycle.PhaseTimeRemaining:0.0}s)", labelStyle);
            }

            if (!string.IsNullOrEmpty(sync.LastReplyText))
            {
                GUILayout.Label("Last reply: " + sync.LastReplyText, labelStyle);
            }
            GUILayout.EndArea();
        }
    }
}
