using Infected.Networking;
using UnityEngine;

namespace Infected
{
    public enum DataStationKind
    {
        Download = 0,
        Upload = 1
    }

    /// <summary>
    /// Physical USB data terminal. Tactile Hold [E] interaction: the crosshair ring fills while holding.
    ///  - Download stations: active only if DataTaskManager picked them this round.
    ///  - Upload station: requires all 3 downloads for this player; completing it counts as this player's data task.
    /// Cursed Imposters cannot use terminals, but can contaminate them with Q (inherited from TaskStation;
    /// inactive download terminals reject contamination so sabotage cannot be wasted on a dark terminal).
    ///
    /// Contamination risk invariant (A07 H1): a contaminated data chain must not exceed one task-unit of risk.
    /// Downloads charge nothing; only the final credited Upload completion calls ApplyContaminatedCompletionRisk,
    /// once, after RecordCompletion succeeds. If per-download risk is ever wanted, split infectionRiskOnComplete
    /// across (RequiredDownloads + 1) steps so maxStepsPerTask * riskPerStep stays below the infection threshold.
    /// </summary>
    public class DataTaskStation : TaskStation, IHoldInteractable
    {
        [Header("Data terminal")]
        [SerializeField] private DataStationKind kind = DataStationKind.Download;
        [SerializeField] private float downloadHoldDuration = 2.0f;
        [SerializeField] private float uploadHoldDuration = 3.0f;

        public DataStationKind Kind => kind;

        public float HoldDuration
        {
            get
            {
                float seconds = kind == DataStationKind.Upload ? uploadHoldDuration : downloadHoldDuration;
                return Mathf.Max(0.05f, seconds);
            }
        }

        /// <summary>
        /// A07 M3: inactive download terminals are hidden from survivors, so they must reject contamination too.
        /// Upload terminals always accept contamination; active download terminals defer to base rules.
        /// </summary>
        public override void Contaminate(PlayerState by)
        {
            if (!CanContaminate(by)) return;
            base.Contaminate(by);
        }

        /// <summary>Matches Contaminate's acceptance: inactive download terminals reject; upload and active downloads use base rules.</summary>
        public override bool CanContaminate(PlayerState player)
        {
            if (kind == DataStationKind.Download &&
                (DataTaskManager.Instance == null || !DataTaskManager.Instance.IsDownloadStationActive(StationId)))
            {
                return false;
            }

            return base.CanContaminate(player);
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return InteractionPrompt.None;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return InteractionPrompt.None;

            PlayerDataTaskProgress progress = player.DataProgress;
            if (progress == null) return InteractionPrompt.None;

            DataTaskManager manager = DataTaskManager.Instance;
            if (manager == null) return InteractionPrompt.None;

            if (kind == DataStationKind.Download)
            {
                // Terminals not selected this round stay dark and silent.
                if (!manager.IsDownloadStationActive(StationId)) return InteractionPrompt.None;

                PlayerInventory inventory = player.Inventory;
                if (inventory != null && inventory.HasItem && !inventory.Has(CarryItemType.UsbDrive))
                {
                    string held = CarryItemInfo.GetDisplayName(inventory.CarriedItem);
                    return new InteractionPrompt($"Hands full — carrying {held}", false);
                }

                if (progress.HasDownloaded(StationId))
                {
                    return new InteractionPrompt("Data already copied from this terminal", false);
                }
                if (progress.HasUploaded)
                {
                    return new InteractionPrompt("Data upload already complete", false);
                }

                return new InteractionPrompt($"Hold [E] Download data ({HoldDuration:0.0}s)", true);
            }

            // Upload terminal: only the assigned station is usable. Fail closed when UploadStation is null (A10 F4).
            if (manager.UploadStation != this) return InteractionPrompt.None;

            if (progress.HasUploaded)
            {
                return new InteractionPrompt("Upload complete", false);
            }
            if (!progress.HasAllDownloads)
            {
                return new InteractionPrompt(
                    $"Upload locked — download all data first ({progress.DownloadedCount}/{progress.RequiredDownloads})", false);
            }
            if (!progress.CanUpload)
            {
                return new InteractionPrompt("Upload locked — USB drive required", false);
            }

            return new InteractionPrompt($"Hold [E] Upload data ({HoldDuration:0.0}s)", true);
        }

        // Hold-only interaction: E press is consumed by PlayerInteractor; there is no instant action.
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
            if (player == null) return;
            // Route through the authority so the local upload path matches the bots: role/window/range
            // validation plus round-outcome evaluation on the final credited task.
            GameAuthority.Current.CompleteHold(player.PlayerId, StationId);
        }

        /// <summary>
        /// Player-based completion used by the hold interaction and by bot task work. Same guards and same
        /// side effects as the interactor path (download records progress; upload commits credit + USB + risk).
        /// Returns true when the interaction was accepted (download recorded, or upload committed/credited).
        /// </summary>
        public bool TryCompleteFor(PlayerState player)
        {
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return false;
            if (player == null || !player.CanCompleteTasks) return false;

            PlayerDataTaskProgress progress = player.DataProgress;
            if (progress == null) return false;

            DataTaskManager manager = DataTaskManager.Instance;
            if (manager == null) return false;

            if (kind == DataStationKind.Download)
            {
                if (!manager.IsDownloadStationActive(StationId)) return false;

                PlayerInventory inventory = player.Inventory;
                if (inventory != null && inventory.HasItem && !inventory.Has(CarryItemType.UsbDrive)) return false;

                // Downloads give no task credit and therefore no contamination risk (A07 H1).
                if (!progress.RecordDownload(StationId)) return false;
                Debug.Log($"[DataTaskStation] {player.DisplayName} downloaded data from {name} ({progress.DownloadedCount}/{progress.RequiredDownloads}).");
                return true;
            }

            // Upload terminal: consumes the USB data and counts as one completed task for this player.
            // Fail closed when this is not the assigned upload station (A10 F4).
            if (manager.UploadStation != this) return false;
            if (player.Tasks == null) return false;
            if (!progress.CanUpload) return false;

            // A10 F1 / I14 atomic commit: validate read-only first (upload allowed + task not yet credited),
            // then latch the upload, consume the USB and credit the task in one step. TryCommitUpload rolls
            // back its own latch and USB if the ledger refuses the credit, so credit and consumption cannot diverge.
            if (!progress.CanCommitUpload(player.Tasks, StationId))
            {
                Debug.LogError($"[DataTaskStation] {player.DisplayName} reached the upload at {name} but cannot commit task '{StationId}' (already completed or upload unavailable); USB left untouched.", this);
                return false;
            }

            if (!progress.TryCommitUpload(player.Tasks, StationId))
            {
                progress.RollbackUpload(); // no-op when TryCommitUpload already rolled back; guards any partial latch
                Debug.LogError($"[DataTaskStation] {player.DisplayName} uploaded at {name} but the task credit for '{StationId}' was refused; upload rolled back.", this);
                return false;
            }

            // Single risk charge for the whole data chain: only after the task credit is committed.
            // TaskStation.ApplyContaminatedCompletionRisk skips when the credit ended the round.
            ApplyContaminatedCompletionRisk(player);
            Debug.Log($"[DataTaskStation] {player.DisplayName} uploaded data at {name}.");
            return true;
        }
    }
}
