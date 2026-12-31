using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Compact per-player objective checklist (what THIS player still needs for TasksRequired).
    /// Reads only existing state: PlayerTaskProgress, scene CodeTask/WireTask ids, PlayerDataTaskProgress +
    /// DataTaskManager plan, PlayerFruitProgress + FruitTaskManager order. Event-driven: strings are rebuilt
    /// only when the raw snapshot actually changes. Hidden for CursedImposter and Exiled (no tasks).
    /// </summary>
    public class ObjectiveTrackerHud : MonoBehaviour
    {
        private const string CanvasName = "HUDCanvas";

        [Header("Scene references (auto-resolved if empty)")]
        [SerializeField] private PlayerState player;
        [SerializeField] private DataTaskManager dataTaskManager;
        [SerializeField] private FruitTaskManager fruitTaskManager;

        private bool built;
        private GameObject trackerRoot;
        private Text headerText;
        private Text codeText;
        private Text wireText;
        private Text dataText;
        private Text fruitText;
        private Text footerText;

        // Distinct stable station ids discovered once from the scene.
        private readonly List<string> codeStationIds = new List<string>();
        private readonly List<string> wireStationIds = new List<string>();
        private bool stationsScanned;

        // Current subscriptions.
        private PlayerState boundPlayer;
        private DataTaskManager boundData;
        private FruitTaskManager boundFruit;
        private bool dirty = true;

        // Last computed snapshot: skip string rebuilds when no tracked value changed.
        private bool hasSnapshot;
        private bool snapVisible;
        private int snapRequired;
        private int snapCompleted;
        private int snapCodeTotal;
        private int snapCodeDone;
        private int snapWireTotal;
        private int snapWireDone;
        private int snapDataAvailable;
        private int snapDataTotal;
        private int snapDataDone;
        private int snapUploadDone;
        private int snapFruitAvailable;
        private int snapFruitStep;
        private int snapFruitTrees;
        private int snapPicked;
        private int snapFruitsPerTree;
        private int snapNextTree;

        /// <summary>
        /// Legacy-scene bootstrap: the saved scene carries HUD_Root with DayCycleHud only until
        /// Infected -> Rebuild Demo Scene runs. Attaches one tracker to that HUD_Root so Play works either way.
        /// Builder-wired scenes already carry the component and hit the early return.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void BootstrapOnLegacyScenes()
        {
            if (FindObjectOfType<ObjectiveTrackerHud>() != null) return;
            DayCycleHud dayHud = FindObjectOfType<DayCycleHud>();
            if (dayHud == null) return;
            dayHud.gameObject.AddComponent<ObjectiveTrackerHud>();
        }

        private void Awake()
        {
            EnsureBuilt();
        }

        private void OnDisable()
        {
            Unbind();
            if (trackerRoot != null) trackerRoot.SetActive(false);
        }

        private void LateUpdate()
        {
            EnsureBuilt();

            // Cheap reference check only: no FindObjectOfType, no allocation, no string work.
            PlayerState local = player != null ? player : PlayerState.LocalPlayer;
            DataTaskManager data = dataTaskManager != null ? dataTaskManager : DataTaskManager.Instance;
            FruitTaskManager fruit = fruitTaskManager != null ? fruitTaskManager : FruitTaskManager.Instance;

            if (local != boundPlayer || data != boundData || fruit != boundFruit)
            {
                Bind(local, data, fruit);
            }

            if (!dirty) return;
            dirty = false;
            Refresh();
        }

        private void Bind(PlayerState newPlayer, DataTaskManager newData, FruitTaskManager newFruit)
        {
            Unbind();
            boundPlayer = newPlayer;
            boundData = newData;
            boundFruit = newFruit;

            if (boundPlayer != null)
            {
                if (boundPlayer.Tasks != null) boundPlayer.Tasks.Changed += HandleTaskChanged;
                if (boundPlayer.DataProgress != null) boundPlayer.DataProgress.Changed += HandleDataProgressChanged;
                if (boundPlayer.FruitProgress != null) boundPlayer.FruitProgress.Changed += HandleFruitProgressChanged;
                boundPlayer.RoleChanged += HandleRoleChanged;
            }
            if (boundData != null) boundData.PlanChanged += HandlePlanChanged;
            if (boundFruit != null) boundFruit.OrderChanged += HandleOrderChanged;
            dirty = true;
        }

        private void Unbind()
        {
            if (boundPlayer != null)
            {
                if (boundPlayer.Tasks != null) boundPlayer.Tasks.Changed -= HandleTaskChanged;
                if (boundPlayer.DataProgress != null) boundPlayer.DataProgress.Changed -= HandleDataProgressChanged;
                if (boundPlayer.FruitProgress != null) boundPlayer.FruitProgress.Changed -= HandleFruitProgressChanged;
                boundPlayer.RoleChanged -= HandleRoleChanged;
            }
            if (boundData != null) boundData.PlanChanged -= HandlePlanChanged;
            if (boundFruit != null) boundFruit.OrderChanged -= HandleOrderChanged;
            boundPlayer = null;
            boundData = null;
            boundFruit = null;
            dirty = true;
        }

        private void HandleTaskChanged(PlayerTaskProgress progress) { dirty = true; }
        private void HandleDataProgressChanged(PlayerDataTaskProgress progress) { dirty = true; }
        private void HandleFruitProgressChanged(PlayerFruitProgress progress) { dirty = true; }
        private void HandleRoleChanged(PlayerState state, PlayerRole previous, PlayerRole next) { dirty = true; }
        private void HandlePlanChanged() { dirty = true; }
        private void HandleOrderChanged() { dirty = true; }

        private void EnsureBuilt()
        {
            if (built) return;
            built = true;

            Transform root = RuntimeUi.GetOrCreateUiRoot(this, CanvasName, 0);
            if (root == null) return;

            // Reuse an existing panel if a duplicate component already built it on this canvas.
            Transform existingPanel = root.Find("ObjectivePanel");
            Image panel = existingPanel != null ? existingPanel.GetComponent<Image>() : null;
            if (panel == null)
            {
                panel = RuntimeUi.CreateImage(root, "ObjectivePanel",
                    new Color(0.04f, 0.05f, 0.07f, 0.72f), false);
                RuntimeUi.Place(panel.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                    new Vector2(-26f, -132f), new Vector2(292f, 170f));
            }
            panel.raycastTarget = false;
            trackerRoot = panel.gameObject;

            headerText = GetOrCreateText(panel.transform, "HeaderText", "0/5 TASKS - 5 TO GO", 18,
                RuntimeUi.TextPrimary, new Vector2(18f, -10f), new Vector2(256f, 24f), FontStyle.Bold);
            codeText = GetOrCreateText(panel.transform, "CodeText", string.Empty, 15,
                RuntimeUi.TextPrimary, new Vector2(18f, -40f), new Vector2(256f, 22f));
            wireText = GetOrCreateText(panel.transform, "WireText", string.Empty, 15,
                RuntimeUi.TextPrimary, new Vector2(18f, -64f), new Vector2(256f, 22f));
            dataText = GetOrCreateText(panel.transform, "DataText", string.Empty, 15,
                RuntimeUi.TextPrimary, new Vector2(18f, -88f), new Vector2(256f, 22f));
            fruitText = GetOrCreateText(panel.transform, "FruitText", string.Empty, 15,
                RuntimeUi.TextPrimary, new Vector2(18f, -112f), new Vector2(256f, 22f));
            footerText = GetOrCreateText(panel.transform, "FooterText", "Any 5 tasks count toward the goal", 13,
                RuntimeUi.TextMuted, new Vector2(18f, -138f), new Vector2(256f, 20f));

            if (headerText == null || codeText == null || wireText == null ||
                dataText == null || fruitText == null || footerText == null)
            {
                built = false;
            }
        }

        private static Text GetOrCreateText(Transform parent, string name, string defaultText, int fontSize,
            Color color, Vector2 anchoredPosition, Vector2 sizeDelta, FontStyle style = FontStyle.Normal)
        {
            Transform existing = parent.Find(name);
            Text label = existing != null ? existing.GetComponent<Text>() : null;
            if (label == null)
            {
                label = RuntimeUi.CreateText(parent, name, defaultText, fontSize, color,
                    TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    anchoredPosition, sizeDelta, style);
            }
            if (label != null) label.raycastTarget = false;
            return label;
        }

        private void EnsureStationLists()
        {
            if (stationsScanned) return;
            stationsScanned = true;

            codeStationIds.Clear();
            wireStationIds.Clear();

            CodeTask[] codeTasks = FindObjectsOfType<CodeTask>(true);
            for (int i = 0; i < codeTasks.Length; i++)
            {
                CodeTask task = codeTasks[i];
                if (task == null) continue;
                string id = task.StationId;
                if (!string.IsNullOrEmpty(id) && !codeStationIds.Contains(id)) codeStationIds.Add(id);
            }

            WireTask[] wireTasks = FindObjectsOfType<WireTask>(true);
            for (int i = 0; i < wireTasks.Length; i++)
            {
                WireTask task = wireTasks[i];
                if (task == null) continue;
                string id = task.StationId;
                if (!string.IsNullOrEmpty(id) && !wireStationIds.Contains(id)) wireStationIds.Add(id);
            }
        }

        private void Refresh()
        {
            if (trackerRoot == null || headerText == null || codeText == null || wireText == null ||
                dataText == null || fruitText == null || footerText == null) return;
            EnsureStationLists();

            PlayerState p = boundPlayer;
            bool visible = p != null && p.CanCompleteTasks && p.Tasks != null;

            int required = 0;
            int completed = 0;
            if (p != null && p.Tasks != null)
            {
                required = Mathf.Max(1, p.Tasks.TasksRequired);
                completed = p.Tasks.TasksCompleted;
            }

            int codeTotal = codeStationIds.Count;
            int codeDone = 0;
            int wireTotal = wireStationIds.Count;
            int wireDone = 0;
            if (p != null && p.Tasks != null)
            {
                for (int i = 0; i < codeStationIds.Count; i++)
                {
                    if (p.Tasks.HasCompleted(codeStationIds[i])) codeDone++;
                }
                for (int i = 0; i < wireStationIds.Count; i++)
                {
                    if (p.Tasks.HasCompleted(wireStationIds[i])) wireDone++;
                }
            }

            int dataAvailable = 0;
            int dataTotal = 0;
            int dataDone = 0;
            int uploadDone = 0;
            PlayerDataTaskProgress dataProgress = p != null ? p.DataProgress : null;
            if (dataProgress != null)
            {
                dataAvailable = 1;
                DataTaskManager dm = boundData != null ? boundData : DataTaskManager.Instance;
                if (dm != null && dm.ActiveDownloadIds != null && dm.ActiveDownloadIds.Count > 0)
                {
                    dataTotal = dm.ActiveDownloadIds.Count;
                    for (int i = 0; i < dataTotal; i++)
                    {
                        if (dataProgress.HasDownloaded(dm.ActiveDownloadIds[i])) dataDone++;
                    }
                }
                else
                {
                    dataTotal = Mathf.Max(0, dataProgress.RequiredDownloads);
                    dataDone = Mathf.Clamp(dataProgress.DownloadedCount, 0, dataTotal);
                }
                uploadDone = dataProgress.HasUploaded ? 1 : 0;
            }

            int fruitAvailable = 0;
            int fruitStep = 0;
            int fruitTrees = 0;
            int picked = 0;
            int fruitsPerTree = 0;
            int nextTree = 0;
            PlayerFruitProgress fruitProgress = p != null ? p.FruitProgress : null;
            FruitTaskManager fruitManager = boundFruit != null ? boundFruit : FruitTaskManager.Instance;
            if (fruitProgress != null && fruitManager != null && fruitManager.IsPlanReady)
            {
                fruitAvailable = 1;
                fruitTrees = fruitManager.TreeCount;
                fruitStep = Mathf.Clamp(fruitProgress.CurrentStep, 0, fruitTrees);
                fruitsPerTree = fruitManager.FruitsPerTree;
                picked = Mathf.Clamp(fruitProgress.PickedOnCurrentTree, 0, fruitsPerTree);
                nextTree = fruitStep < fruitTrees ? fruitManager.GetTreeIndexAtStep(fruitStep) : 0;
            }

            bool same = hasSnapshot &&
                snapVisible == visible &&
                snapRequired == required && snapCompleted == completed &&
                snapCodeTotal == codeTotal && snapCodeDone == codeDone &&
                snapWireTotal == wireTotal && snapWireDone == wireDone &&
                snapDataAvailable == dataAvailable && snapDataTotal == dataTotal &&
                snapDataDone == dataDone && snapUploadDone == uploadDone &&
                snapFruitAvailable == fruitAvailable && snapFruitStep == fruitStep &&
                snapFruitTrees == fruitTrees && snapPicked == picked &&
                snapFruitsPerTree == fruitsPerTree && snapNextTree == nextTree;

            if (trackerRoot.activeSelf != visible) trackerRoot.SetActive(visible);
            if (same) return;

            hasSnapshot = true;
            snapVisible = visible;
            snapRequired = required;
            snapCompleted = completed;
            snapCodeTotal = codeTotal;
            snapCodeDone = codeDone;
            snapWireTotal = wireTotal;
            snapWireDone = wireDone;
            snapDataAvailable = dataAvailable;
            snapDataTotal = dataTotal;
            snapDataDone = dataDone;
            snapUploadDone = uploadDone;
            snapFruitAvailable = fruitAvailable;
            snapFruitStep = fruitStep;
            snapFruitTrees = fruitTrees;
            snapPicked = picked;
            snapFruitsPerTree = fruitsPerTree;
            snapNextTree = nextTree;

            if (!visible) return;

            int shownCompleted = Mathf.Min(completed, required);
            int needed = Mathf.Max(0, required - completed);

            headerText.text = needed == 0
                ? $"{shownCompleted}/{required} TASKS - GOAL MET"
                : $"{shownCompleted}/{required} TASKS - {needed} TO GO";
            headerText.color = needed == 0 ? RuntimeUi.Accent : RuntimeUi.TextPrimary;

            int codeRemaining = Mathf.Max(0, codeTotal - codeDone);
            if (codeTotal == 0)
            {
                codeText.text = "[ ] Code stations: none in scene";
                codeText.color = RuntimeUi.TextMuted;
            }
            else if (codeRemaining == 0)
            {
                codeText.text = "[x] Code stations: done";
                codeText.color = RuntimeUi.TextMuted;
            }
            else
            {
                codeText.text = $"[ ] Code stations: {codeRemaining} left";
                codeText.color = RuntimeUi.TextPrimary;
            }

            int wireRemaining = Mathf.Max(0, wireTotal - wireDone);
            if (wireTotal == 0)
            {
                wireText.text = "[ ] Wire stations: none in scene";
                wireText.color = RuntimeUi.TextMuted;
            }
            else if (wireRemaining == 0)
            {
                wireText.text = "[x] Wire stations: done";
                wireText.color = RuntimeUi.TextMuted;
            }
            else
            {
                wireText.text = $"[ ] Wire stations: {wireRemaining} left";
                wireText.color = RuntimeUi.TextPrimary;
            }

            int downloadsRemaining = Mathf.Max(0, dataTotal - dataDone);
            if (dataAvailable == 0)
            {
                dataText.text = "[ ] Data plan: unavailable";
                dataText.color = RuntimeUi.TextMuted;
            }
            else if (uploadDone == 1)
            {
                dataText.text = "[x] Data plan: uploaded";
                dataText.color = RuntimeUi.TextMuted;
            }
            else if (downloadsRemaining > 0)
            {
                dataText.text = $"[ ] Data plan: {dataDone}/{dataTotal} dl + upload";
                dataText.color = RuntimeUi.TextPrimary;
            }
            else
            {
                dataText.text = "[ ] Data plan: upload now";
                dataText.color = RuntimeUi.TextPrimary;
            }

            if (fruitAvailable == 0)
            {
                fruitText.text = "[ ] Fruit trees: unavailable";
                fruitText.color = RuntimeUi.TextMuted;
            }
            else if (fruitStep >= fruitTrees)
            {
                fruitText.text = $"[x] Fruit trees: {fruitTrees}/{fruitTrees} visited";
                fruitText.color = RuntimeUi.TextMuted;
            }
            else
            {
                fruitText.text = $"[ ] Fruit trees: {fruitStep}/{fruitTrees} visited";
                fruitText.color = RuntimeUi.TextPrimary;
            }

            if (needed == 0)
            {
                footerText.text = "All required tasks complete";
            }
            else if (fruitAvailable == 1 && fruitStep < fruitTrees && nextTree > 0)
            {
                footerText.text = $"Next fruit tree: Tree {nextTree} ({picked}/{fruitsPerTree})";
            }
            else
            {
                footerText.text = "Any 5 tasks count toward the goal";
            }
        }
    }
}
