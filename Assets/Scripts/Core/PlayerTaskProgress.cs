using System;
using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Per-player task counter. Each unique task station can be completed once per player.
    /// Completion is keyed by a stable station id so re-entering a station cannot be farmed.
    /// </summary>
    public class PlayerTaskProgress : MonoBehaviour
    {
        [SerializeField] private int tasksRequired = 5;

        private readonly HashSet<string> completedStations = new HashSet<string>();

        private void Awake()
        {
            tasksRequired = Mathf.Max(1, tasksRequired);
        }

        private void OnValidate()
        {
            tasksRequired = Mathf.Max(1, tasksRequired);
        }

        /// <summary>(progress)</summary>
        public event Action<PlayerTaskProgress> Changed;

        public int TasksRequired => tasksRequired;
        public int TasksCompleted => completedStations.Count;
        public int RemainingTasks => Mathf.Max(0, Mathf.Max(1, tasksRequired) - completedStations.Count);
        public bool HasMetGoal => TasksCompleted >= Mathf.Max(1, tasksRequired);

        public bool HasCompleted(string stationKey)
        {
            return !string.IsNullOrEmpty(stationKey) && completedStations.Contains(stationKey);
        }

        /// <summary>
        /// Read-only count of completed station ids that start with <paramref name="prefix"/> (ordinal).
        /// Allocation-free; intended for checklist HUDs grouping credits by id prefix.
        /// </summary>
        public int CountCompletedWithPrefix(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return 0;

            int count = 0;
            foreach (string stationKey in completedStations)
            {
                if (stationKey != null && stationKey.StartsWith(prefix, StringComparison.Ordinal)) count++;
            }
            return count;
        }

        /// <summary>
        /// Copies completed station ids into a caller-owned buffer (buffer is cleared first).
        /// Struct enumerator only; no per-call allocation once the buffer has capacity.
        /// </summary>
        public void CopyCompletedStations(List<string> buffer)
        {
            if (buffer == null) return;
            buffer.Clear();
            foreach (string stationKey in completedStations)
            {
                if (stationKey != null) buffer.Add(stationKey);
            }
        }

        /// <summary>Records one task completion for this player. Returns false if already completed or key is empty.</summary>
        public bool RecordCompletion(string stationKey)
        {
            if (string.IsNullOrEmpty(stationKey)) return false;
            if (!completedStations.Add(stationKey)) return false;
            // Only the local player's own ledger plays the task-complete cue.
            // Fires before Changed so the chime precedes any win/lose stinger raised by outcome evaluation (V05 F2).
            if (PlayerState.LocalPlayer != null && ReferenceEquals(PlayerState.LocalPlayer.Tasks, this))
            {
                Sfx.Play(SfxId.TaskComplete);
            }
            Changed?.Invoke(this);
            return true;
        }

        public void ResetProgress()
        {
            if (completedStations.Count == 0) return;
            completedStations.Clear();
            Changed?.Invoke(this);
        }

        /// <summary>
        /// Networked client reconciliation: replaces the completed station ledger with the host's list.
        /// Fires Changed once only when the set actually differs; no completion SFX.
        /// </summary>
        public void ApplyNetworkCompleted(string[] stationKeys)
        {
            HashSet<string> desired = new HashSet<string>();
            if (stationKeys != null)
            {
                for (int i = 0; i < stationKeys.Length; i++)
                {
                    if (!string.IsNullOrEmpty(stationKeys[i])) desired.Add(stationKeys[i]);
                }
            }

            if (desired.Count == completedStations.Count)
            {
                bool same = true;
                foreach (string key in desired)
                {
                    if (!completedStations.Contains(key)) { same = false; break; }
                }
                if (same) return;
            }

            completedStations.Clear();
            foreach (string key in desired) completedStations.Add(key);
            Changed?.Invoke(this);
        }

        public void SetTasksRequired(int required)
        {
            int clamped = Mathf.Max(1, required);
            if (tasksRequired == clamped) return;
            tasksRequired = clamped;
            Changed?.Invoke(this);
        }
    }
}
