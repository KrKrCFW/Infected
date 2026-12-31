using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Informational Data Task panel (USB download / upload status).
    /// IMPORTANT LAYOUT RULE: the root "DataPanel" Image has Raycast Target DISABLED and stays active;
    /// only the child "PanelContent" is toggled on/off, so this panel can never block clicks or other UI panels.
    /// </summary>
    public class DataTaskUI : MonoBehaviour
    {
        [Header("Data panel hierarchy (auto-built at runtime if empty)")]
        [SerializeField] private GameObject dataPanelRoot;
        [SerializeField] private GameObject panelContent;
        [SerializeField] private Text titleText;
        [SerializeField] private Text bodyText;

        [Header("Optional binding")]
        [SerializeField] private PlayerInteractor interactor;

        private bool built;
        private bool contentVisible;
        private bool lastVisibleRequest;
        private Image rootPanelImage;
        private float rootPanelAlpha = 0.78f;

        // Snapshot of the last rendered state so title/body are rebuilt only when something changes.
        private bool hasSnapshot;
        private DataTaskStation cachedStation;
        private string cachedStationId;
        private bool cachedIsUpload;
        private int cachedDownloaded;
        private int cachedRequired;
        private bool cachedAllDownloads;
        private bool cachedUploaded;
        private bool cachedDownloadedHere;
        private bool cachedTerminalActive;
        private bool cachedHasManager;
        private CarryItemType cachedCarriedItem;
        private bool cachedHasUsb;

        private void Awake()
        {
            EnsureBuilt();
            SetContentVisible(false);
        }

        private void OnDisable()
        {
            // V07 F5: hide via SetContentVisible so the root backdrop alpha is restored along with PanelContent;
            // clearing only the flags left a dark 0.78-alpha rectangle on re-enable until a station was targeted.
            SetContentVisible(false);
            lastVisibleRequest = false;
            contentVisible = false;
            ClearSnapshot();
        }

        private void EnsureBuilt()
        {
            if (built) return;
            built = true;

            Transform root = RuntimeUi.GetOrCreateUiRoot(this, "HUDCanvas", 0);

            if (dataPanelRoot == null)
            {
                Image panelImage = RuntimeUi.CreateImage(root, "DataPanel", new Color(0.04f, 0.055f, 0.08f, 0.78f), false);
                RuntimeUi.Place(panelImage.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 1f),
                    new Vector2(-26f, 190f), new Vector2(392f, 196f));
                dataPanelRoot = panelImage.gameObject;
            }

            // Enforce the layout rule even on a manually wired panel.
            rootPanelImage = dataPanelRoot.GetComponent<Image>();
            if (rootPanelImage != null)
            {
                rootPanelImage.raycastTarget = false;
                if (rootPanelImage.color.a > 0.01f) rootPanelAlpha = rootPanelImage.color.a;
            }

            if (panelContent == null)
            {
                RectTransform contentRt = RuntimeUi.CreateUiObject("PanelContent", dataPanelRoot.transform);
                RuntimeUi.Stretch(contentRt, 14f, 14f, 12f, 12f);
                panelContent = contentRt.gameObject;
            }

            RectTransform contentParent = panelContent.transform as RectTransform;

            if (titleText == null)
            {
                titleText = RuntimeUi.CreateText(contentParent, "Title", "DATA TERMINAL", 22,
                    new Color(0.55f, 0.9f, 0.95f, 1f), TextAnchor.UpperLeft,
                    new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(360f, 30f), FontStyle.Bold);
            }

            if (bodyText == null)
            {
                bodyText = RuntimeUi.CreateText(contentParent, "Body", string.Empty, 18,
                    RuntimeUi.TextPrimary, TextAnchor.UpperLeft,
                    new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -38f), new Vector2(360f, 130f));
                bodyText.lineSpacing = 1.15f;
            }
        }

        private void ResolvePlayer()
        {
            if (interactor != null) return;
            PlayerState local = PlayerState.LocalPlayer;
            if (local != null) interactor = local.GetComponent<PlayerInteractor>();
        }

        private void LateUpdate()
        {
            EnsureBuilt();
            ResolvePlayer();

            bool show = false;

            if (interactor != null && interactor.isActiveAndEnabled && interactor.PlayerState != null &&
                interactor.PlayerState.CanCompleteTasks &&
                !(GameManager.Instance != null && GameManager.Instance.IsRoundOver))
            {
                DataTaskStation station = interactor.CurrentTarget as DataTaskStation;
                if (station != null)
                {
                    show = true;
                    RefreshText(station, interactor.PlayerState);
                }
            }

            if (!show) ClearSnapshot();

            if (show != lastVisibleRequest)
            {
                lastVisibleRequest = show;
                SetContentVisible(show);
            }
        }

        private void RefreshText(DataTaskStation station, PlayerState player)
        {
            PlayerDataTaskProgress progress = player.DataProgress;
            DataTaskManager manager = DataTaskManager.Instance;

            bool isUpload = station.Kind == DataStationKind.Upload;
            string stationId = station.StationId;
            int downloaded = progress != null ? progress.DownloadedCount : 0;
            int required = progress != null ? progress.RequiredDownloads : 3;
            bool allDownloads = progress != null && progress.HasAllDownloads;
            bool uploaded = progress != null && progress.HasUploaded;
            bool downloadedHere = progress != null && progress.HasDownloaded(stationId);
            bool hasManager = manager != null;
            bool terminalActive = manager != null && manager.IsDownloadStationActive(stationId);
            CarryItemType carried = player.Inventory != null ? player.Inventory.CarriedItem : CarryItemType.None;
            bool hasUsb = player.Inventory != null && player.Inventory.Has(CarryItemType.UsbDrive);

            bool unchanged = hasSnapshot &&
                cachedStation == station &&
                cachedStationId == stationId &&
                cachedIsUpload == isUpload &&
                cachedDownloaded == downloaded &&
                cachedRequired == required &&
                cachedAllDownloads == allDownloads &&
                cachedUploaded == uploaded &&
                cachedDownloadedHere == downloadedHere &&
                cachedTerminalActive == terminalActive &&
                cachedHasManager == hasManager &&
                cachedCarriedItem == carried &&
                cachedHasUsb == hasUsb;
            if (unchanged) return;

            hasSnapshot = true;
            cachedStation = station;
            cachedStationId = stationId;
            cachedIsUpload = isUpload;
            cachedDownloaded = downloaded;
            cachedRequired = required;
            cachedAllDownloads = allDownloads;
            cachedUploaded = uploaded;
            cachedDownloadedHere = downloadedHere;
            cachedTerminalActive = terminalActive;
            cachedHasManager = hasManager;
            cachedCarriedItem = carried;
            cachedHasUsb = hasUsb;

            BuildText(station, player, out string title, out string body);
            if (titleText != null) titleText.text = title;
            if (bodyText != null) bodyText.text = body;
        }

        private void ClearSnapshot()
        {
            if (!hasSnapshot) return;
            hasSnapshot = false;
            cachedStation = null;
            cachedStationId = null;
            cachedIsUpload = false;
            cachedDownloaded = 0;
            cachedRequired = 0;
            cachedAllDownloads = false;
            cachedUploaded = false;
            cachedDownloadedHere = false;
            cachedTerminalActive = false;
            cachedHasManager = false;
            cachedCarriedItem = CarryItemType.None;
            cachedHasUsb = false;
        }

        private static void BuildText(DataTaskStation station, PlayerState player, out string title, out string body)
        {
            PlayerDataTaskProgress progress = player.DataProgress;
            DataTaskManager manager = DataTaskManager.Instance;

            bool isUpload = station.Kind == DataStationKind.Upload;
            title = isUpload ? "DATA UPLINK" : "DATA TERMINAL";

            int downloaded = progress != null ? progress.DownloadedCount : 0;
            int required = progress != null ? progress.RequiredDownloads : 3;
            bool allDownloads = progress != null && progress.HasAllDownloads;
            bool uploaded = progress != null && progress.HasUploaded;

            // V07 F3: USB state follows the actual carry slot; the upload consumes the USB, downloaded count does not reset.
            bool hasUsb = player.Inventory != null && player.Inventory.Has(CarryItemType.UsbDrive);
            string usbLine = hasUsb ? "ATTACHED — data payload" : "EMPTY";
            string uploadLine = uploaded ? "COMPLETE" : (allDownloads ? (hasUsb ? "READY" : "NEEDS USB") : "LOCKED");

            string stationLine;
            if (isUpload)
            {
                stationLine = uploaded ? "Uplink complete."
                    : (allDownloads ? (hasUsb ? "Uplink ready — hold E to upload." : "Upload locked — USB drive required.") : $"Locked — needs {required} downloads first.");
            }
            else
            {
                // Fail closed: without the manager we cannot prove the terminal is active.
                bool active = manager != null && manager.IsDownloadStationActive(station.StationId);
                bool done = progress != null && progress.HasDownloaded(station.StationId);
                stationLine = !active ? "Terminal offline this round." : (done ? "Payload already copied from this terminal." : "Terminal online — hold E to copy data.");
            }

            body =
                $"Downloads:  {downloaded} / {required}\n" +
                $"USB drive:  {usbLine}\n" +
                $"Upload:     {uploadLine}\n\n" +
                stationLine;
        }

        private void SetContentVisible(bool visible)
        {
            if (panelContent == null)
            {
                contentVisible = false;
                return;
            }
            if (contentVisible == visible && panelContent.activeSelf == visible) return;
            contentVisible = visible;
            // Only PanelContent is toggled; the DataPanel root stays active with raycastTarget = false.
            // Its backdrop alpha follows content so the empty root never shows as a dark rectangle.
            panelContent.SetActive(visible);
            if (rootPanelImage != null)
            {
                Color color = rootPanelImage.color;
                color.a = visible ? rootPanelAlpha : 0f;
                rootPanelImage.color = color;
            }
        }
    }
}
