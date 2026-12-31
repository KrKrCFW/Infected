using System;
using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// GLOBAL data-task plan: picks 3 random download stations from the candidate list and exposes the fixed
    /// upload station. Per-player downloads/uploads live in PlayerDataTaskProgress.
    /// </summary>
    public class DataTaskManager : MonoBehaviour
    {
        public static DataTaskManager Instance { get; private set; }

        [Header("Round plan (global)")]
        [Tooltip("All download-capable stations in the map. Three are chosen at random each round.")]
        [SerializeField] private List<DataTaskStation> downloadCandidates = new List<DataTaskStation>();
        [SerializeField] private DataTaskStation uploadStation;
        [SerializeField] private int downloadsRequired = 3;

        private readonly List<string> activeDownloadIds = new List<string>();
        private readonly List<DataTaskStation> shuffleBuffer = new List<DataTaskStation>();
        private readonly List<DataTaskStation> validCandidateBuffer = new List<DataTaskStation>();

        public DataTaskStation UploadStation => uploadStation;
        public IReadOnlyList<string> ActiveDownloadIds => activeDownloadIds;

        /// <summary>How many downloads are needed this round (clamped to the valid candidates; 0 when none are valid).</summary>
        public int RequiredDownloads
        {
            get
            {
                int candidateCount = CountValidCandidates();
                if (candidateCount == 0) return 0;
                int configured = Mathf.Max(1, downloadsRequired);
                int target = Mathf.Min(configured, candidateCount);
                return activeDownloadIds.Count > 0 ? Mathf.Min(activeDownloadIds.Count, target) : target;
            }
        }

        /// <summary>Raised after a new plan is generated (round start / reroll).</summary>
        public event Action PlanChanged;

        private void Awake()
        {
            Instance = this;
            GeneratePlan();
        }

        private void Start()
        {
            PlayerDataTaskProgress[] allProgress = FindObjectsOfType<PlayerDataTaskProgress>(true);
            for (int i = 0; i < allProgress.Length; i++)
            {
                if (allProgress[i] != null) allProgress[i].ApplyRequiredDownloads(RequiredDownloads);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private int CountValidCandidates()
        {
            return CollectValidCandidates(validCandidateBuffer);
        }

        /// <summary>
        /// V07 F7: shared candidate filter. Keeps non-null Download stations that are not the upload station and
        /// have a non-empty StationId not already taken (first wins). Clears and fills <paramref name="output"/>.
        /// </summary>
        private int CollectValidCandidates(List<DataTaskStation> output)
        {
            if (output == null) return 0;
            output.Clear();
            if (downloadCandidates == null) return 0;

            for (int i = 0; i < downloadCandidates.Count; i++)
            {
                DataTaskStation station = downloadCandidates[i];
                if (station == null) continue;
                if (station.Kind != DataStationKind.Download) continue;
                if (ReferenceEquals(station, uploadStation)) continue;
                string stationId = station.StationId;
                if (string.IsNullOrEmpty(stationId)) continue;

                bool duplicate = false;
                for (int j = 0; j < output.Count; j++)
                {
                    if (output[j].StationId == stationId)
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (duplicate) continue;
                output.Add(station);
            }
            return output.Count;
        }

        /// <summary>Picks a fresh random subset of active download stations. Does not touch per-player progress.</summary>
        public void GeneratePlan()
        {
            activeDownloadIds.Clear();
            CollectValidCandidates(shuffleBuffer);
            int validCount = shuffleBuffer.Count;

            if (validCount == 0)
            {
                Debug.LogError("[DataTaskManager] No valid download candidates (non-null, Download kind, not the upload station, distinct non-empty StationId); data chain unavailable this round.", this);
            }

            // Fisher-Yates shuffle.
            for (int i = shuffleBuffer.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                DataTaskStation temp = shuffleBuffer[i];
                shuffleBuffer[i] = shuffleBuffer[j];
                shuffleBuffer[j] = temp;
            }

            int count = validCount > 0 ? Mathf.Min(Mathf.Max(1, downloadsRequired), validCount) : 0;
            for (int i = 0; i < count; i++)
            {
                activeDownloadIds.Add(shuffleBuffer[i].StationId);
            }

            PlanChanged?.Invoke();
            Debug.Log($"[DataTaskManager] Round plan: {activeDownloadIds.Count} active download terminal(s): {string.Join(", ", activeDownloadIds)}");
        }

        /// <summary>Rerolls the plan (used by round reset). Callers are responsible for resetting player progress.</summary>
        public void RerollPlan()
        {
            GeneratePlan();
        }

        public bool IsDownloadStationActive(string stationId)
        {
            return !string.IsNullOrEmpty(stationId) && activeDownloadIds.Contains(stationId);
        }

        public void SetCandidates(List<DataTaskStation> candidates, DataTaskStation upload)
        {
            downloadCandidates = candidates ?? new List<DataTaskStation>();
            uploadStation = upload;
        }
    }
}
