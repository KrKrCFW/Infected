using UnityEngine;

namespace Infected
{
    /// <summary>
    /// World router station for the wire-matching task. Multiple stations share one WirePanel,
    /// but each station owns its own seeded right-column shuffle per attempt.
    /// Survivors solve with E; Cursed Imposters contaminate with Q.
    /// </summary>
    public class WireTask : TaskStation, IInteractable
    {
        [Header("Wire task")]
        [SerializeField] private WirePanel panel;
        [SerializeField, Range(2, 6)] private int wireCount = 4;

        private static readonly Color[] Palette =
        {
            new Color(0.90f, 0.20f, 0.22f, 1f), // red
            new Color(0.20f, 0.45f, 0.95f, 1f), // blue
            new Color(0.96f, 0.80f, 0.16f, 1f), // yellow
            new Color(0.20f, 0.80f, 0.36f, 1f), // green
            new Color(0.95f, 0.50f, 0.15f, 1f), // orange
            new Color(0.62f, 0.32f, 0.92f, 1f)  // purple
        };

        private int[] rightOrder = new int[0];
        private int attemptSeed;
        private int attemptId;
        private bool rerollPending;

        public int WireCount => Mathf.Clamp(wireCount, 2, 6);

        /// <summary>Seed backing the current attempt; survives panel close/reopen. Replicated by a networked host.</summary>
        public int AttemptSeed => attemptSeed;

        /// <summary>Monotonic attempt counter, incremented on every shuffle.</summary>
        public int AttemptId => attemptId;

        protected override void Awake()
        {
            base.Awake();
            ValidateStationIdentity();
            BeginAttempt();
        }

        private void OnValidate()
        {
            wireCount = Mathf.Clamp(wireCount, 2, 6);
        }

        /// <summary>
        /// Rolls a fresh local attempt with a new seed. Only the station calls this: Awake, round reset and
        /// confirmed completion. Opening the panel reads the current attempt and never re-rolls it.
        /// </summary>
        public void BeginAttempt()
        {
            BeginAttempt(Random.Range(1, 1000000000));
        }

        /// <summary>
        /// Server-authority hook. The host picks the seed and calls this; the networked layer replicates
        /// (<see cref="AttemptSeed"/>, <see cref="AttemptId"/>) so every client renders the same right column.
        /// Clients must not call this while an attempt is live.
        /// </summary>
        public void BeginAttempt(int seed)
        {
            attemptSeed = seed;
            attemptId++;
            BuildMapping(seed);
        }

        private void BuildMapping(int seed)
        {
            int count = WireCount;
            if (rightOrder == null || rightOrder.Length != count) rightOrder = new int[count];
            for (int i = 0; i < count; i++) rightOrder[i] = i;

            // Scramble first: System.Random correlates the first draw of sequential seeds.
            int mixedSeed = unchecked(seed * 486187739 + 16777619);
            var rng = new System.Random(mixedSeed);

            // Seeded Fisher-Yates: same seed + same wireCount gives the same mapping on every client.
            for (int i = count - 1; i > 0; i--)
            {
                int j = rng.Next(0, i + 1);
                int temp = rightOrder[i];
                rightOrder[i] = rightOrder[j];
                rightOrder[j] = temp;
            }

            // Never present the identity mapping (50% roll for 2 wires, 1/24 for 4): row-to-row matching looks unshuffled.
            if (count > 1 && IsIdentityMapping())
            {
                int temp = rightOrder[0];
                rightOrder[0] = rightOrder[count - 1];
                rightOrder[count - 1] = temp;
            }
        }

        private bool IsIdentityMapping()
        {
            for (int i = 0; i < rightOrder.Length; i++)
            {
                if (rightOrder[i] != i) return false;
            }
            return true;
        }

        public Color GetWireColor(int wireIndex)
        {
            return Palette[Mathf.Clamp(wireIndex, 0, Palette.Length - 1)];
        }

        /// <summary>Returns which left-side colour index sits in the given right-side slot.</summary>
        public int GetRightWireIndexAtSlot(int slot)
        {
            if (rightOrder == null || rightOrder.Length != WireCount) BeginAttempt();
            return rightOrder[Mathf.Clamp(slot, 0, rightOrder.Length - 1)];
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return InteractionPrompt.None;

            if (player.Tasks.HasCompleted(StationId))
            {
                return new InteractionPrompt("Wire panel complete", false);
            }

            return new InteractionPrompt("[E] Open wire panel", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return;
            if (player.Tasks.HasCompleted(StationId)) return;

            WirePanel target = ResolvePanel();
            if (target == null)
            {
                Debug.LogWarning("[WireTask] No WirePanel found in the scene.", this);
                return;
            }

            target.Open(this, interactor);
        }

        private WirePanel ResolvePanel()
        {
            if (panel != null) return panel;

            WirePanel[] panels = FindObjectsOfType<WirePanel>(true);
            if (panels.Length == 1)
            {
                panel = panels[0];
                Debug.LogWarning($"[WireTask] '{name}' has no panel wired; using the single WirePanel in the scene.", this);
                return panel;
            }

            Debug.LogError($"[WireTask] '{name}' has no panel wired and the scene has {panels.Length} WirePanel instances; refusing to guess.", this);
            return null;
        }

        /// <summary>
        /// Called by WirePanel when every wire is connected. Single completion authority: validates the player,
        /// the round state and per-station dedupe. Returns false when the completion is rejected.
        /// </summary>
        public bool CompleteBy(PlayerState player)
        {
            if (player == null || !player.CanCompleteTasks) return false;
            if (player.Tasks == null) return false;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return false;
            if (!player.Tasks.RecordCompletion(StationId)) return false;

            ApplyContaminatedCompletionRisk(player);

            // A completion while this station's panel is open must not reshuffle the board under the
            // solver's hands; defer the reroll until the panel closes (B07 F4).
            WirePanel activePanel = ResolvePanel();
            if (activePanel != null && activePanel.IsOpen && ReferenceEquals(activePanel.ActiveTask, this))
            {
                rerollPending = true;
                Debug.Log($"[WireTask] {player.DisplayName} completed {name} while its board is open; reroll deferred until the panel closes.");
            }
            else
            {
                BeginAttempt();
                Debug.Log($"[WireTask] {player.DisplayName} completed {name}.");
            }
            return true;
        }

        /// <summary>Called by WirePanel after it releases a session; applies a deferred completion reroll.</summary>
        public void NotifyPanelClosed()
        {
            if (!rerollPending) return;
            rerollPending = false;
            BeginAttempt();
            Debug.Log($"[WireTask] {name} board closed; deferred reroll applied.");
        }

        public override void ResetStationForRound()
        {
            base.ResetStationForRound();
            rerollPending = false;
            BeginAttempt();
        }

        // Runtime mirror of the scene-builder uniqueness check; duplicate ids would merge two stations' progress.
        private void ValidateStationIdentity()
        {
            TaskStation[] stations = FindObjectsOfType<TaskStation>(true);
            for (int i = 0; i < stations.Length; i++)
            {
                TaskStation other = stations[i];
                if (other == null || ReferenceEquals(other, this)) continue;
                if (other.StationId == StationId)
                {
                    Debug.LogError($"[WireTask] Duplicate stationId '{StationId}' on '{name}' and '{other.name}'; completion progress would collide.", this);
                    return;
                }
            }
        }
    }
}
