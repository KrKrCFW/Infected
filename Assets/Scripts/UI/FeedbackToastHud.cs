using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Event-driven feedback toasts (task counter, contamination, infection risk, role, vent, pickup).
    /// Auto-builds 3 pooled rows under the shared HUDCanvas; never blocks raycasts; idle cost is a
    /// reference compare plus a 4 Hz state poll.
    /// </summary>
    [DisallowMultipleComponent]
    public class FeedbackToastHud : MonoBehaviour
    {
        // --- Tuning (named once) -----------------------------------------------------------------
        private const int MaxVisible = 3;
        private const int MaxPending = 8;
        private const float LifeSeconds = 2.6f;
        private const float FadeInSeconds = 0.15f;
        private const float FadeOutSeconds = 0.35f;
        private const int MaxTextLength = 48;
        private const float PollInterval = 0.25f;
        private const string StackName = "ToastStack";

        // Round outcome is already owned by DayCycleHud's center banner; the toast stays quiet unless flipped.
        private static readonly bool ToastRoundOutcome = false;

        // Layout (reference units on the 1920x1080 CanvasScaler rect; x1.3333 at 2560x1440)
        private const float StackTopOffset = 28f;   // anchoredPosition (0, -28) from top-center
        private const float RowWidth = 720f;
        private const float RowHeight = 52f;
        private const float RowPitch = 60f;         // 52 row + 8 gap
        private const float StripWidth = 6f;
        private const int FontSize = 24;

        private static readonly Vector2 StackSize = new Vector2(RowWidth, 200f);
        private static readonly Vector2 TopCenterAnchor = new Vector2(0.5f, 1f);
        private static readonly Color RowBackground = new Color(0.04f, 0.05f, 0.07f, 0.86f);
        private static readonly Color StripTask = new Color(0.35f, 0.85f, 0.72f, 1f);      // RuntimeUi.Accent
        private static readonly Color StripContam = new Color(0.82f, 0.25f, 0.95f, 1f);    // RuntimeUi.Contamination
        private static readonly Color StripDanger = new Color(0.95f, 0.36f, 0.38f, 1f);    // RuntimeUi.Danger
        private static readonly Color StripRole = new Color(0.93f, 0.95f, 0.98f, 1f);      // RuntimeUi.TextPrimary
        private static readonly Color StripVent = new Color(0.86f, 0.62f, 1f, 1f);         // matches CrosshairHud vent color
        private static readonly Color StripItem = new Color(0.55f, 0.9f, 0.95f, 1f);       // matches DataTaskUI title
        private static readonly Color StripCursed = new Color(0.95f, 0.4f, 0.55f, 1f);     // matches DayCycleHud Cursed role color

        private sealed class Row
        {
            public GameObject go;
            public CanvasGroup group;
            public Image strip;
            public Text label;
            public string key;      // null/empty = free
            public float age;
            public bool active;
        }

        private sealed class Pending
        {
            public string key;
            public string text;
            public Color color;
            public bool high;
            public bool used;
        }

        public static FeedbackToastHud Instance { get; private set; }

        private readonly Row[] rows = new Row[MaxVisible];
        private readonly Pending[] pending = new Pending[MaxPending]; // ring buffer
        private int pendingHead;
        private int pendingCount;
        private int droppedCount; // debugger-only counter for overflow drops
        private bool stackActive;
        private bool built;
        private GameObject stackGo;

        // Bindings
        private PlayerState boundPlayer;
        private PlayerVentController boundVent;
        private TaskStation[] boundStations;
        private GameManager boundGameManager;
        private PlayerState cachedLocal;        // last seen LocalPlayer for cheap change detection

        // Baselines
        private int lastTasksCompleted;
        private float lastRisk;
        private PlayerRole lastRole;
        private CarryItemType lastItem;
        private bool roundOver;
        private float pollTimer;

        /// <summary>Coalescing push for future systems / debug. key collapses duplicates; high priority may evict the oldest visible row.</summary>
        public void Push(string key, string text, Color color, bool highPriority = false)
        {
            if (!built) EnsureBuilt();
            if (rows[0] == null) return;

            if (string.IsNullOrEmpty(key)) key = "general";
            if (text == null) text = string.Empty;
            if (text.Length > MaxTextLength) text = text.Substring(0, MaxTextLength);

            // 1. Active coalesce: same key resets the visible row instead of stacking.
            for (int i = 0; i < MaxVisible; i++)
            {
                Row row = rows[i];
                if (row == null || !row.active) continue;
                if (row.key == key)
                {
                    if (row.label.text != text) row.label.text = text;
                    row.strip.color = color;
                    row.age = 0f;
                    return;
                }
            }

            // 2. Pending coalesce.
            for (int i = 0; i < pendingCount; i++)
            {
                Pending entry = pending[(pendingHead + i) % MaxPending];
                if (entry.used && entry.key == key)
                {
                    entry.text = text;
                    entry.color = color;
                    entry.high = highPriority;
                    return;
                }
            }

            // 3. Free pending slot.
            if (pendingCount < MaxPending)
            {
                int slot = (pendingHead + pendingCount) % MaxPending;
                WritePending(slot, key, text, color, highPriority);
                pendingCount++;
                return;
            }

            // 4. Overflow: high priority evicts the oldest visible row; otherwise the oldest pending entry drops.
            if (highPriority)
            {
                int oldest = -1;
                float oldestAge = -1f;
                for (int i = 0; i < MaxVisible; i++)
                {
                    Row row = rows[i];
                    if (row != null && row.active && row.age > oldestAge)
                    {
                        oldestAge = row.age;
                        oldest = i;
                    }
                }

                if (oldest >= 0)
                {
                    Row row = rows[oldest];
                    row.key = key;
                    row.label.text = text;
                    row.strip.color = color;
                    row.age = 0f;
                    row.group.alpha = 0f;
                    return;
                }
            }

            WritePending(pendingHead, key, text, color, highPriority);
            pendingHead = (pendingHead + 1) % MaxPending;
            droppedCount++;
        }

        /// <summary>Public one-liner for new stations (scan/clue, chest, rest): coalesces by key like Push.</summary>
        public void Show(string message, Color color, string key = "notice", bool highPriority = false)
        {
            Push(string.IsNullOrEmpty(key) ? "notice" : key, message, color, highPriority);
        }

        /// <summary>Deactivates every visible row and empties the pending queue.</summary>
        public void ClearAll()
        {
            if (rows[0] == null) return;

            for (int i = 0; i < MaxVisible; i++)
            {
                Row row = rows[i];
                if (row == null) continue;
                row.active = false;
                row.key = null;
                row.age = 0f;
                row.group.alpha = 0f;
                if (row.go.activeSelf) row.go.SetActive(false);
            }

            for (int i = 0; i < MaxPending; i++)
            {
                if (pending[i] != null) pending[i].used = false;
            }
            pendingHead = 0;
            pendingCount = 0;

            if (stackActive && stackGo != null)
            {
                stackActive = false;
                stackGo.SetActive(false);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;
            if (FindObjectOfType<FeedbackToastHud>() != null) return;
            GameObject go = new GameObject("FeedbackToastRuntime");
            go.AddComponent<FeedbackToastHud>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                enabled = false;
                Destroy(this);
                return;
            }
            Instance = this;
            EnsureBuilt();
        }

        private void OnEnable()
        {
            cachedLocal = null;
            TryBind();
        }

        private void Start()
        {
            TryBind();
        }

        private void OnDisable()
        {
            Unbind();
        }

        private void OnDestroy()
        {
            Unbind();
            if (Instance == this) Instance = null;
        }

        // --- Build ------------------------------------------------------------------------------

        private void EnsureBuilt()
        {
            if (built) return;

            Transform root = RuntimeUi.GetOrCreateUiRoot(this, "HUDCanvas", 0);

            // Remove a stale stack left by a previous instance (e.g. domain-reload-disabled play sessions).
            Transform stale = root.Find(StackName);
            if (stale != null) Destroy(stale.gameObject);

            RectTransform stackRt = RuntimeUi.CreateUiObject(StackName, root);
            stackGo = stackRt.gameObject;
            RuntimeUi.Place(stackRt, TopCenterAnchor, TopCenterAnchor, new Vector2(0f, -StackTopOffset), StackSize);

            for (int i = 0; i < MaxVisible; i++)
            {
                Image bg = RuntimeUi.CreateImage(stackRt, "ToastRow" + i, RowBackground, false);
                RectTransform rowRt = bg.rectTransform;
                RuntimeUi.Place(rowRt, TopCenterAnchor, TopCenterAnchor, new Vector2(0f, -i * RowPitch), new Vector2(RowWidth, RowHeight));

                CanvasGroup group = bg.gameObject.AddComponent<CanvasGroup>();
                group.alpha = 0f;
                group.interactable = false;
                group.blocksRaycasts = false;

                Image strip = RuntimeUi.CreateImage(bg.transform, "Strip", StripTask, false);
                RectTransform stripRt = strip.rectTransform;
                stripRt.anchorMin = new Vector2(0f, 0f);
                stripRt.anchorMax = new Vector2(0f, 1f);
                stripRt.pivot = new Vector2(0f, 0.5f);
                stripRt.offsetMin = Vector2.zero;
                stripRt.offsetMax = new Vector2(StripWidth, 0f);

                Text label = RuntimeUi.CreateText(
                    bg.transform, "Label", string.Empty, FontSize, RuntimeUi.TextPrimary, TextAnchor.MiddleLeft,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(RowWidth, RowHeight), FontStyle.Bold);
                RectTransform labelRt = label.rectTransform;
                labelRt.anchorMin = Vector2.zero;
                labelRt.anchorMax = Vector2.one;
                labelRt.pivot = new Vector2(0.5f, 0.5f);
                labelRt.offsetMin = new Vector2(18f, 0f);
                labelRt.offsetMax = new Vector2(-14f, 0f);
                label.horizontalOverflow = HorizontalWrapMode.Wrap;
                label.verticalOverflow = VerticalWrapMode.Truncate;
                label.supportRichText = false;
                label.raycastTarget = false;

                bg.gameObject.SetActive(false);

                Row row = new Row();
                row.go = bg.gameObject;
                row.group = group;
                row.strip = strip;
                row.label = label;
                row.key = null;
                row.age = 0f;
                row.active = false;
                rows[i] = row;
            }

            for (int i = 0; i < MaxPending; i++) pending[i] = new Pending();

            stackGo.SetActive(false);
            stackActive = false;
            built = true;
        }

        private void WritePending(int slot, string key, string text, Color color, bool high)
        {
            Pending entry = pending[slot];
            entry.key = key;
            entry.text = text;
            entry.color = color;
            entry.high = high;
            entry.used = true;
        }

        // --- Binding ----------------------------------------------------------------------------

        private void TryBind()
        {
            PlayerState local = PlayerState.LocalPlayer;
            if (ReferenceEquals(local, cachedLocal)) return;

            Unbind();
            cachedLocal = local;
            if (local == null) return;

            boundPlayer = local;
            local.TaskProgressChanged += HandleTasksChanged;
            local.RoleChanged += HandleRoleChanged;
            local.InfectionRiskChanged += HandleInfectionRiskChanged;
            if (local.Inventory != null) local.Inventory.Changed += HandleInventoryChanged;

            BindVent(local);
            BindStations();
            BindGameManager(GameManager.Instance);
            ResyncBaselines();
        }

        private void BindVent(PlayerState local)
        {
            boundVent = local.GetComponent<PlayerVentController>();
            if (boundVent == null) return;

            boundVent.VentNodeEntered -= HandleVentNodeEntered;
            boundVent.VentNodeEntered += HandleVentNodeEntered;
        }

        private void BindStations()
        {
            // Prototype stations are static scene objects discovered once per bind; each one raises
            // TaskStation.Contaminated when it flips, so no polling is needed.
            boundStations = FindObjectsOfType<TaskStation>(true);
            for (int i = 0; i < boundStations.Length; i++)
            {
                TaskStation station = boundStations[i];
                if (station == null) continue;
                station.Contaminated -= HandleStationContaminated;
                station.Contaminated += HandleStationContaminated;
            }
        }

        private void BindGameManager(GameManager gm)
        {
            if (gm == null || boundGameManager == gm) return;
            if (boundGameManager != null) UnbindGameManager();

            boundGameManager = gm;
            gm.OutcomeChanged += HandleOutcomeChanged;
            gm.RoundRestarted += HandleRoundRestarted;
        }

        private void UnbindGameManager()
        {
            if (boundGameManager != null)
            {
                boundGameManager.OutcomeChanged -= HandleOutcomeChanged;
                boundGameManager.RoundRestarted -= HandleRoundRestarted;
            }
            boundGameManager = null;
        }

        private void UnbindVent()
        {
            if (boundVent != null)
            {
                boundVent.VentNodeEntered -= HandleVentNodeEntered;
            }
            boundVent = null;
        }

        private void Unbind()
        {
            if (boundPlayer != null)
            {
                boundPlayer.TaskProgressChanged -= HandleTasksChanged;
                boundPlayer.RoleChanged -= HandleRoleChanged;
                boundPlayer.InfectionRiskChanged -= HandleInfectionRiskChanged;
                if (boundPlayer.Inventory != null) boundPlayer.Inventory.Changed -= HandleInventoryChanged;
            }
            boundPlayer = null;

            UnbindVent();

            if (boundStations != null)
            {
                for (int i = 0; i < boundStations.Length; i++)
                {
                    TaskStation station = boundStations[i];
                    if (station == null) continue;
                    station.Contaminated -= HandleStationContaminated;
                }
                boundStations = null;
            }

            UnbindGameManager();
            cachedLocal = null;
        }

        private void ResyncBaselines()
        {
            roundOver = boundGameManager != null && boundGameManager.IsRoundOver;
            pollTimer = 0f;

            PlayerState p = boundPlayer;
            if (p != null)
            {
                PlayerTaskProgress tasks = p.Tasks;
                lastTasksCompleted = tasks != null ? tasks.TasksCompleted : 0;
                lastRisk = p.InfectionRisk;
                lastRole = p.Role;
                lastItem = p.Inventory != null ? p.Inventory.CarriedItem : CarryItemType.None;
            }

        }

        // --- Event handlers ---------------------------------------------------------------------

        private void HandleTasksChanged(PlayerState p)
        {
            if (p == null) return;
            PlayerTaskProgress tasks = p.Tasks;
            if (tasks == null) return;

            int required = Mathf.Max(1, tasks.TasksRequired);
            int completed = tasks.TasksCompleted;
            bool increased = completed > lastTasksCompleted;
            lastTasksCompleted = completed;

            if (!increased || roundOver) return;
            int shown = Mathf.Min(completed, required);
            Push("task", "TASK COMPLETE " + shown + "/" + required, StripTask, false);
        }

        private void HandleInfectionRiskChanged(PlayerState p, float current, float threshold)
        {
            float delta = current - lastRisk;
            lastRisk = current;
            // Healthy -> Infected role switches set risk to threshold before raising events; never toast that jump (V01 F2).
            if (p == null || p.Role != PlayerRole.Healthy) return;
            if (delta <= 0.5f || roundOver) return;
            int percent = Mathf.RoundToInt(delta);
            if (percent <= 0) return;
            Push("infection", "INFECTION RISK +" + percent + "%", StripDanger, true);
        }

        private void HandleRoleChanged(PlayerState p, PlayerRole previous, PlayerRole next)
        {
            bool changed = previous != next && next != lastRole;
            lastRole = next;
            if (!changed || roundOver) return;
            Push("role", "ROLE: " + GetRoleLabel(next), GetRoleColor(next), true);
        }

        private void HandleStationContaminated(TaskStation station, PlayerState by)
        {
            if (roundOver) return;
            if (by != null && !by.IsLocalPlayer) return;
            Push("contam", "STATION CONTAMINATED", StripContam, false);
        }

        private void HandleVentNodeEntered(VentNode node)
        {
            if (node == null || roundOver) return;
            // Builder labels already end with " Vent" ("Classroom A Vent") — strip it so the toast is not "VENT: X Vent" (V04-2).
            string name = node.DisplayName;
            if (!string.IsNullOrEmpty(name) && name.EndsWith(" Vent", System.StringComparison.Ordinal))
                name = name.Substring(0, name.Length - 5);
            Push("vent", "VENT: " + (name ?? string.Empty).TrimEnd(), StripVent, false);
        }

        private void HandleInventoryChanged(PlayerInventory inv, CarryItemType item)
        {
            CarryItemType previous = lastItem;
            lastItem = item;
            if (item == CarryItemType.None || previous == item || roundOver) return;
            Push("item", "ITEM PICKED UP: " + CarryItemInfo.GetDisplayName(item), StripItem, false);
        }

        private void HandleOutcomeChanged(GameOutcome outcome)
        {
            if (outcome == GameOutcome.None)
            {
                if (roundOver) HandleRoundRestarted();
                return;
            }

            roundOver = true;
            ClearAll();
            if (ToastRoundOutcome)
            {
                bool crew = outcome == GameOutcome.CrewWon;
                Push("round", crew ? "CREW WINS" : "CURSED WINS", crew ? StripTask : StripCursed, true);
            }
        }

        private void HandleRoundRestarted()
        {
            ClearAll();
            ResyncBaselines();
        }

        private static string GetRoleLabel(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Healthy: return "HEALTHY SURVIVOR";
                case PlayerRole.Infected: return "INFECTED SURVIVOR";
                case PlayerRole.CursedImposter: return "CURSED IMPOSTER";
                case PlayerRole.Exiled: return "EXILED";
                default: return role.ToString();
            }
        }

        private static Color GetRoleColor(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Healthy: return StripTask;
                case PlayerRole.Infected: return StripContam;
                case PlayerRole.CursedImposter: return StripCursed;
                case PlayerRole.Exiled: return StripDanger;
                default: return StripRole;
            }
        }

        // --- Polling safety net (4 Hz) -----------------------------------------------------------

        private void PollSlow()
        {
            // Late bind of GameManager (e.g. spawned after the player) and an IsRoundOver reconcile
            // for any path that changes the outcome without raising OutcomeChanged.
            if (boundGameManager == null)
            {
                GameManager gm = GameManager.Instance;
                if (gm != null) BindGameManager(gm);
            }

            if (boundGameManager != null)
            {
                bool isOver = boundGameManager.IsRoundOver;
                if (isOver && !roundOver)
                {
                    roundOver = true;
                    ClearAll();
                }
                else if (!isOver && roundOver)
                {
                    HandleRoundRestarted();
                }
            }
        }

        // --- Per-frame --------------------------------------------------------------------------

        private void LateUpdate()
        {
            // 1. Late-bind LocalPlayer without allocating (single reference compare per frame).
            if (!ReferenceEquals(cachedLocal, PlayerState.LocalPlayer)) TryBind();

            // 2. 4 Hz safety net: late GameManager bind and round-state reconcile.
            pollTimer += Time.unscaledDeltaTime;
            if (pollTimer >= PollInterval)
            {
                pollTimer = 0f;
                PollSlow();
            }

            // 3. Idle fast path: one bool; no timers, no strings, no Unity calls.
            if (!stackActive && pendingCount == 0) return;

            float dt = Time.unscaledDeltaTime;

            // 4. Age active rows, fade, release finished.
            for (int i = 0; i < MaxVisible; i++)
            {
                Row row = rows[i];
                if (row == null || !row.active) continue;
                row.age += dt;
                if (row.age >= LifeSeconds)
                {
                    row.active = false;
                    row.key = null;
                    row.age = 0f;
                    row.group.alpha = 0f;
                    if (row.go.activeSelf) row.go.SetActive(false);
                    continue;
                }

                float alpha;
                if (row.age < FadeInSeconds) alpha = row.age / FadeInSeconds;
                else if (row.age > LifeSeconds - FadeOutSeconds) alpha = (LifeSeconds - row.age) / FadeOutSeconds;
                else alpha = 1f;
                if (alpha < 0f) alpha = 0f;
                else if (alpha > 1f) alpha = 1f;
                row.group.alpha = alpha;
            }

            // 5. Promote pending into free rows (label.text assigned only here or on coalesce).
            while (pendingCount > 0)
            {
                int free = FindFreeRow();
                if (free < 0) break;

                Pending p = pending[pendingHead];
                pendingHead = (pendingHead + 1) % MaxPending;
                pendingCount--;

                Row row = rows[free];
                row.key = p.key;
                if (row.label.text != p.text) row.label.text = p.text;
                row.strip.color = p.color;
                row.age = 0f;
                row.active = true;
                row.group.alpha = 0f;
                p.used = false;
                p.key = null;
                p.text = null;
                if (!row.go.activeSelf) row.go.SetActive(true);
                if (!stackActive)
                {
                    stackActive = true;
                    stackGo.SetActive(true);
                }
            }

            // 6. Sleep stack when nothing visible and nothing pending.
            if (!AnyRowActive() && pendingCount == 0 && stackActive)
            {
                stackActive = false;
                stackGo.SetActive(false);
            }
        }

        private int FindFreeRow()
        {
            for (int i = 0; i < MaxVisible; i++)
            {
                Row row = rows[i];
                if (row != null && !row.active) return i;
            }
            return -1;
        }

        private bool AnyRowActive()
        {
            for (int i = 0; i < MaxVisible; i++)
            {
                Row row = rows[i];
                if (row != null && row.active) return true;
            }
            return false;
        }
    }
}
