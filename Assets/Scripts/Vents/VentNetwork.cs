using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Registry for the vent graph. Ensures every connection is two-way at runtime and
    /// exposes the nodes for editor tools, debugging, or future networked validation.
    /// </summary>
    public class VentNetwork : MonoBehaviour
    {
        public static VentNetwork Instance { get; private set; }

        [SerializeField] private List<VentNode> nodes = new List<VentNode>();
        [SerializeField] private bool enforceBidirectional = true;

        private readonly Dictionary<string, VentNode> lookup = new Dictionary<string, VentNode>();

        // Explicit traversal ring derived from the graph in Rebuild(): the cycle formed by the non-chord edges.
        // A graph that is not one ring with at most one chord leaves these empty and callers fall back to adjacency order.
        private readonly List<VentNode> ringOrder = new List<VentNode>();
        private readonly Dictionary<VentNode, int> ringIndex = new Dictionary<VentNode, int>();
        private VentNode chordNodeA;
        private VentNode chordNodeB;

        public IReadOnlyList<VentNode> Nodes => nodes;

        /// <summary>Clockwise ring order (ring successor of the last entry is the first). Null when the graph has no single ring.</summary>
        public IReadOnlyList<VentNode> RingOrder => ringOrder.Count > 0 ? ringOrder : null;

        public bool HasRing => ringOrder.Count > 0;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning($"[VentNetwork] Multiple VentNetwork instances detected. '{name}' replaces '{Instance.name}'.", this);
            }
            Instance = this;
            Rebuild();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Rebuild()
        {
            lookup.Clear();
            if (nodes == null) nodes = new List<VentNode>();

            HashSet<VentNode> validNodes = new HashSet<VentNode>();

            // Prune null/destroyed entries, duplicate node references, and duplicate ids (first id wins).
            for (int i = 0; i < nodes.Count; )
            {
                VentNode node = nodes[i];
                if (node == null)
                {
                    nodes.RemoveAt(i);
                    continue;
                }

                if (!validNodes.Add(node))
                {
                    nodes.RemoveAt(i);
                    continue;
                }

                string id = node.VentId;
                VentNode existing;
                if (lookup.TryGetValue(id, out existing) && existing != node)
                {
                    Debug.LogError($"[VentNetwork] Duplicate ventId '{id}' on '{node.name}'; keeping '{existing.name}'.", node);
                    validNodes.Remove(node);
                    nodes.RemoveAt(i);
                    continue;
                }

                lookup[id] = node;
                i++;
            }

            for (int i = 0; i < nodes.Count; i++)
            {
                nodes[i].SetNetworkRegistered(true);
            }

            // Orphan vent components (never registered, or dropped as duplicate ids) stay interactable in the
            // scene. At runtime, strip their edges and block entry so they cannot form a one-way edge back in.
            if (Application.isPlaying)
            {
                VentNode[] sceneNodes = FindObjectsOfType<VentNode>(true);
                for (int i = 0; i < sceneNodes.Length; i++)
                {
                    VentNode stray = sceneNodes[i];
                    if (stray == null || validNodes.Contains(stray)) continue;
                    stray.SetNetworkRegistered(false);
                    stray.ClearConnections();
                    Debug.LogError($"[VentNetwork] Vent '{stray.name}' is not registered in VentNetwork.nodes; entry blocked and links cleared.", stray);
                }
            }

            // Drop connections pointing at null/destroyed, self, nodes outside the registry, or duplicates.
            for (int i = 0; i < nodes.Count; i++)
            {
                nodes[i].PruneConnections(validNodes);
            }

            VentNode.BumpRevision();

            if (enforceBidirectional)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    VentNode node = nodes[i];
                    IReadOnlyList<VentNode> links = node.Connections;
                    if (links == null) continue;
                    for (int j = 0; j < links.Count; j++)
                    {
                        VentNode other = links[j];
                        if (other == null || other == node) continue;
                        if (!validNodes.Contains(other)) continue;

                        bool hasReverse = false;
                        IReadOnlyList<VentNode> reverseLinks = other.Connections;
                        if (reverseLinks != null)
                        {
                            for (int k = 0; k < reverseLinks.Count; k++)
                            {
                                if (ReferenceEquals(reverseLinks[k], node))
                                {
                                    hasReverse = true;
                                    break;
                                }
                            }
                        }
                        if (!hasReverse)
                        {
                            Debug.LogWarning($"[VentNetwork] Repaired one-way vent edge '{node.name}' -> '{other.name}'.", other);
                            other.AddConnection(node);
                        }
                    }
                }
            }

            RebuildRingOrder(validNodes);
        }

        /// <summary>
        /// Derives the traversal ring from the live connections: a single cycle of degree-2 edges, optionally with one
        /// chord joining the only two degree-3 nodes. Arbitrary/legacy graphs fail validation and leave the ring empty.
        /// </summary>
        private void RebuildRingOrder(HashSet<VentNode> validNodes)
        {
            ringOrder.Clear();
            ringIndex.Clear();
            chordNodeA = null;
            chordNodeB = null;

            int nodeCount = nodes.Count;
            if (nodeCount < 3) return;

            int branchCount = 0;
            int firstBranch = -1;
            int secondBranch = -1;
            int startIndex = -1;

            for (int i = 0; i < nodeCount; i++)
            {
                VentNode node = nodes[i];
                int degree = 0;
                IReadOnlyList<VentNode> links = node.Connections;
                if (links != null)
                {
                    for (int j = 0; j < links.Count; j++)
                    {
                        VentNode other = links[j];
                        if (other == null || ReferenceEquals(other, node)) continue;
                        if (validNodes != null && !validNodes.Contains(other)) continue;
                        degree++;
                    }
                }

                if (degree < 2) return; // dead end or isolated node: no ring
                if (degree == 2 && startIndex < 0) startIndex = i;
                if (degree > 2)
                {
                    if (degree > 3) return; // more than one extra edge at a node: not a ring + one chord
                    if (branchCount == 0) firstBranch = i;
                    else if (branchCount == 1) secondBranch = i;
                    branchCount++;
                    if (branchCount > 2) return;
                }
            }

            if (branchCount == 1) return; // single branch node cannot be a ring with one chord
            if (branchCount == 2)
            {
                VentNode a = nodes[firstBranch];
                VentNode b = nodes[secondBranch];
                if (!HasDirectLink(a, b) || !HasDirectLink(b, a)) return;
                chordNodeA = a;
                chordNodeB = b;
            }

            if (startIndex < 0) startIndex = 0;
            VentNode start = nodes[startIndex];
            ringOrder.Add(start);

            VentNode previous = null;
            VentNode current = start;
            while (true)
            {
                VentNode next = FindNextRingNeighbor(current, previous, chordNodeA, chordNodeB);
                if (next == null) { ClearRing(); return; }
                if (ReferenceEquals(next, start)) break;
                if (ringOrder.Contains(next) || ringOrder.Count >= nodeCount) { ClearRing(); return; }
                ringOrder.Add(next);
                previous = current;
                current = next;
            }

            if (ringOrder.Count != nodeCount) { ClearRing(); return; }

            for (int i = 0; i < ringOrder.Count; i++)
            {
                ringIndex[ringOrder[i]] = i;
            }
        }

        private void ClearRing()
        {
            ringOrder.Clear();
            ringIndex.Clear();
            chordNodeA = null;
            chordNodeB = null;
        }

        private static bool HasDirectLink(VentNode from, VentNode to)
        {
            IReadOnlyList<VentNode> links = from.Connections;
            if (links == null) return false;
            for (int i = 0; i < links.Count; i++)
            {
                if (ReferenceEquals(links[i], to)) return true;
            }
            return false;
        }

        private static VentNode FindNextRingNeighbor(VentNode node, VentNode previous, VentNode chordA, VentNode chordB)
        {
            IReadOnlyList<VentNode> links = node.Connections;
            if (links == null) return null;
            for (int i = 0; i < links.Count; i++)
            {
                VentNode other = links[i];
                if (other == null || ReferenceEquals(other, node)) continue;
                if (ReferenceEquals(other, previous)) continue;
                if (IsChordEdge(node, other, chordA, chordB)) continue;
                return other;
            }
            return null;
        }

        private static bool IsChordEdge(VentNode a, VentNode b, VentNode chordA, VentNode chordB)
        {
            if (chordA == null || chordB == null) return false;
            return (ReferenceEquals(a, chordA) && ReferenceEquals(b, chordB))
                || (ReferenceEquals(a, chordB) && ReferenceEquals(b, chordA));
        }

        /// <summary>Ring position of the node, or -1 when no ring is available or the node is not on it.</summary>
        public int GetRingIndex(VentNode node)
        {
            if (node == null || ringOrder.Count == 0) return -1;
            int index;
            return ringIndex.TryGetValue(node, out index) ? index : -1;
        }

        /// <summary>Ring successor of the node (wraps), or null when no ring is available or the node is not on it.</summary>
        public VentNode GetRingNext(VentNode node)
        {
            int index = GetRingIndex(node);
            return index < 0 ? null : ringOrder[(index + 1) % ringOrder.Count];
        }

        /// <summary>Ring predecessor of the node (wraps), or null when no ring is available or the node is not on it.</summary>
        public VentNode GetRingPrev(VentNode node)
        {
            int index = GetRingIndex(node);
            return index < 0 ? null : ringOrder[(index + ringOrder.Count - 1) % ringOrder.Count];
        }

        /// <summary>Chord neighbour when the node is one of the two chord endpoints, otherwise null.</summary>
        public VentNode GetChordNeighbor(VentNode node)
        {
            if (node == null || chordNodeA == null || chordNodeB == null || ringOrder.Count == 0) return null;
            if (ReferenceEquals(node, chordNodeA)) return chordNodeB;
            if (ReferenceEquals(node, chordNodeB)) return chordNodeA;
            return null;
        }

        public VentNode GetNode(string ventId)
        {
            if (string.IsNullOrEmpty(ventId)) return null;
            VentNode node;
            return lookup.TryGetValue(ventId, out node) ? node : null;
        }

        public void SetNodes(List<VentNode> newNodes)
        {
            nodes = newNodes ?? new List<VentNode>();
            Rebuild();
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (nodes == null) return;
            Gizmos.color = new Color(0.9f, 0.3f, 0.8f, 0.45f);

            HashSet<long> drawn = new HashSet<long>();
            for (int i = 0; i < nodes.Count; i++)
            {
                VentNode node = nodes[i];
                if (node == null) continue;

                for (int j = 0; j < node.Connections.Count; j++)
                {
                    VentNode other = node.Connections[j];
                    if (other == null) continue;

                    int a = Mathf.Min(node.GetInstanceID(), other.GetInstanceID());
                    int b = Mathf.Max(node.GetInstanceID(), other.GetInstanceID());
                    long key = ((long)a << 32) | (uint)b;
                    if (!drawn.Add(key)) continue;

                    Gizmos.DrawLine(node.transform.position, other.transform.position);
                }
            }
        }
#endif
    }
}
