using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Opening-flow overlay driven by RoundFlowDirector:
    ///  - Deploying: full-screen drop card with room name, first task and countdown.
    ///  - FirstTasks: top-center tracker (X / 6 first tasks done) with the local player's task line.
    ///  - Revealed: center reveal card naming the Cursed Imposter, then fades out.
    /// Poll-only and runtime-built; no scene references required beyond the director.
    /// </summary>
    [DisallowMultipleComponent]
    public class RoundFlowHud : MonoBehaviour
    {
        private const float RevealHoldSeconds = 6.5f;
        private const float RevealFadeIn = 0.25f;
        private const float RevealFadeOut = 0.8f;
        private const int DotCount = 6;

        private RoundFlowDirector director;
        private bool built;

        private CanvasGroup deployGroup;
        private Text deployRoomText;
        private Text deployTaskText;
        private Text deployCountText;
        private RectTransform deployBar;

        private CanvasGroup trackerGroup;
        private Text trackerTitleText;
        private Text trackerLineText;
        private RectTransform trackerBar;
        private Image[] trackerDots;
        private Text[] trackerDotLabels;

        private CanvasGroup revealGroup;
        private Text revealTitleText;
        private Text revealBodyText;
        private Text revealSubText;
        private Image revealAccent;
        private float revealElapsed = -1f;
        private bool revealShown;

        private void Update()
        {
            if (director == null)
            {
                director = RoundFlowDirector.Instance;
                if (director == null)
                {
                    if (built) HideAll();
                    return;
                }
            }
            if (!built)
            {
                Build();
                if (!built) return;
            }

            TickDeployCard();
            TickTracker();
            TickReveal();
        }

        private void HideAll()
        {
            if (deployGroup != null) deployGroup.alpha = 0f;
            if (trackerGroup != null) trackerGroup.alpha = 0f;
            if (revealGroup != null) revealGroup.alpha = 0f;
        }

        // ------------------------------------------------------------------ build

        private void Build()
        {
            RectTransform root = RuntimeUi.GetOrCreateUiRoot(this, "HUDCanvas", RuntimeUi.HudSortingOrder);
            if (root == null) return;

            // --- Deploy card (full-screen dim, top-most sibling within the HUD canvas) ---
            Image dim = RuntimeUi.CreateImage(root, "RoundFlow_DeployCard", new Color(0.015f, 0.02f, 0.03f, 0.9f), false);
            RuntimeUi.Stretch(dim.rectTransform);
            deployGroup = dim.gameObject.AddComponent<CanvasGroup>();
            deployGroup.alpha = 0f;
            deployGroup.interactable = false;
            deployGroup.blocksRaycasts = false;

            RuntimeUi.CreateText(dim.transform, "Kicker", "D E P L O Y I N G", 22, RuntimeUi.Accent, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 150f), new Vector2(900f, 40f), FontStyle.Bold);
            deployRoomText = RuntimeUi.CreateText(dim.transform, "Room", "MAIN HALL", 64, RuntimeUi.TextPrimary, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 62f), new Vector2(1400f, 90f), FontStyle.Bold);
            deployTaskText = RuntimeUi.CreateText(dim.transform, "Task", "First task: Check in terminal", 28, RuntimeUi.TextPrimary, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -22f), new Vector2(1200f, 44f));
            deployBar = RuntimeUi.CreateBar(dim.transform, "CountdownBar", new Color(1f, 1f, 1f, 0.14f), RuntimeUi.Accent,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -78f), new Vector2(520f, 8f));
            deployCountText = RuntimeUi.CreateText(dim.transform, "Countdown", "Separate rooms — one first task each. The infected stays hidden until every student checks in.", 20, RuntimeUi.TextMuted, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -112f), new Vector2(1300f, 34f));

            // --- First-task tracker (top-center) ---
            Image tracker = RuntimeUi.CreateImage(root, "RoundFlow_Tracker", RuntimeUi.HudPanelFill, false);
            RuntimeUi.Place(tracker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -18f), new Vector2(560f, 108f));
            RuntimeUi.EnsureBorder(tracker, RuntimeUi.HudPanelBorder);
            RuntimeUi.AddAccentStrip(tracker, "Accent", RuntimeUi.Accent);
            trackerGroup = tracker.gameObject.AddComponent<CanvasGroup>();
            trackerGroup.alpha = 0f;
            trackerGroup.interactable = false;
            trackerGroup.blocksRaycasts = false;

            trackerTitleText = RuntimeUi.CreateText(tracker.transform, "Title", "FIRST TASKS  0 / 6", 20, RuntimeUi.TextPrimary, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -10f), new Vector2(520f, 28f), FontStyle.Bold);
            trackerLineText = RuntimeUi.CreateText(tracker.transform, "Line", "Your first task: Check in terminal", 17, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -38f), new Vector2(520f, 24f));
            trackerBar = RuntimeUi.CreateBar(tracker.transform, "Progress", RuntimeUi.HudBarTrack, RuntimeUi.Accent,
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(18f, 14f), new Vector2(524f, 6f));

            trackerDots = new Image[DotCount];
            trackerDotLabels = new Text[DotCount];
            for (int i = 0; i < DotCount; i++)
            {
                float x = 18f + i * 88f;
                Image dot = RuntimeUi.CreateCircleImage(tracker.transform, $"Dot_{i}", new Color(1f, 1f, 1f, 0.22f), 12f);
                RuntimeUi.Place(dot.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(x, 34f), new Vector2(12f, 12f));
                trackerDots[i] = dot;

                Text label = RuntimeUi.CreateText(tracker.transform, $"DotLabel_{i}", i == 0 ? "YOU" : $"B{i}", 14, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                    new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(x + 16f, 28f), new Vector2(68f, 22f), FontStyle.Bold);
                trackerDotLabels[i] = label;
            }

            // --- Reveal card (center) ---
            Image reveal = RuntimeUi.CreateImage(root, "RoundFlow_RevealCard", new Color(0.03f, 0.025f, 0.045f, 0.96f), false);
            RuntimeUi.Place(reveal.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(820f, 250f));
            RuntimeUi.EnsureBorder(reveal, new Color(0.82f, 0.4f, 0.98f, 0.55f));
            revealAccent = RuntimeUi.AddAccentStrip(reveal, "Accent", RuntimeUi.Contamination);
            revealGroup = reveal.gameObject.AddComponent<CanvasGroup>();
            revealGroup.alpha = 0f;
            revealGroup.interactable = false;
            revealGroup.blocksRaycasts = false;

            revealTitleText = RuntimeUi.CreateText(reveal.transform, "Title", "THE INFECTED HAS BEEN REVEALED", 34, RuntimeUi.TextPrimary, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -28f), new Vector2(760f, 48f), FontStyle.Bold);
            revealBodyText = RuntimeUi.CreateText(reveal.transform, "Body", "BOT_1 IS THE CURSED IMPOSTER", 44, RuntimeUi.Contamination, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(780f, 64f), FontStyle.Bold);
            revealSubText = RuntimeUi.CreateText(reveal.transform, "Sub", "Watch who contaminates stations and who slips into the vents.", 21, RuntimeUi.TextMuted, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 26f), new Vector2(760f, 34f));

            built = true;
        }

        // ------------------------------------------------------------------ tick pieces

        private void TickDeployCard()
        {
            if (deployGroup == null) return;
            bool deploying = director.Stage == RoundFlowStage.Deploying;
            deployGroup.alpha = deploying ? 1f : 0f;
            if (!deploying) return;

            FirstTaskStation localStation = director.StationFor(0);
            deployRoomText.text = director.RoomNameFor(0);
            if (localStation != null)
            {
                deployTaskText.text = $"First task: {localStation.Title}";
            }
            float total = Mathf.Max(0.1f, director.DeploySeconds);
            float remaining = Mathf.Clamp(director.DeploySecondsRemaining, 0f, total);
            RuntimeUi.SetBarFill(deployBar, 1f - remaining / total);
            deployCountText.text = $"Separate rooms — one first task each. The infected stays hidden until every student checks in.";
        }

        private void TickTracker()
        {
            if (trackerGroup == null) return;
            bool show = director.Stage == RoundFlowStage.FirstTasks;
            trackerGroup.alpha = show ? 1f : 0f;
            if (!show) return;

            int total = Mathf.Max(1, director.FirstTasksTotal);
            int done = director.FirstTasksCompleted;
            trackerTitleText.text = $"FIRST TASKS  {done} / {total}";
            RuntimeUi.SetBarFill(trackerBar, (float)done / total);

            FirstTaskStation localStation = director.StationFor(0);
            bool localDone = director.IsFirstTaskDone(0);
            if (localDone)
            {
                trackerLineText.text = "Your first task is done — waiting for the others.";
                trackerLineText.color = RuntimeUi.Accent;
            }
            else if (localStation != null)
            {
                trackerLineText.text = $"Your first task: {localStation.Title} — {localStation.RoomName}";
                trackerLineText.color = RuntimeUi.TextMuted;
            }
            else
            {
                trackerLineText.text = "Your first task is not configured.";
                trackerLineText.color = RuntimeUi.Danger;
            }

            for (int i = 0; i < DotCount; i++)
            {
                bool exists = i < director.FirstTasksTotal && director.StationFor(i) != null;
                bool isDone = director.IsFirstTaskDone(i);
                if (trackerDots[i] != null)
                {
                    trackerDots[i].color = !exists ? new Color(1f, 1f, 1f, 0.1f)
                        : isDone ? RuntimeUi.Accent : new Color(1f, 1f, 1f, 0.28f);
                }
                if (trackerDotLabels[i] != null)
                {
                    trackerDotLabels[i].color = isDone ? RuntimeUi.TextPrimary : RuntimeUi.TextMuted;
                }
            }
        }

        private void TickReveal()
        {
            if (revealGroup == null) return;
            if (director.Stage == RoundFlowStage.Revealed && !revealShown)
            {
                revealShown = true;
                revealElapsed = 0f;
                PlayerState imposter = director.Imposter;
                bool localIsImposter = imposter != null && imposter.IsLocalPlayer;
                if (imposter == null)
                {
                    revealTitleText.text = "NO INFECTED WAS DEALT";
                    revealBodyText.text = "THE ROUND CONTINUES AS CREW";
                    revealSubText.text = "Tasks are unlocked and the day cycle resumes.";
                }
                else if (localIsImposter)
                {
                    revealTitleText.text = "THE INFECTED HAS BEEN REVEALED";
                    revealBodyText.text = "YOU ARE THE CURSED IMPOSTER";
                    revealSubText.text = "Contaminate stations with [Q], ride the vents, and infect the crew. Keep it quiet.";
                }
                else
                {
                    revealTitleText.text = "THE INFECTED HAS BEEN REVEALED";
                    revealBodyText.text = $"{imposter.DisplayName.ToUpperInvariant()} IS THE CURSED IMPOSTER";
                    revealSubText.text = "Watch who contaminates stations and who slips into the vents. Finish your tasks.";
                }
                revealAccent.color = localIsImposter ? RuntimeUi.Contamination : RuntimeUi.Danger;
                revealBodyText.color = localIsImposter ? RuntimeUi.Contamination : RuntimeUi.Danger;
            }

            if (revealElapsed < 0f)
            {
                revealGroup.alpha = 0f;
                return;
            }

            revealElapsed += Time.unscaledDeltaTime;
            float total = RevealHoldSeconds;
            float alpha;
            if (revealElapsed < RevealFadeIn) alpha = revealElapsed / RevealFadeIn;
            else if (revealElapsed < total) alpha = 1f;
            else if (revealElapsed < total + RevealFadeOut) alpha = 1f - (revealElapsed - total) / RevealFadeOut;
            else
            {
                alpha = 0f;
                revealElapsed = -1f;
            }
            revealGroup.alpha = Mathf.Clamp01(alpha);
        }
    }
}
