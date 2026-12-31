using UnityEngine;

namespace Infected
{
    /// <summary>
    /// F3 solo-testing overlay: read-only snapshot of the local player's state (role, infection risk, carried item,
    /// task credits) and the global round (day, phase, outcome, alive count). Draws with OnGUI so it needs no
    /// builder-wired UGUI references and never touches PlayerControlLock, the cursor, or any task panel.
    /// </summary>
    public class DebugStateOverlay : MonoBehaviour
    {
        [SerializeField] private KeyCode toggleKey = KeyCode.F3;
        [SerializeField] private bool startVisible = false;

        private bool visible;
        private float nextRefresh;
        private string cachedText = string.Empty;
        private GUIStyle boxStyle;
        private GUIStyle textStyle;
        private Texture2D background;

        private void Awake()
        {
            visible = startVisible;
        }

        private void Update()
        {
            if (Input.GetKeyDown(toggleKey))
            {
                visible = !visible;
                nextRefresh = 0f;
            }
        }

        private void OnGUI()
        {
            if (!visible) return;

            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.15f;
                cachedText = BuildText();
            }

            EnsureStyles();
            if (boxStyle == null || textStyle == null) return;

            const float width = 360f;
            const float height = 212f;
            // Right side under the task panel so it never sits on top of the controls help card.
            Rect rect = new Rect(Screen.width - width - 14f, 250f, width, height);
            GUI.Box(rect, GUIContent.none, boxStyle);
            GUI.Label(new Rect(rect.x + 12f, rect.y + 8f, rect.width - 24f, rect.height - 16f), cachedText, textStyle);
        }

        private string BuildText()
        {
            PlayerState local = PlayerState.LocalPlayer;
            if (local == null) return "DEBUG STATE — no local PlayerState";

            GameManager game = GameManager.Instance;
            DayCycleManager cycle = DayCycleManager.Instance;

            string role = local.Role.ToString();
            string alive = "—";
            if (game != null && game.Players != null)
            {
                int living = 0;
                for (int i = 0; i < game.Players.Count; i++)
                {
                    PlayerState p = game.Players[i];
                    if (p != null && p.IsAlive) living++;
                }
                alive = $"{living}/{game.Players.Count}";
            }
            string outcome = game != null ? game.Outcome.ToString() : "—";
            string day = cycle != null ? $"DAY {cycle.CurrentDay} / {DayCycleManager.DaysInCycle}" : "DAY —";
            string phase = cycle != null ? cycle.CurrentPhase.ToString() : "—";
            string tasks = local.Tasks != null
                ? $"{local.Tasks.TasksCompleted} / {local.Tasks.TasksRequired}"
                : "—";
            string carried = local.Inventory != null && local.Inventory.HasItem
                ? CarryItemInfo.GetDisplayName(local.Inventory.CarriedItem)
                : "none";
            string risk = $"{local.InfectionRisk:0.#} / {local.InfectionThreshold:0} ({local.InfectionNormalized * 100f:0}%)";

            return
                $"DEBUG STATE  [F3]\n" +
                $"Player:   {local.DisplayName} (id {local.PlayerId})\n" +
                $"Role:     {role}\n" +
                $"Risk:     {risk}\n" +
                $"Tasks:    {tasks}\n" +
                $"Carried:  {carried}\n" +
                $"{day} · {phase}   Alive: {alive}\n" +
                $"Outcome:  {outcome}   Paused: {(PauseMenu.IsPaused ? "yes" : "no")}";
        }

        private void EnsureStyles()
        {
            if (background == null)
            {
                background = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                background.SetPixel(0, 0, new Color(0.03f, 0.04f, 0.06f, 0.82f));
                background.Apply();
            }

            if (boxStyle == null)
            {
                boxStyle = new GUIStyle(GUI.skin.box);
                boxStyle.normal.background = background;
            }

            if (textStyle == null)
            {
                textStyle = new GUIStyle(GUI.skin.label);
                textStyle.fontSize = 14;
                textStyle.alignment = TextAnchor.UpperLeft;
                textStyle.wordWrap = false;
                textStyle.normal.textColor = new Color(0.82f, 0.94f, 1f, 1f);
            }
        }
    }
}
