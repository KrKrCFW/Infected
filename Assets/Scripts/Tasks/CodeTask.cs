using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Keypad code task. Survivors open the modal keypad with E, enter the 4-digit code shown on the note,
    /// and complete the station. Cursed Imposters contaminate with Q instead.
    /// </summary>
    public class CodeTask : TaskStation, IInteractable
    {
        [Header("Code task")]
        [SerializeField] private CodeTaskPanel panel;
        [SerializeField, Range(1, 8)] private int codeLength = 4;

        private string currentCode = "0000";

        public int CodeLength => Mathf.Clamp(codeLength, 1, 8);
        public string CurrentCode => currentCode;

        protected override void Awake()
        {
            base.Awake();
            GenerateCode();
        }

        /// <summary>Generates and stores a fresh numeric code. Called on open, on failure and on round reset.</summary>
        public string GenerateCode()
        {
            int length = CodeLength;
            char[] digits = new char[length];
            for (int i = 0; i < length; i++)
            {
                digits[i] = (char)('0' + Random.Range(0, 10));
            }
            currentCode = new string(digits);
            return currentCode;
        }

        /// <summary>
        /// Wrong-attempt reroll primitive for the authority. Mirrors CompleteBy's panel-open guard:
        /// a wrong entry from another peer must not swap the code under the local player's open keypad.
        /// Returns true when the code was regenerated.
        /// </summary>
        public bool BurnAttempt()
        {
            CodeTaskPanel activePanel = ResolvePanel();
            if (activePanel != null && activePanel.IsOpen && ReferenceEquals(activePanel.ActiveTask, this)) return false;
            GenerateCode();
            return true;
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return InteractionPrompt.None;

            if (player.Tasks.HasCompleted(StationId))
            {
                return new InteractionPrompt("Keypad task complete", false);
            }

            return new InteractionPrompt("[E] Use keypad", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return;
            if (player.Tasks.HasCompleted(StationId)) return;

            CodeTaskPanel target = ResolvePanel();
            if (target == null)
            {
                Debug.LogWarning("[CodeTask] No CodeTaskPanel found in the scene.", this);
                return;
            }

            target.Open(this, interactor);
        }

        private CodeTaskPanel ResolvePanel()
        {
            if (panel == null) panel = FindObjectOfType<CodeTaskPanel>();
            return panel;
        }

        /// <summary>Called by CodeTaskPanel when the correct code is entered. Returns false if rejected.</summary>
        public bool CompleteBy(PlayerState player, string code)
        {
            if (player == null || !player.CanCompleteTasks) return false;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return false;
            if (code != currentCode) return false;
            if (player.Tasks == null || player.Tasks.HasCompleted(StationId)) return false;

            // Credit first, then risk (A07 M1, matches WireTask/FruitTree): the completion that reaches the task
            // goal settles CrewWon first, and TaskStation.ApplyContaminatedCompletionRisk skips post-outcome risk.
            if (!player.Tasks.RecordCompletion(StationId)) return false;
            ApplyContaminatedCompletionRisk(player);

            // Reroll only when nobody has this station's keypad open: a bot completing it while the
            // local player is mid-entry must not change the code under their panel (B07 F4).
            CodeTaskPanel activePanel = ResolvePanel();
            if (activePanel == null || !activePanel.IsOpen || !ReferenceEquals(activePanel.ActiveTask, this))
            {
                GenerateCode();
                Debug.Log($"[CodeTask] {player.DisplayName} completed {name}.");
            }
            else
            {
                Debug.Log($"[CodeTask] {player.DisplayName} completed {name} while its keypad is open; code reroll deferred until the keypad closes.");
            }
            return true;
        }

        public override void ResetStationForRound()
        {
            base.ResetStationForRound();
            GenerateCode();
        }
    }
}
