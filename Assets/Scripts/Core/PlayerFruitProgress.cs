using System;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Per-player progress through the randomized fruit tree order.
    /// The shared order of trees lives in FruitTaskManager; how far THIS player has got lives here.
    /// </summary>
    public class PlayerFruitProgress : MonoBehaviour
    {
        [SerializeField] private int currentStep;
        [SerializeField] private int pickedOnCurrentTree;

        /// <summary>(progress)</summary>
        public event Action<PlayerFruitProgress> Changed;

        /// <summary>Index into the global tree order (0 .. TreeCount-1) — i.e. how many trees this player has finished.</summary>
        public int CurrentStep => currentStep;

        /// <summary>How many fruits this player has already plucked at the tree for the current step.</summary>
        public int PickedOnCurrentTree => pickedOnCurrentTree;

        /// <summary>Trees finished this round. Allocation-free; suitable for a checklist HUD.</summary>
        public int TreesCompleted => Mathf.Max(0, currentStep);

        /// <summary>Total trees in the current plan, or 0 when no plan is available.</summary>
        public int TotalTrees
        {
            get
            {
                FruitTaskManager manager = FruitTaskManager.Instance;
                return manager != null && manager.IsPlanReady ? manager.TreeCount : 0;
            }
        }

        /// <summary>Trees still to finish this round (0 when no plan is available).</summary>
        public int RemainingTrees
        {
            get
            {
                int total = TotalTrees;
                return total > 0 ? Mathf.Max(0, total - TreesCompleted) : 0;
            }
        }

        /// <summary>True when the player has finished every tree in the current plan.</summary>
        public bool IsRoundComplete
        {
            get
            {
                FruitTaskManager manager = FruitTaskManager.Instance;
                return manager != null && manager.IsPlanReady && currentStep >= manager.TreeCount;
            }
        }

        /// <summary>Tree index required at the current step, or 0 when the round is complete or no plan is ready.</summary>
        public int CurrentTreeIndex
        {
            get
            {
                FruitTaskManager manager = FruitTaskManager.Instance;
                if (manager == null || !manager.IsPlanReady || currentStep < 0 || currentStep >= manager.TreeCount) return 0;
                return manager.GetTreeIndexAtStep(currentStep);
            }
        }

        /// <summary>Fruits picked this round across finished trees plus the current tree (0 when no plan is available).</summary>
        public int FruitsPicked
        {
            get
            {
                FruitTaskManager manager = FruitTaskManager.Instance;
                if (manager == null || !manager.IsPlanReady) return Mathf.Max(0, pickedOnCurrentTree);

                int perTree = manager.FruitsPerTree;
                int trees = Mathf.Clamp(currentStep, 0, manager.TreeCount);
                return trees * perTree + Mathf.Clamp(pickedOnCurrentTree, 0, perTree);
            }
        }

        /// <summary>Fruits required to finish the round (trees * fruits per tree), or 0 when no plan is available.</summary>
        public int FruitsRequired
        {
            get
            {
                FruitTaskManager manager = FruitTaskManager.Instance;
                return manager != null && manager.IsPlanReady ? manager.TreeCount * manager.FruitsPerTree : 0;
            }
        }

        private void Awake()
        {
            ClampState();
        }

        private void OnValidate()
        {
            ClampState();
        }

        private void ClampState()
        {
            if (currentStep < 0) currentStep = 0;
            if (pickedOnCurrentTree < 0) pickedOnCurrentTree = 0;
        }

        /// <summary>
        /// Registers one plucked fruit. Returns true when the current tree is finished (4 fruits).
        /// The caller checks CurrentStep against the manager's tree count to know if the whole round is done.
        /// </summary>
        public bool RegisterPick(int fruitsPerTree)
        {
            FruitTaskManager manager = FruitTaskManager.Instance;
            if (manager != null && manager.TreeCount > 0 && currentStep >= manager.TreeCount) return false;
            return RegisterPickInternal(fruitsPerTree);
        }

        /// <summary>
        /// Validated pick for a known tree (A11 L5): fails closed unless the plan is ready, the step is in
        /// range, and <paramref name="treeIndex"/> is the tree required at the current step. Uses the
        /// manager's authoritative FruitsPerTree. Returns true when the pick was accepted;
        /// <paramref name="treeFinished"/> is true when that pick completed the tree.
        /// </summary>
        public bool TryRegisterPick(int treeIndex, out bool treeFinished)
        {
            treeFinished = false;
            FruitTaskManager manager = FruitTaskManager.Instance;
            if (manager == null || !manager.IsPlanReady) return false;
            if (currentStep < 0 || currentStep >= manager.TreeCount) return false;
            if (manager.GetTreeIndexAtStep(currentStep) != treeIndex) return false;

            treeFinished = RegisterPickInternal(manager.FruitsPerTree);
            return true;
        }

        private bool RegisterPickInternal(int fruitsPerTree)
        {
            if (currentStep < 0) currentStep = 0;
            if (pickedOnCurrentTree < 0) pickedOnCurrentTree = 0;

            int limit = Mathf.Max(1, fruitsPerTree);
            pickedOnCurrentTree++;
            bool treeCompleted = false;

            if (pickedOnCurrentTree >= limit)
            {
                pickedOnCurrentTree = 0;
                currentStep++;
                treeCompleted = true;
            }

            Changed?.Invoke(this);
            return treeCompleted;
        }

        public void ResetProgress()
        {
            if (currentStep == 0 && pickedOnCurrentTree == 0) return;
            currentStep = 0;
            pickedOnCurrentTree = 0;
            Changed?.Invoke(this);
        }
    }
}
