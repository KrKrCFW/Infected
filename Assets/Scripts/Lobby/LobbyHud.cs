using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Waiting-lobby HUD: roster panel (local player + 5 joining bots), role preference card,
    /// deployment status line and controls. Poll-only, runtime-built on its own overlay canvas.
    /// </summary>
    [DisallowMultipleComponent]
    public class LobbyHud : MonoBehaviour
    {
        private const int RosterSlots = 6;

        [SerializeField] private LobbyController controller;

        private bool built;
        private Text rosterTitle;
        private Text[] slotNames = new Text[RosterSlots];
        private Text[] slotStates = new Text[RosterSlots];
        private Image[] slotDots = new Image[RosterSlots];

        private Text roleValueText;
        private Text roleNoteText;
        private Image roleAccent;

        private Text statusText;
        private Image statusAccent;
        private Text countdownText;

        private static readonly Color[] BotAccents =
        {
            new Color(0.98f, 0.68f, 0.28f, 1f),
            new Color(0.22f, 0.78f, 0.78f, 1f),
            new Color(0.55f, 0.85f, 0.32f, 1f),
            new Color(0.70f, 0.48f, 0.96f, 1f),
            new Color(0.98f, 0.44f, 0.36f, 1f)
        };

        private void Awake()
        {
            if (controller == null) controller = FindObjectOfType<LobbyController>();
        }

        private void Update()
        {
            if (controller == null)
            {
                controller = FindObjectOfType<LobbyController>();
                if (controller == null) return;
            }
            if (!built)
            {
                Build();
                if (!built) return;
            }
            Refresh();
        }

        private void Build()
        {
            Canvas canvas = RuntimeUi.CreateOverlayCanvas("LobbyCanvas", RuntimeUi.HudSortingOrder);
            Transform root = canvas.transform;

            // --- Title block (top-left) ---
            Image titlePanel = RuntimeUi.CreateImage(root, "TitlePanel", RuntimeUi.HudPanelFill);
            RuntimeUi.Place(titlePanel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(430f, 112f));
            RuntimeUi.EnsureBorder(titlePanel, RuntimeUi.HudPanelBorder);
            RuntimeUi.AddAccentStrip(titlePanel, "Accent", RuntimeUi.Danger);
            RuntimeUi.CreateText(titlePanel.transform, "Title", "INFECTED", 44, RuntimeUi.TextPrimary, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -10f), new Vector2(390f, 52f), FontStyle.Bold);
            RuntimeUi.CreateText(titlePanel.transform, "Sub", "WAITING LOBBY  ·  PRE-GAME", 18, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f, -68f), new Vector2(390f, 26f), FontStyle.Bold);

            // --- Roster panel (left) ---
            Image roster = RuntimeUi.CreateImage(root, "RosterPanel", RuntimeUi.HudPanelFill);
            RuntimeUi.Place(roster.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(24f, -20f), new Vector2(430f, 330f));
            RuntimeUi.EnsureBorder(roster, RuntimeUi.HudPanelBorder);
            RuntimeUi.AddAccentStrip(roster, "Accent", RuntimeUi.Accent);
            rosterTitle = RuntimeUi.CreateText(roster.transform, "RosterTitle", "STUDENTS  1 / 6", 21, RuntimeUi.TextPrimary, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -12f), new Vector2(390f, 28f), FontStyle.Bold);

            for (int i = 0; i < RosterSlots; i++)
            {
                float y = -52f - i * 42f;
                Image row = RuntimeUi.CreateImage(roster.transform, $"Slot_{i}", new Color(1f, 1f, 1f, i % 2 == 0 ? 0.045f : 0.02f));
                RuntimeUi.Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(406f, 36f));

                Image dot = RuntimeUi.CreateCircleImage(row.transform, "Dot", new Color(1f, 1f, 1f, 0.25f), 12f);
                RuntimeUi.Place(dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(12f, 12f));
                slotDots[i] = dot;

                slotNames[i] = RuntimeUi.CreateText(row.transform, "Name", i == 0 ? "Player" : $"bot_{i}", 19, RuntimeUi.TextPrimary, TextAnchor.MiddleLeft,
                    new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(32f, 0f), new Vector2(220f, 30f), FontStyle.Bold);
                slotStates[i] = RuntimeUi.CreateText(row.transform, "State", "", 16, RuntimeUi.TextMuted, TextAnchor.MiddleRight,
                    new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(160f, 28f), FontStyle.Bold);
            }

            // --- Role preference card (top-right) ---
            Image role = RuntimeUi.CreateImage(root, "RolePanel", RuntimeUi.HudPanelFill);
            RuntimeUi.Place(role.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(430f, 146f));
            RuntimeUi.EnsureBorder(role, RuntimeUi.HudPanelBorder);
            roleAccent = RuntimeUi.AddAccentStrip(role, "Accent", RuntimeUi.Contamination);
            RuntimeUi.CreateText(role.transform, "RoleTitle", "INFECTED ROLE  ·  [R] TO CHANGE", 17, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -12f), new Vector2(390f, 24f), FontStyle.Bold);
            roleValueText = RuntimeUi.CreateText(role.transform, "RoleValue", "ONE BOT IS INFECTED", 25, RuntimeUi.TextPrimary, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -40f), new Vector2(390f, 34f), FontStyle.Bold);
            roleNoteText = RuntimeUi.CreateText(role.transform, "RoleNote", "Classic: the infected bot is revealed after all first tasks.", 16, RuntimeUi.TextMuted, TextAnchor.UpperLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -80f), new Vector2(390f, 52f));
            roleNoteText.horizontalOverflow = HorizontalWrapMode.Wrap;

            // --- Status banner (bottom-center) ---
            Image status = RuntimeUi.CreateImage(root, "StatusPanel", RuntimeUi.HudPanelFill);
            RuntimeUi.Place(status.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 74f), new Vector2(760f, 78f));
            RuntimeUi.EnsureBorder(status, RuntimeUi.HudPanelBorder);
            statusAccent = RuntimeUi.AddAccentStrip(status, "Accent", RuntimeUi.Accent);
            statusText = RuntimeUi.CreateText(status.transform, "Status", "WAITING FOR PLAYERS…", 25, RuntimeUi.TextPrimary, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 8f), new Vector2(720f, 36f), FontStyle.Bold);
            countdownText = RuntimeUi.CreateText(status.transform, "Countdown", "", 17, RuntimeUi.TextMuted, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -20f), new Vector2(720f, 24f));

            // --- Controls hint (bottom-right) ---
            Image hint = RuntimeUi.CreateImage(root, "ControlsPanel", RuntimeUi.HudPanelFill);
            RuntimeUi.Place(hint.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24f, 24f), new Vector2(400f, 92f));
            RuntimeUi.EnsureBorder(hint, RuntimeUi.HudPanelBorder);
            RuntimeUi.CreateText(hint.transform, "Line1", "WASD move  ·  Mouse look  ·  E use console", 16, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -10f), new Vector2(372f, 24f));
            RuntimeUi.CreateText(hint.transform, "Line2", "ENTER deploy (all ready)  ·  R infected role  ·  ESC cancel", 16, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -38f), new Vector2(372f, 24f));
            RuntimeUi.CreateText(hint.transform, "Line3", "5 bots join automatically — watch the roster fill.", 15, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -64f), new Vector2(372f, 22f));

            built = true;
        }

        private void Refresh()
        {
            if (controller == null) return;
            int total = controller.TotalCount;
            int joined = controller.JoinedCount;
            rosterTitle.text = $"STUDENTS  {joined} / {total}";

            for (int i = 0; i < RosterSlots; i++)
            {
                bool exists = i < total;
                bool isJoined;
                string name;
                Color accent;
                if (i == 0)
                {
                    isJoined = true;
                    name = "Player";
                    accent = RuntimeUi.Accent;
                }
                else
                {
                    LobbyActor actor = controller.ActorFor(i);
                    isJoined = actor != null && actor.Joined;
                    name = actor != null ? actor.DisplayName : $"bot_{i}";
                    accent = actor != null ? actor.Accent : BotAccents[(i - 1) % BotAccents.Length];
                }

                if (slotNames[i] != null) slotNames[i].text = exists ? name : "—";
                if (slotDots[i] != null) slotDots[i].color = !exists ? new Color(1f, 1f, 1f, 0.08f) : isJoined ? accent : new Color(1f, 1f, 1f, 0.2f);
                if (slotStates[i] != null)
                {
                    slotStates[i].text = !exists ? "" : isJoined ? (i == 0 ? "YOU · READY" : "JOINED") : "JOINING…";
                    slotStates[i].color = isJoined ? (i == 0 ? RuntimeUi.Accent : accent) : RuntimeUi.TextMuted;
                }
            }

            bool preferLocal = LobbySession.PreferLocalInfected;
            roleValueText.text = preferLocal ? "YOU ARE THE INFECTED" : "ONE BOT IS INFECTED";
            roleValueText.color = preferLocal ? RuntimeUi.Contamination : RuntimeUi.TextPrimary;
            roleNoteText.text = preferLocal
                ? "First task is fake: you play as crew until the reveal, then sabotage, vents and infection unlock."
                : "Classic: the infected bot is revealed after all six first tasks are done.";
            if (roleAccent != null) roleAccent.color = preferLocal ? RuntimeUi.Contamination : RuntimeUi.Accent;

            if (controller.IsDeploying)
            {
                statusText.text = "DEPLOYING TO SCHOOL…";
                statusText.color = RuntimeUi.Accent;
                countdownText.text = "Separate rooms — one first task each.";
                if (statusAccent != null) statusAccent.color = RuntimeUi.Accent;
            }
            else if (controller.CountdownActive)
            {
                statusText.text = $"DEPLOYING IN {Mathf.CeilToInt(controller.CountdownRemaining)}…";
                statusText.color = new Color(0.55f, 0.8f, 1f, 1f);
                countdownText.text = "Press [Esc] to cancel.";
                if (statusAccent != null) statusAccent.color = new Color(0.45f, 0.72f, 1f, 1f);
            }
            else if (controller.AllJoined)
            {
                statusText.text = "ALL 6 READY — DEPLOY WHEN READY";
                statusText.color = RuntimeUi.Accent;
                countdownText.text = "Press [Enter] or walk to the deployment console and press [E].";
                if (statusAccent != null) statusAccent.color = RuntimeUi.Accent;
            }
            else
            {
                statusText.text = "WAITING FOR PLAYERS…";
                statusText.color = RuntimeUi.TextPrimary;
                countdownText.text = $"Students joining ({joined}/{total})";
                if (statusAccent != null) statusAccent.color = new Color(1f, 0.62f, 0.22f, 1f);
            }
        }
    }
}
