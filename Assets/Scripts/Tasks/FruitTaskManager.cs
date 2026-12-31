using System;
using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// GLOBAL fruit task plan: a randomized order in which the trees (Tree Index 1..N) must be visited.
    /// Every player follows the same order, but each player tracks their own progress in PlayerFruitProgress.
    ///
    /// Order generation is a pure function of (sorted distinct scene tree indices, seed), using System.Random
    /// for the Fisher-Yates shuffle instead of the unseeded UnityEngine.Random stream:
    ///  - Local play default (orderSeed == 0): a fresh random seed is generated per round and exposed via CurrentSeed.
    ///  - Deterministic local play / tests / replays: set orderSeed in the inspector to replay the same order.
    ///  - Multiplayer hook: the host broadcasts CurrentSeed (or an explicit int[] order) on round start and every
    ///    peer calls ApplyNetworkOrder so all clients rebuild the identical permutation. Every peer must use the
    ///    same randomizeOrder setting and the same set of FruitTree indices.
    /// </summary>
    public class FruitTaskManager : MonoBehaviour
    {
        /// <summary>Station key used for the single task-completion credit awarded for finishing all trees.</summary>
        public const string CompletionKey = "fruit_round";

        /// <summary>Upper bound matching the 4 fruit visuals the scene builder emits per tree.</summary>
        public const int MaxFruitsPerTree = 4;

        public static FruitTaskManager Instance { get; private set; }

        [Tooltip("Expected number of fruit trees in the scene. Mismatches are logged; the scene's actual trees are used.")]
        [SerializeField] private int treeCount = 4;
        [SerializeField] private int fruitsPerTree = 4;
        [SerializeField] private bool randomizeOrder = true;
        [Tooltip("0 = fresh random seed every round (local default). Non-zero = deterministic order replayed from this seed.")]
        [SerializeField] private int orderSeed = 0;

        private int[] treeOrder = new int[0];
        // Parallel to treeOrder: the specific FruitTree instance that owns each step. A duplicate treeIndex in the
        // scene never yields two instances for one step (the second tree is skipped with an error).
        private FruitTree[] treeSequence = new FruitTree[0];
        private int currentSeed;

        public int TreeCount => treeOrder != null ? treeOrder.Length : 0;
        public int FruitsPerTree => Mathf.Clamp(fruitsPerTree, 1, MaxFruitsPerTree);
        public bool IsPlanReady => treeOrder != null && treeOrder.Length > 0;
        /// <summary>Seed that produced the current order; 0 when the order came from an explicit array or no plan exists.</summary>
        public int CurrentSeed => currentSeed;

        /// <summary>Raised whenever a new order is generated or applied.</summary>
        public event Action OrderChanged;

        private void Awake()
        {
            Instance = this;
            RebuildOrder(PickLocalSeed(), randomizeOrder, false, true, "awake");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnValidate()
        {
            treeCount = Mathf.Max(1, treeCount);
            fruitsPerTree = Mathf.Clamp(fruitsPerTree, 1, MaxFruitsPerTree);
        }

        private int PickLocalSeed()
        {
            return orderSeed != 0 ? orderSeed : GenerateSeed();
        }

        // Seed 0 is reserved for "no seed" (explicit array order), so generated seeds start at 1.
        private static int GenerateSeed()
        {
            return UnityEngine.Random.Range(1, int.MaxValue);
        }

        // Scene lookup order is unspecified, so trees are sorted by index then name before dedupe/shuffle.
        private static List<FruitTree> CollectTrees()
        {
            FruitTree[] trees = UnityEngine.Object.FindObjectsOfType<FruitTree>(true);
            List<FruitTree> list = new List<FruitTree>(trees != null ? trees.Length : 0);
            if (trees != null)
            {
                for (int i = 0; i < trees.Length; i++)
                {
                    if (trees[i] != null) list.Add(trees[i]);
                }
            }

            list.Sort((a, b) =>
            {
                int byIndex = a.TreeIndex.CompareTo(b.TreeIndex);
                return byIndex != 0 ? byIndex : string.CompareOrdinal(a.name, b.name);
            });
            return list;
        }

        private void RebuildOrder(int seed, bool shuffle, bool resetProgress, bool refreshVisuals, string source)
        {
            List<FruitTree> trees = CollectTrees();
            List<int> indices = new List<int>(trees.Count);
            Dictionary<int, FruitTree> treeByIndex = new Dictionary<int, FruitTree>(trees.Count);

            for (int i = 0; i < trees.Count; i++)
            {
                FruitTree tree = trees[i];
                int index = tree.TreeIndex;
                if (index <= 0) continue;
                if (treeByIndex.ContainsKey(index))
                {
                    Debug.LogError($"[FruitTaskManager] Duplicate FruitTree index {index} on '{tree.name}'. Only '{treeByIndex[index].name}' can satisfy that step.", tree);
                    continue;
                }
                treeByIndex.Add(index, tree);
                indices.Add(index);
            }

            if (indices.Count == 0)
            {
                treeOrder = new int[0];
                treeSequence = new FruitTree[0];
                currentSeed = 0;
                Debug.LogError("[FruitTaskManager] No FruitTree with treeIndex > 0 found in the scene; fruit plan unavailable.");
                // V07 F8: mirror the normal path so a reroll on a zero-tree scene still clears stale player progress/visuals.
                if (resetProgress) ResetAllPlayerProgress();
                if (refreshVisuals) RefreshAllTreeVisuals();
                OrderChanged?.Invoke();
                return;
            }

            int configuredCount = Mathf.Max(1, treeCount);
            if (indices.Count != configuredCount)
            {
                Debug.LogWarning($"[FruitTaskManager] Found {indices.Count} FruitTree(s) in the scene but treeCount is {configuredCount}. Using the {indices.Count} tree(s) present.");
            }

            int[] order = indices.ToArray();
            if (shuffle)
            {
                System.Random rng = new System.Random(seed);
                for (int i = order.Length - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    int temp = order[i];
                    order[i] = order[j];
                    order[j] = temp;
                }
            }

            FruitTree[] sequence = new FruitTree[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                FruitTree tree;
                sequence[i] = treeByIndex.TryGetValue(order[i], out tree) ? tree : null;
            }

            currentSeed = seed;
            treeOrder = order;
            treeSequence = sequence;

            if (resetProgress) ResetAllPlayerProgress();
            if (refreshVisuals) RefreshAllTreeVisuals();

            OrderChanged?.Invoke();
            Debug.Log($"[FruitTaskManager] Tree order ({source}, seed {currentSeed}): {string.Join(" -> ", treeOrder)}");
        }

        private void ResetAllPlayerProgress()
        {
            PlayerState[] players = UnityEngine.Object.FindObjectsOfType<PlayerState>(true);
            for (int i = 0; i < players.Length; i++)
            {
                PlayerState player = players[i];
                if (player == null || player.FruitProgress == null) continue;
                player.FruitProgress.ResetProgress();
            }
        }

        // Shared tree visuals restart from the full fruit set after any order change; the local viewer's next
        // prompt / pick re-syncs them against the new order.
        private void RefreshAllTreeVisuals()
        {
            FruitTree[] trees = UnityEngine.Object.FindObjectsOfType<FruitTree>(true);
            for (int i = 0; i < trees.Length; i++)
            {
                if (trees[i] != null) trees[i].ShowAllFruits();
            }
        }

        /// <summary>Returns the tree index required at the given step, or 0 if the step is out of range.</summary>
        public int GetTreeIndexAtStep(int step)
        {
            if (treeOrder == null || step < 0 || step >= treeOrder.Length) return 0;
            return treeOrder[step];
        }

        /// <summary>Returns the step index for the given tree index in the current order, or -1 if not present.</summary>
        public int GetStepForTree(int treeIndex)
        {
            if (treeOrder == null) return -1;
            for (int i = 0; i < treeOrder.Length; i++)
            {
                if (treeOrder[i] == treeIndex) return i;
            }
            return -1;
        }

        /// <summary>
        /// True only for the specific FruitTree instance that owns the given step. A duplicate treeIndex in the
        /// scene is skipped from the plan, and its instance fails this check, so two trees can never both satisfy
        /// the same step.
        /// </summary>
        public bool IsExpectedTree(int step, FruitTree tree)
        {
            if (tree == null || treeSequence == null) return false;
            if (step < 0 || step >= treeSequence.Length) return false;
            return ReferenceEquals(treeSequence[step], tree);
        }

        /// <summary>
        /// Generates a new visit order for a local round reset. Self-contained: rebuilds the order (from orderSeed
        /// when non-zero, otherwise a fresh random seed exposed via CurrentSeed), resets every player's fruit
        /// progress so no step points into the previous permutation, and restores every tree's visuals.
        /// </summary>
        public void RerollOrder()
        {
            RebuildOrder(PickLocalSeed(), randomizeOrder, true, true, "reroll");
        }

        /// <summary>
        /// Multiplayer hook: rebuilds the shared order deterministically from a host-authoritative seed.
        /// Call on round start after players have been reset. All peers must agree on randomizeOrder and on the
        /// FruitTree index set. Does not reset progress; restores full fruit visuals for the new order.
        /// </summary>
        public void ApplyNetworkOrder(int seed)
        {
            RebuildOrder(seed, randomizeOrder, false, true, "network seed");
        }

        /// <summary>
        /// Multiplayer hook: applies an explicit host-authoritative order (array of tree indices). Rejected with an
        /// error, leaving the current order untouched, when the array is null/empty, contains a non-positive or
        /// duplicate index, names an index with no unique FruitTree in the scene, or does not list every scene tree
        /// exactly once. CurrentSeed becomes 0 because the order is not seed-derived.
        /// </summary>
        public void ApplyNetworkOrder(int[] order)
        {
            if (order == null || order.Length == 0)
            {
                Debug.LogError("[FruitTaskManager] ApplyNetworkOrder rejected: order is null or empty.");
                return;
            }

            List<FruitTree> trees = CollectTrees();
            Dictionary<int, FruitTree> treeByIndex = new Dictionary<int, FruitTree>(trees.Count);
            for (int i = 0; i < trees.Count; i++)
            {
                int index = trees[i].TreeIndex;
                if (index > 0 && !treeByIndex.ContainsKey(index)) treeByIndex.Add(index, trees[i]);
            }

            HashSet<int> seen = new HashSet<int>();
            FruitTree[] sequence = new FruitTree[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                int index = order[i];
                if (index <= 0 || !seen.Add(index))
                {
                    Debug.LogError($"[FruitTaskManager] ApplyNetworkOrder rejected: index {index} at position {i} is non-positive or duplicated.");
                    return;
                }
                FruitTree tree;
                if (!treeByIndex.TryGetValue(index, out tree))
                {
                    Debug.LogError($"[FruitTaskManager] ApplyNetworkOrder rejected: no unique FruitTree with index {index} in the scene.");
                    return;
                }
                sequence[i] = tree;
            }

            if (order.Length != treeByIndex.Count)
            {
                Debug.LogError($"[FruitTaskManager] ApplyNetworkOrder rejected: order has {order.Length} entries but the scene has {treeByIndex.Count} unique trees.");
                return;
            }

            currentSeed = 0;
            treeOrder = (int[])order.Clone();
            treeSequence = sequence;
            RefreshAllTreeVisuals();
            OrderChanged?.Invoke();
            Debug.Log($"[FruitTaskManager] Tree order (network array): {string.Join(" -> ", treeOrder)}");
        }
    }
}
