using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Physical fruit tree. Each tree has a fixed Tree Index (1..4); the global order lives in FruitTaskManager
    /// and each player's step / picked count lives in PlayerFruitProgress.
    /// Hold E once per fruit (4 per tree). Wrong tree shows a hint instead of allowing the pick.
    ///
    /// Completion payout (A07 H1/M1): earlier trees credit nothing and charge nothing. Only the tree that finishes
    /// the round for a player records the single task unit, and only after that record succeeds does this tree pay
    /// contamination risk — at most one charge per player per round, from the final tree's own contamination state.
    /// Contamination on the earlier trees is visual only for that round.
    ///
    /// Shared visuals (A11 M2): fruitVisuals are shared world objects. Only the local viewer's prompt and pick
    /// mutate them (player.IsLocalPlayer), so a remote player's progress never hides or reveals fruit on this
    /// client. True per-player visuals for networked play need one visual set per PlayerState indexed by PlayerId;
    /// until then the shared set tracks the local player only.
    /// </summary>
    public class FruitTree : TaskStation, IHoldInteractable
    {
        [Header("Fruit tree")]
        [SerializeField, Range(1, 8)] private int treeIndex = 1;
        [SerializeField] private float pickHoldDuration = 0.55f;
        [Tooltip("Visual fruit objects on this tree (hide as they are plucked). Up to fruitsPerTree used.")]
        [SerializeField] private List<GameObject> fruitVisuals = new List<GameObject>();

        public int TreeIndex => treeIndex;
        public float HoldDuration => Mathf.Max(0.05f, pickHoldDuration);

        private void OnValidate()
        {
            treeIndex = Mathf.Max(1, treeIndex);
            pickHoldDuration = Mathf.Max(0.05f, pickHoldDuration);
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return InteractionPrompt.None;

            FruitTaskManager manager = FruitTaskManager.Instance;
            PlayerFruitProgress progress = player.FruitProgress;
            if (manager == null || progress == null || !manager.IsPlanReady)
            {
                return new InteractionPrompt("Fruit order unavailable", false);
            }

            // Shared visuals follow the local viewer only; remote players never drive this client's fruit set.
            if (player.IsLocalPlayer) SyncVisuals(manager, progress);

            if (progress.CurrentStep >= manager.TreeCount)
            {
                return new InteractionPrompt("Fruit round complete", false);
            }

            int step = progress.CurrentStep;
            int expected = manager.GetTreeIndexAtStep(step);
            if (expected != treeIndex)
            {
                return new InteractionPrompt($"Not your next tree — go to Tree {expected}", false);
            }
            if (!manager.IsExpectedTree(step, this))
            {
                // Duplicate treeIndex in the scene: only the planned instance owns this step.
                return new InteractionPrompt("Not your next tree", false);
            }

            int picked = Mathf.Clamp(progress.PickedOnCurrentTree, 0, manager.FruitsPerTree);
            return new InteractionPrompt($"Hold [E] Pick fruit ({picked}/{manager.FruitsPerTree})", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            // Hold-only. PlayerInteractor handles the ring and calls OnHoldCompleted.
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
            // Route the pick through the authority so the same credit/risk path a server will run is used;
            // the authority re-validates step/range and delegates back to TryPickFor (which syncs visuals).
            if (player != null) GameAuthority.Current.PickFruit(player.PlayerId, treeIndex);
        }

        /// <summary>
        /// Player-based pick used by the hold interaction and by bot task work. Registers one fruit pick for
        /// the player's current step; when the pick finishes the round's tree order the same credit + risk
        /// payout as the interactor path runs. Returns true when the pick was accepted.
        /// </summary>
        public bool TryPickFor(PlayerState player)
        {
            if (player == null || !player.CanCompleteTasks) return false;

            FruitTaskManager manager = FruitTaskManager.Instance;
            PlayerFruitProgress progress = player.FruitProgress;
            if (manager == null || progress == null || !manager.IsPlanReady) return false;

            int step = progress.CurrentStep;
            if (step < 0 || step >= manager.TreeCount) return false;
            if (manager.GetTreeIndexAtStep(step) != treeIndex || !manager.IsExpectedTree(step, this)) return false;

            bool treeFinished = progress.RegisterPick(manager.FruitsPerTree);
            if (player.IsLocalPlayer) SyncVisuals(manager, progress);

            if (!treeFinished) return true;

            Debug.Log($"[FruitTree] {player.DisplayName} finished picking Tree {treeIndex} (step {progress.CurrentStep}/{manager.TreeCount}).");

            // Earlier trees credit nothing and charge nothing; only the final tree pays out (A07 H1).
            if (progress.CurrentStep < manager.TreeCount) return true;

            if (player.Tasks == null)
            {
                Debug.LogError($"[FruitTree] {player.DisplayName} has no PlayerTaskProgress; fruit round credit skipped.", this);
                return true;
            }

            // Credit first, then risk (A07 M1, matches CodeTask's order): a final pick that reaches the task goal
            // settles CrewWon before any infection roll can convert the player.
            if (!player.Tasks.RecordCompletion(FruitTaskManager.CompletionKey)) return true;

            Debug.Log($"[FruitTree] {player.DisplayName} completed the full fruit round.");

            // Once the outcome is committed, do not mutate infection state. TaskStation guards this too; kept here
            // so the tree stays correct against an unmodified base class.
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return true;

            ApplyContaminatedCompletionRisk(player);
            return true;
        }

        /// <summary>Shows fruits for this tree based on one viewer's progress through the global order.</summary>
        private void SyncVisuals(FruitTaskManager manager, PlayerFruitProgress progress)
        {
            if (fruitVisuals == null || fruitVisuals.Count == 0 || manager == null || progress == null) return;

            int limit = Mathf.Min(manager.FruitsPerTree, fruitVisuals.Count);
            int visibleCount;
            int step = manager.GetStepForTree(treeIndex);

            if (progress.CurrentStep >= manager.TreeCount)
            {
                visibleCount = 0;
            }
            else if (step >= 0 && step < progress.CurrentStep)
            {
                // This tree's step already completed — fruits stay picked.
                visibleCount = 0;
            }
            else if (step == progress.CurrentStep)
            {
                visibleCount = Mathf.Clamp(manager.FruitsPerTree - progress.PickedOnCurrentTree, 0, limit);
            }
            else
            {
                // Future or unknown tree — full fruit set.
                visibleCount = limit;
            }

            ApplyVisibleCount(visibleCount);
        }

        private void ApplyVisibleCount(int visibleCount)
        {
            if (fruitVisuals == null) return;
            for (int i = 0; i < fruitVisuals.Count; i++)
            {
                GameObject fruit = fruitVisuals[i];
                if (fruit == null) continue;
                bool shouldBeActive = i < visibleCount;
                if (fruit.activeSelf != shouldBeActive) fruit.SetActive(shouldBeActive);
            }
        }

        /// <summary>
        /// Activates the fruit visuals that belong to this tree's fruit count and hides any extras beyond
        /// FruitsPerTree, so a reset never leaves surplus visuals active when no local viewer is present (A11 L4).
        /// </summary>
        public void ShowAllFruits()
        {
            if (fruitVisuals == null) return;
            FruitTaskManager manager = FruitTaskManager.Instance;
            int limit = manager != null ? Mathf.Min(manager.FruitsPerTree, fruitVisuals.Count) : fruitVisuals.Count;
            ApplyVisibleCount(Mathf.Max(0, limit));
        }

        public override void ResetStationForRound()
        {
            base.ResetStationForRound();
            // Fresh round starts with the full fruit set for every tree. No sync from any player's progress here:
            // the local viewer's next prompt / pick re-syncs the shared visuals (A11 M2/M3).
            ShowAllFruits();
        }
    }
}
