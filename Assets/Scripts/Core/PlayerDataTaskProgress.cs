using System;
using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Per-player progress for the USB data chain: download from the 3 active download stations,
    /// then upload at the fixed upload station. Global plan (which stations are active) lives in DataTaskManager.
    /// </summary>
    public class PlayerDataTaskProgress : MonoBehaviour
    {
        [SerializeField] private int requiredDownloads = 3;

        private readonly HashSet<string> downloadedStationIds = new HashSet<string>();
        private readonly List<string> pruneBuffer = new List<string>();
        private bool uploaded;

        /// <summary>(progress)</summary>
        public event Action<PlayerDataTaskProgress> Changed;

        public int RequiredDownloads => requiredDownloads;
        public int DownloadedCount => downloadedStationIds.Count;
        public int RemainingDownloads => Mathf.Max(0, requiredDownloads - downloadedStationIds.Count);
        public bool HasAllDownloads => downloadedStationIds.Count >= requiredDownloads && requiredDownloads > 0;
        public bool HasAnyDownload => downloadedStationIds.Count > 0;
        public bool HasUploaded => uploaded;
        public bool IsComplete => uploaded;
        public bool HasUsbDrive => inventory != null && inventory.Has(CarryItemType.UsbDrive);

        private PlayerInventory inventory;
        private DataTaskManager subscribedManager;

        private void Awake()
        {
            inventory = GetComponent<PlayerInventory>();
            requiredDownloads = Mathf.Max(1, requiredDownloads);
        }

        private void OnValidate()
        {
            requiredDownloads = Mathf.Max(1, requiredDownloads);
        }

        private void OnEnable()
        {
            SubscribeToPlan(DataTaskManager.Instance);
        }

        private void Start()
        {
            DataTaskManager manager = DataTaskManager.Instance;
            SubscribeToPlan(manager);

            // A10 F9: players enabled after DataTaskManager.Start still pull the round's real requirement.
            if (manager != null && requiredDownloads != manager.RequiredDownloads)
            {
                ApplyRequiredDownloads(manager.RequiredDownloads);
            }
        }

        private void OnDisable()
        {
            if (subscribedManager == null) return;
            subscribedManager.PlanChanged -= HandlePlanChanged;
            subscribedManager = null;
        }

        private void SubscribeToPlan(DataTaskManager manager)
        {
            if (subscribedManager == manager) return;
            if (subscribedManager != null) subscribedManager.PlanChanged -= HandlePlanChanged;
            subscribedManager = manager;
            if (subscribedManager != null) subscribedManager.PlanChanged += HandlePlanChanged;
        }

        // A10 F7: a rerolled plan must not let stale download ids satisfy the new plan.
        private void HandlePlanChanged()
        {
            DataTaskManager manager = subscribedManager != null ? subscribedManager : DataTaskManager.Instance;
            int removed = PruneInactiveDownloads(manager);

            int required = manager != null ? manager.RequiredDownloads : requiredDownloads;
            bool requiredChanged = required != requiredDownloads;
            // A zero-candidate plan reports RequiredDownloads == 0; keep it 0 rather than a phantom 1.
            if (requiredChanged) requiredDownloads = Mathf.Max(0, required);

            if (removed > 0 || requiredChanged) Changed?.Invoke(this);
        }

        /// <summary>Copies the round's required download count from DataTaskManager (does not reset progress).</summary>
        public void ApplyRequiredDownloads(int required)
        {
            int clamped = Mathf.Max(0, required);
            if (requiredDownloads == clamped) return;
            requiredDownloads = clamped;
            Changed?.Invoke(this);
        }

        public bool HasDownloaded(string stationId)
        {
            return !string.IsNullOrEmpty(stationId) && downloadedStationIds.Contains(stationId);
        }

        /// <summary>Copies downloaded station ids into a caller-owned buffer (cleared first). No per-call allocation once the buffer has capacity.</summary>
        public void CopyDownloadedStationIds(List<string> buffer)
        {
            if (buffer == null) return;
            buffer.Clear();
            foreach (string stationId in downloadedStationIds)
            {
                if (stationId != null) buffer.Add(stationId);
            }
        }

        /// <summary>
        /// Marks a download station as downloaded for this player and attaches the USB drive on the first download.
        /// Fails closed when no plan owner exists, the station is not active, the upload already happened,
        /// or the player carries a non-USB item (the USB only enters an empty hand).
        /// </summary>
        public bool RecordDownload(string stationId)
        {
            if (string.IsNullOrEmpty(stationId)) return false;
            if (uploaded) return false;

            DataTaskManager manager = DataTaskManager.Instance;
            if (manager == null || !manager.IsDownloadStationActive(stationId)) return false;
            if (downloadedStationIds.Contains(stationId)) return false;

            PlayerInventory inv = EnsureInventory();
            if (inv != null && inv.HasItem && !inv.Has(CarryItemType.UsbDrive)) return false;

            if (!downloadedStationIds.Add(stationId)) return false;

            if (inv != null && !inv.Has(CarryItemType.UsbDrive))
            {
                if (!inv.TryCarry(CarryItemType.UsbDrive))
                {
                    // Roll back the id so a refused carry cannot count toward the plan.
                    downloadedStationIds.Remove(stationId);
                    return false;
                }
            }

            Changed?.Invoke(this);
            return true;
        }

        public bool CanUpload => HasAllDownloads && !uploaded && inventory != null && inventory.Has(CarryItemType.UsbDrive);

        /// <summary>Completes the upload for this player. Requires all downloads to be done first.</summary>
        public bool RecordUpload()
        {
            if (!CanUpload) return false;
            uploaded = true;
            PlayerInventory inv = EnsureInventory();
            if (inv != null) inv.RemoveItem(CarryItemType.UsbDrive);
            Changed?.Invoke(this);
            return true;
        }

        /// <summary>
        /// Read-only validation for an atomic upload credit: the upload is currently allowed for this player
        /// and <paramref name="tasks"/> has not already credited <paramref name="taskKey"/>.
        /// Fails closed on a null ledger or empty key. Does not touch inventory or progress.
        /// </summary>
        public bool CanCommitUpload(PlayerTaskProgress tasks, string taskKey)
        {
            if (tasks == null || string.IsNullOrEmpty(taskKey)) return false;
            if (!CanUpload) return false;
            return !tasks.HasCompleted(taskKey);
        }

        /// <summary>
        /// A10 F1 atomic upload commit. Latches the upload and consumes the USB, then credits
        /// <paramref name="taskKey"/> in <paramref name="tasks"/>. If the ledger refuses the credit, the latch
        /// and USB are rolled back and false is returned, so credit and consumption cannot diverge.
        /// Recommended call site: DataTaskStation.OnHoldCompleted upload branch, replacing RecordUpload + RecordCompletion.
        /// </summary>
        public bool TryCommitUpload(PlayerTaskProgress tasks, string taskKey)
        {
            if (!CanCommitUpload(tasks, taskKey)) return false;

            uploaded = true;
            PlayerInventory inv = EnsureInventory();
            bool removedUsb = inv != null && inv.RemoveItem(CarryItemType.UsbDrive);
            Changed?.Invoke(this);

            if (!tasks.RecordCompletion(taskKey))
            {
                uploaded = false;
                if (removedUsb && inv != null && !inv.HasItem) inv.SetItem(CarryItemType.UsbDrive);
                Changed?.Invoke(this);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Reverts a RecordUpload() latch and restores the USB when the following task credit failed.
        /// No-op when no upload is latched. Returns true when the USB was restored to an empty hand.
        /// </summary>
        public bool RollbackUpload()
        {
            if (!uploaded) return false;
            uploaded = false;
            PlayerInventory inv = EnsureInventory();
            bool restored = false;
            if (inv != null && !inv.HasItem)
            {
                inv.SetItem(CarryItemType.UsbDrive);
                restored = true;
            }
            Changed?.Invoke(this);
            return restored;
        }

        /// <summary>
        /// Drops downloaded station ids that are no longer in the active plan (A10 F7) and releases a stale
        /// USB when no downloads remain. Does nothing when no manager exists. Returns the number removed.
        /// </summary>
        public int PruneInactiveDownloads()
        {
            int removed = PruneInactiveDownloads(DataTaskManager.Instance);
            if (removed > 0) Changed?.Invoke(this);
            return removed;
        }

        private int PruneInactiveDownloads(DataTaskManager manager)
        {
            if (manager == null || downloadedStationIds.Count == 0) return 0;

            pruneBuffer.Clear();
            foreach (string stationId in downloadedStationIds)
            {
                if (!manager.IsDownloadStationActive(stationId)) pruneBuffer.Add(stationId);
            }

            int removed = pruneBuffer.Count;
            if (removed == 0) return 0;

            for (int i = 0; i < removed; i++) downloadedStationIds.Remove(pruneBuffer[i]);
            pruneBuffer.Clear();

            PlayerInventory inv = EnsureInventory();
            if (downloadedStationIds.Count == 0 && !uploaded && inv != null && inv.Has(CarryItemType.UsbDrive))
            {
                inv.RemoveItem(CarryItemType.UsbDrive);
            }
            return removed;
        }

        public void ResetProgress()
        {
            PlayerInventory inv = EnsureInventory();
            bool hadUsb = inv != null && inv.Has(CarryItemType.UsbDrive);
            bool changed = downloadedStationIds.Count > 0 || uploaded || hadUsb;
            downloadedStationIds.Clear();
            uploaded = false;
            if (hadUsb) inv.RemoveItem(CarryItemType.UsbDrive);
            if (changed) Changed?.Invoke(this);
        }

        private PlayerInventory EnsureInventory()
        {
            if (inventory == null) inventory = GetComponent<PlayerInventory>();
            return inventory;
        }
    }
}
