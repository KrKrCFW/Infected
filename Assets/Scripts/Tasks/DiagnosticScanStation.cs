using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Science Lab diagnostic terminal. A survivor holds E to run a scan once per day:
    ///  - counts contaminated task stations on campus (names the first two),
    ///  - reads the nearest living bot's bio-sign band (risk-based: STEADY / ELEVATED / FEVERISH).
    /// Never records task progress and never reveals role directly: the Cursed Imposter reads STEADY.
    /// </summary>
    public class DiagnosticScanStation : MonoBehaviour, IHoldInteractable
    {
        private const string PromptReady = "Hold [E] Run diagnostic scan";
        private const string PromptUsed = "Diagnostic terminal — scan tomorrow";
        private const string PromptDenied = "Diagnostic terminal — survivors only";

        [Header("Diagnostic scan")]
        [Tooltip("Seconds E must be held to run the scan.")]
        [SerializeField] private float scanHoldDuration = 2.5f;
        [Tooltip("Max contaminated station ids named in the result toasts (each id gets its own toast row; toast text cap is 48 chars).")]
        [SerializeField] private int maxNamedStations = 2;

        // PlayerState -> day number last scanned. Cleared on round reset.
        private readonly Dictionary<PlayerState, int> lastScanDay = new Dictionary<PlayerState, int>();

        public float HoldDuration => Mathf.Max(0.05f, scanHoldDuration);

        private static int CurrentDay
        {
            get
            {
                DayCycleManager day = DayCycleManager.Instance;
                return day != null ? day.CurrentDay : 0;
            }
        }

        private bool HasScannedToday(PlayerState player)
        {
            if (player == null) return false;
            int day = CurrentDay;
            return lastScanDay.TryGetValue(player, out int scanned) && scanned == day;
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.IsAlive) return InteractionPrompt.None;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return InteractionPrompt.None;
            if (!player.CanCompleteTasks) return new InteractionPrompt(PromptDenied, false);
            if (HasScannedToday(player)) return new InteractionPrompt(PromptUsed, false);
            return new InteractionPrompt(PromptReady, true);
        }

        // Hold-only interaction: PlayerInteractor starts the ring on E down and calls OnHoldCompleted.
        public void Interact(PlayerInteractor interactor)
        {
        }

        public void OnHoldProgress(PlayerInteractor interactor, float progress)
        {
        }

        public void OnHoldCancelled(PlayerInteractor interactor)
        {
        }

        public void OnHoldCompleted(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return;
            if (HasScannedToday(player)) return;

            int day = CurrentDay;
            lastScanDay[player] = day;

            TaskStation[] stations = FindObjectsOfType<TaskStation>(true);
            List<string> contaminated = new List<string>();
            for (int i = 0; i < stations.Length; i++)
            {
                TaskStation station = stations[i];
                if (station == null || !station.IsContaminated) continue;
                contaminated.Add(station.StationId);
            }

            int named = Mathf.Clamp(maxNamedStations, 0, contaminated.Count);
            Color scanColor = new Color(0.45f, 0.9f, 0.95f);

            // One toast per line: station ids run up to 26 chars and the toast HUD caps text at 48,
            // so the count and each named id go on their own row (keys scan_0 / scan_1 / scan_bio).
            List<string> scanLines = new List<string>();
            if (contaminated.Count == 0)
            {
                scanLines.Add("SCAN: no contaminated stations");
            }
            else if (named == 0)
            {
                scanLines.Add("SCAN: " + contaminated.Count + " contaminated");
            }
            else
            {
                scanLines.Add("SCAN: " + contaminated.Count + " contaminated — " + contaminated[0]);
                for (int i = 1; i < named; i++)
                {
                    scanLines.Add("SCAN: also — " + contaminated[i]);
                }
            }

            PlayerState nearest = FindNearestLivingBot(player);
            string bioSummary;
            if (nearest == null)
            {
                bioSummary = "BIO-SIGN: no living teammate detected";
            }
            else
            {
                bioSummary = "BIO-SIGN: " + nearest.DisplayName + " — " + GetRiskBand(nearest);
            }

            if (player.IsLocalPlayer)
            {
                FeedbackToastHud toast = FeedbackToastHud.Instance;
                if (toast != null)
                {
                    for (int i = 0; i < scanLines.Count; i++)
                    {
                        toast.Show(scanLines[i], scanColor, "scan_" + i);
                    }
                    toast.Show(bioSummary, new Color(0.7f, 0.85f, 1f), "scan_bio");
                }
                Sfx.Play(SfxId.HoldComplete);
            }

            string stationSummary = contaminated.Count == 0
                ? "SCAN: no contaminated stations"
                : "SCAN: " + contaminated.Count + " contaminated" + (named > 0 ? ": " + string.Join(", ", contaminated.GetRange(0, named)) : string.Empty);

            Debug.Log($"[DiagnosticScanStation] {player.DisplayName} scanned day {day}: {stationSummary} | {bioSummary}");
        }

        private static PlayerState FindNearestLivingBot(PlayerState scanUser)
        {
            GameManager gm = GameManager.Instance;
            if (gm == null) return null;

            IReadOnlyList<PlayerState> players = gm.Players;
            PlayerState best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState other = players[i];
                if (other == null || ReferenceEquals(other, scanUser)) continue;
                if (!other.IsAlive) continue;
                float sqr = (other.transform.position - scanUser.transform.position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = other;
                }
            }
            return best;
        }

        /// <summary>Risk band only: exposed vacancies read hot, the Cursed (zero risk) reads STEADY.</summary>
        private static string GetRiskBand(PlayerState player)
        {
            float normalized = player.InfectionNormalized;
            if (player.Role == PlayerRole.Healthy || normalized <= 0.001f) return "STEADY";
            if (normalized >= 0.999f) return "FEVERISH";
            return "ELEVATED";
        }

        /// <summary>Called by GameManager.RestartRound so a fresh round starts with scans available.</summary>
        public void ResetForRound()
        {
            // Clear() drops every key, including entries for any destroyed players.
            lastScanDay.Clear();
        }
    }
}
