using System;
using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Shared base for task stations: stable station id, contamination state + visual toggle,
    /// and the infection-risk payout when a Survivor completes a contaminated task.
    /// Global only in the sense that every station is a world object; per-player results are written to PlayerState.
    /// </summary>
    public abstract class TaskStation : MonoBehaviour, IContaminatable
    {
        [Header("Station identity")]
        [Tooltip("Stable id used to dedupe per-player completion. Falls back to the GameObject name if empty (logs an error).")]
        [SerializeField] protected string stationId = "";

        [Header("Infection / sabotage")]
        [Tooltip("Optional child object (glow orb, light, decal) enabled while the station is contaminated.")]
        [SerializeField] protected GameObject contaminationVisual;
        [Tooltip("Infection risk a Healthy survivor receives when completing this station while contaminated.")]
        [SerializeField] protected float infectionRiskOnComplete = 25f;
        [SerializeField] protected bool isContaminated;

        // Round-persistent contamination: each Healthy survivor is charged at most once per Healthy streak.
        // The record stores the PlayerState and its HealthyEpoch at charge time (the epoch advances every time
        // the player transitions back to Healthy), so a player who leaves Healthy and returns is charged again.
        private struct ChargeRecord
        {
            public PlayerState Player;
            public int Epoch;
        }

        private readonly Dictionary<int, ChargeRecord> chargedPlayers = new Dictionary<int, ChargeRecord>();
        private bool warnedMissingStationId;

        /// <summary>(station, contaminatingPlayer-or-null-for-debug). Fired when a station becomes contaminated; never on clear.</summary>
        public event Action<TaskStation, PlayerState> Contaminated;

        /// <summary>
        /// Global broadcast of every real contamination (by != null). Bots subscribe to witness sabotage without
        /// having to know each station instance; subscribers must unsubscribe in OnDestroy.
        /// </summary>
        public static event Action<TaskStation, PlayerState> AnyContaminated;

        public string StationId
        {
            get
            {
                EnsureStationId();
                return stationId;
            }
        }

        public bool IsContaminated => isContaminated;
        public float InfectionRiskOnComplete => infectionRiskOnComplete;

        protected virtual void Awake()
        {
            EnsureStationId();
            RefreshContaminationVisual();
        }

        public void EnsureStationId()
        {
            if (!string.IsNullOrEmpty(stationId)) return;
            stationId = name;
            if (!warnedMissingStationId)
            {
                warnedMissingStationId = true;
                Debug.LogError($"[TaskStation] '{name}' has no stationId assigned. Set a stable unique id in the inspector — falling back to the GameObject name.", this);
            }
        }

        /// <summary>Debug-only hook for testing contamination visuals from the component context menu.</summary>
        [ContextMenu("Debug Contaminate")]
        public void DebugContaminate()
        {
            if (isContaminated) return;
            isContaminated = true;
            RefreshContaminationVisual();
            OnContaminated(null);
            Contaminated?.Invoke(this, null);
            Sfx.Play(SfxId.ContaminationStab);
            Debug.Log($"[TaskStation] {name} debug-contaminated.");
        }

        /// <summary>Single eligibility test shared by the interactor prompt/input, proximity suppression and Contaminate.</summary>
        public virtual bool CanContaminate(PlayerState player)
        {
            if (player == null || !player.IsImposter) return false;
            if (!RoundFlowDirector.AbilitiesUnlocked) return false;
            if (isContaminated) return false;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return false;
            return true;
        }

        /// <summary>Marks the station contaminated. Only a Cursed Imposter can contaminate; idempotent.</summary>
        public virtual void Contaminate(PlayerState by)
        {
            if (!CanContaminate(by)) return;
            isContaminated = true;
            RefreshContaminationVisual();
            OnContaminated(by);
            Contaminated?.Invoke(this, by);
            AnyContaminated?.Invoke(this, by);
            if (by.IsLocalPlayer) Sfx.Play(SfxId.ContaminationStab);
            Debug.Log($"[TaskStation] {name} contaminated by {by.DisplayName}.");
        }

        /// <summary>Called when a contaminating interaction succeeds. Override for VFX / audio / networked RPC.</summary>
        protected virtual void OnContaminated(PlayerState by)
        {
        }

        public virtual void ClearContamination()
        {
            isContaminated = false;
            chargedPlayers.Clear();
            RefreshContaminationVisual();
        }

        /// <summary>
        /// Called by subclasses after a Survivor finishes an interaction at this station.
        /// Contamination persists until the round reset. Each Healthy survivor that completes the
        /// contaminated station is charged the infection risk once per round; Infected and
        /// non-healthy players are ignored and do not clear the contamination.
        /// </summary>
        protected void ApplyContaminatedCompletionRisk(PlayerState player)
        {
            // No risk/role mutation once the round outcome is committed (CrewWon or CursedWon).
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return;
            if (!isContaminated) return;
            if (player == null || player.Role != PlayerRole.Healthy) return;

            int key = GetChargeKey(player);
            if (chargedPlayers.TryGetValue(key, out ChargeRecord record))
            {
                // Same player instance on the same Healthy streak: already paid. A different instance (respawn)
                // or a player who left Healthy and came back (HealthyEpoch advanced) starts a fresh charge.
                if (ReferenceEquals(record.Player, player)
                    && record.Player != null
                    && record.Epoch == player.HealthyEpoch
                    && record.Player.Role == PlayerRole.Healthy)
                {
                    return;
                }
            }

            chargedPlayers[key] = new ChargeRecord { Player = player, Epoch = player.HealthyEpoch };
            player.AddInfectionRisk(infectionRiskOnComplete);
        }

        /// <summary>True when this player, currently Healthy, already paid infection risk at this station on this Healthy streak.</summary>
        protected bool HasCharged(PlayerState player)
        {
            if (player == null || player.Role != PlayerRole.Healthy) return false;
            return chargedPlayers.TryGetValue(GetChargeKey(player), out ChargeRecord record)
                && ReferenceEquals(record.Player, player)
                && record.Player != null
                && record.Epoch == player.HealthyEpoch;
        }

        // Stable PlayerId when one is assigned (multiplayer / server-authoritative use); otherwise the
        // local instance id, preserving single-player behaviour where the default playerId is 0.
        private static int GetChargeKey(PlayerState player)
        {
            int playerId = player.PlayerId;
            return playerId > 0 ? playerId : player.GetInstanceID();
        }

        protected void RefreshContaminationVisual()
        {
            if (contaminationVisual != null) contaminationVisual.SetActive(isContaminated);
        }

        public virtual void ResetStationForRound()
        {
            ClearContamination();
        }
    }
}
