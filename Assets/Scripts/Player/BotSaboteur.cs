using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Sabotage behaviour for a Cursed bot: walks to an uncontaminated station, holds the same
    /// contaminating beat a player performs, then calls TaskStation.Contaminate(state). When no
    /// station is left it hunts the nearest Healthy player and applies proximity infection through
    /// ProximityInfection.TrySabotageInfect. Healthy and Infected bots never enter here.
    /// </summary>
    public sealed class BotSaboteur
    {
        private const float ContaminateHoldSeconds = 1.6f;
        private const float JobPauseMin = 3f;
        private const float JobPauseMax = 7f;
        private const float HuntRange = 2.4f;
        private const float HuntSeekRange = 9f;
        private const float HuntRisk = 35f;
        private const float HuntCooldownSeconds = 6f;
        private const float HuntRepathSeconds = 0.75f;
        private const float HuntRetrySeconds = 1.5f;
        private const float BlacklistSeconds = 9f;

        // Vent travel: a Cursed bot ducks through the room vents when the duct route is clearly
        // shorter than walking the corridor. ExitPoint sits 1 m inside the room on the vent wall.
        private const float VentMinDirectDistance = 10f;
        private const float VentMinSavings = 6f;
        private const float VentSourceRange = 10f;
        private const float VentHopCost = 2.5f;
        private const float VentEnterSeconds = 0.85f;
        private const float VentEmergeSeconds = 0.55f;

        private readonly PlayerState state;
        private readonly BotController controller;
        private readonly Dictionary<TaskStation, float> blacklistUntil = new Dictionary<TaskStation, float>(8);

        private TaskStation[] stations;
        private TaskStation target;
        private Vector3 usePoint;
        private Vector3 lookPoint;
        private Vector3 huntGoal;
        private float workTimer;
        private float cooldown;
        private float huntCooldown;
        private float huntRepath;
        private float huntRetryTimer;
        private float idleCheckTimer;

        private VentNode ventFrom;
        private VentNode ventTo;
        private int ventStage; // 0 none, 1 walking to source vent, 2 inside, 3 emerging
        private float ventTimer;
        private bool ventForHunt;

        public BotSaboteur(PlayerState playerState, BotController botController)
        {
            state = playerState;
            controller = botController;
        }

        public bool IsBusy => target != null || cooldown > 0f || huntCooldown > 0f;

        public void Reset()
        {
            target = null;
            workTimer = 0f;
            cooldown = 0f;
            huntCooldown = 0f;
            huntRepath = 0f;
            huntRetryTimer = 0f;
            idleCheckTimer = 0f;
            ventFrom = null;
            ventTo = null;
            ventStage = 0;
            ventTimer = 0f;
            ventForHunt = false;
            blacklistUntil.Clear();
            if (controller != null)
            {
                controller.SetVenting(false);
                controller.SetWorking(false);
                controller.ClearFace();
            }
        }

        public void NotifyRevived()
        {
            Reset();
        }

        /// <summary>Drops any in-flight vent trip without touching the job target (called on role loss).</summary>
        public void CancelVent()
        {
            if (ventStage == 0 && ventFrom == null && ventTo == null) return;
            ventStage = 0;
            ventFrom = null;
            ventTo = null;
            ventForHunt = false;
            ventTimer = 0f;
            if (controller != null) controller.SetVenting(false);
        }

        /// <summary>Returns true while the saboteur owns the body (walking, working, or pausing).</summary>
        public bool Tick(float dt, IReadOnlyList<PlayerState> players)
        {
            if (state == null || controller == null || !state.IsImposter) return false;

            if (huntCooldown > 0f) huntCooldown = Mathf.Max(0f, huntCooldown - dt);
            if (huntRepath > 0f) huntRepath = Mathf.Max(0f, huntRepath - dt);
            if (huntRetryTimer > 0f) huntRetryTimer = Mathf.Max(0f, huntRetryTimer - dt);

            if (ventStage != 0)
            {
                TickVent(dt);
                return true;
            }

            if (target != null)
            {
                TickWork(dt);
                return true;
            }

            if (cooldown > 0f)
            {
                cooldown = Mathf.Max(0f, cooldown - dt);
                // Between sabotage jobs a nearby Healthy player is fair game; otherwise let the caller wander.
                if (TickHunt(dt, players, false)) return true;
                controller.SetWorking(false);
                if (controller.HasGoal) controller.CancelGoal();
                return false;
            }

            if (idleCheckTimer > 0f)
            {
                idleCheckTimer = Mathf.Max(0f, idleCheckTimer - dt);
                return false;
            }

            if (TryChooseStation())
            {
                TickWork(dt);
                return true;
            }

            if (TickHunt(dt, players, true)) return true;

            idleCheckTimer = 0.5f;
            return false;
        }

        private void TickWork(float dt)
        {
            if (target == null) return;
            if (!target.CanContaminate(state))
            {
                Debug.Log($"[Bot] {state.DisplayName} dropped sabotage '{target.StationId}' (no longer available).");
                FinishJob(0.3f);
                return;
            }

            if (controller.GoalFailed)
            {
                blacklistUntil[target] = Time.time + BlacklistSeconds;
                Debug.Log($"[Bot] {state.DisplayName} could not reach {target.StationId} for sabotage (stuck at {controller.Position}); dropping job.");
                FinishJob(0.4f);
                return;
            }

            if (!controller.HasGoal && !controller.Arrived)
            {
                if (!controller.GoTo(usePoint))
                {
                    blacklistUntil[target] = Time.time + BlacklistSeconds;
                    Debug.Log($"[Bot] {state.DisplayName} cannot path to {target.StationId} for sabotage.");
                    FinishJob(0.4f);
                }
                return;
            }

            if (controller.Arrived)
            {
                controller.Face(lookPoint);
                controller.SetWorking(true);
                workTimer -= dt;
                if (workTimer <= 0f) CompleteContamination();
            }
        }

        private void CompleteContamination()
        {
            TaskStation station = target;
            if (station != null && station.CanContaminate(state))
            {
                station.Contaminate(state);
                Debug.Log($"[Bot] {state.DisplayName} contaminated {station.StationId}.");
            }
            FinishJob(Random.Range(JobPauseMin, JobPauseMax));
        }

        private void FinishJob(float pause)
        {
            target = null;
            workTimer = 0f;
            cooldown = Mathf.Max(0f, pause);
            idleCheckTimer = 0f;
            controller.SetWorking(false);
            controller.ClearFace();
            controller.CancelGoal();
        }

        private bool TryChooseStation()
        {
            CacheStations();
            if (stations == null || stations.Length == 0) return false;
            float now = Time.time;
            Vector3 position = controller.Position;
            TaskStation best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < stations.Length; i++)
            {
                TaskStation station = stations[i];
                if (station == null || !station.CanContaminate(state)) continue;
                if (blacklistUntil.TryGetValue(station, out float until) && now < until) continue;
                float distance = FlatManhattan(station.transform.position, position) + Random.Range(0f, 2.5f);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = station;
                }
            }
            if (best == null) return false;

            target = best;
            usePoint = InfectedMapLayout.UsePointFor(best, out lookPoint);
            workTimer = ContaminateHoldSeconds + 0.1f * Mathf.Abs(state.PlayerId % 3);
            if (TryBeginVentTrip(usePoint, false)) return true;
            if (!controller.GoTo(usePoint))
            {
                blacklistUntil[best] = now + BlacklistSeconds;
                Debug.Log($"[Bot] {state.DisplayName} cannot path to {best.StationId} for sabotage (use spot {usePoint}).");
                FinishJob(0.4f);
                return true;
            }
            return true;
        }

        private bool TickHunt(float dt, IReadOnlyList<PlayerState> players, bool allowFar)
        {
            if (players == null || huntCooldown > 0f || huntRetryTimer > 0f) return false;
            PlayerState prey = null;
            float bestSqr = float.MaxValue;
            Vector3 origin = controller.Position;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState candidate = players[i];
                if (candidate == null || ReferenceEquals(candidate, state) || !candidate.IsAlive) continue;
                if (candidate.Role != PlayerRole.Healthy) continue;
                Vector3 delta = candidate.transform.position - origin;
                float sqr = delta.x * delta.x + delta.z * delta.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    prey = candidate;
                }
            }
            if (prey == null) return false;
            if (!allowFar && bestSqr > HuntSeekRange * HuntSeekRange) return false;

            Vector3 preyPos = prey.transform.position;
            Vector3 chest = preyPos + Vector3.up * 1.2f;
            Vector3 eye = origin + Vector3.up * 1.5f;
            if (bestSqr <= HuntRange * HuntRange && Mathf.Abs(chest.y - eye.y) <= 1.6f
                && !Physics.Linecast(eye, chest, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                controller.Face(chest);
                controller.SetWorking(true);
                if (ProximityInfection.TrySabotageInfect(state, prey, HuntRisk))
                {
                    huntCooldown = HuntCooldownSeconds;
                    Debug.Log($"[Bot] {state.DisplayName} infected {prey.DisplayName} through proximity.");
                }
                return true;
            }

            if (controller.GoalFailed)
            {
                controller.CancelGoal();
                huntRetryTimer = HuntRetrySeconds;
                controller.SetWorking(false);
                return false;
            }

            if (huntRepath <= 0f || !controller.HasGoal
                || (huntGoal - preyPos).sqrMagnitude > (1.2f * 1.2f))
            {
                huntRepath = HuntRepathSeconds;
                huntGoal = preyPos;
                controller.SetWorking(false);
                if (TryBeginVentTrip(preyPos, true)) return true;
                if (!controller.GoTo(preyPos))
                {
                    huntRetryTimer = HuntRetrySeconds;
                    return false;
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ vent travel

        private void TickVent(float dt)
        {
            if (ventFrom == null || ventTo == null)
            {
                AbortVent();
                return;
            }

            switch (ventStage)
            {
                case 1:
                    if (controller.GoalFailed)
                    {
                        AbortVent();
                        return;
                    }
                    if (!controller.HasGoal && !controller.Arrived)
                    {
                        if (!controller.GoTo(ventFrom.ExitPoint.position)) AbortVent();
                        return;
                    }
                    if (!controller.Arrived) return;

                    // At the grate: hide the rig and hold inside for the enter beat.
                    controller.Face(ventFrom.transform.position);
                    ventStage = 2;
                    ventTimer = VentEnterSeconds;
                    controller.SetVenting(true);
                    Debug.Log($"[Bot] {state.DisplayName} entered {ventFrom.VentId} (heading to {ventTo.VentId}).");
                    break;

                case 2:
                    ventTimer -= dt;
                    if (ventTimer > 0f) return;
                    controller.TeleportTo(ventTo.ExitPoint.position);
                    ventStage = 3;
                    ventTimer = VentEmergeSeconds;
                    break;

                case 3:
                    ventTimer -= dt;
                    if (ventTimer > 0f) return;
                    VentNode from = ventFrom;
                    VentNode to = ventTo;
                    bool forHunt = ventForHunt;
                    ventStage = 0;
                    ventFrom = null;
                    ventTo = null;
                    ventForHunt = false;
                    controller.SetVenting(false);
                    Debug.Log($"[Bot] {state.DisplayName} used vent {from.VentId} -> {to.VentId}.");
                    if (!forHunt && target != null) controller.Face(usePoint);
                    break;
            }
        }

        /// <summary>Drops the vent trip and resumes the pending job from where the bot stands.</summary>
        private void AbortVent()
        {
            ventStage = 0;
            ventFrom = null;
            ventTo = null;
            ventForHunt = false;
            controller.SetVenting(false);
            if (target == null) return;
            if (!controller.GoTo(usePoint))
            {
                blacklistUntil[target] = Time.time + BlacklistSeconds;
                Debug.Log($"[Bot] {state.DisplayName} cannot path to {target.StationId} after vent abort.");
                FinishJob(0.4f);
            }
        }

        /// <summary>
        /// Starts a vent trip when the nearest registered grate plus the destination grate beats the
        /// direct walk by VentMinSavings. Returns false (no state touched) when walking is fine.
        /// </summary>
        private bool TryBeginVentTrip(Vector3 destination, bool forHunt)
        {
            VentNetwork network = VentNetwork.Instance;
            if (network == null) return false;
            IReadOnlyList<VentNode> nodes = network.Nodes;
            if (nodes == null || nodes.Count < 2) return false;

            Vector3 origin = controller.Position;
            float direct = FlatManhattan(origin, destination);
            if (direct < VentMinDirectDistance) return false;

            VentNode source = null;
            float sourceDistance = float.MaxValue;
            for (int i = 0; i < nodes.Count; i++)
            {
                VentNode node = nodes[i];
                if (node == null || !node.IsRegistered || !node.HasExitPoint) continue;
                float distance = FlatManhattan(origin, node.ExitPoint.position);
                if (distance < sourceDistance)
                {
                    sourceDistance = distance;
                    source = node;
                }
            }
            if (source == null || sourceDistance > VentSourceRange) return false;

            Dictionary<VentNode, int> fallbackDepth = null;
            VentNode bestDestination = null;
            float bestCost = direct - VentMinSavings;
            for (int i = 0; i < nodes.Count; i++)
            {
                VentNode candidate = nodes[i];
                if (candidate == null || ReferenceEquals(candidate, source) || !candidate.IsRegistered || !candidate.HasExitPoint) continue;
                int hops = VentHops(source, candidate, network);
                if (hops <= 0)
                {
                    // Non-ring graphs: build the depth map once for all candidates instead of per candidate.
                    if (fallbackDepth == null) fallbackDepth = BuildFallbackDepths(source, nodes);
                    fallbackDepth.TryGetValue(candidate, out hops);
                }
                if (hops <= 0) continue;
                float cost = sourceDistance
                    + FlatManhattan(candidate.ExitPoint.position, destination)
                    + hops * VentHopCost;
                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestDestination = candidate;
                }
            }
            if (bestDestination == null) return false;
            if (!controller.GoTo(source.ExitPoint.position)) return false;

            ventFrom = source;
            ventTo = bestDestination;
            ventStage = 1;
            ventTimer = 0f;
            ventForHunt = forHunt;
            return true;
        }

        private static int VentHops(VentNode from, VentNode to, VentNetwork network)
        {
            IReadOnlyList<VentNode> ring = network != null ? network.RingOrder : null;
            if (ring != null && ring.Count > 1)
            {
                int a = -1;
                int b = -1;
                for (int i = 0; i < ring.Count; i++)
                {
                    if (ReferenceEquals(ring[i], from)) a = i;
                    if (ReferenceEquals(ring[i], to)) b = i;
                }
                if (a >= 0 && b >= 0)
                {
                    int best = RingDistance(a, b, ring.Count);
                    // The optional chord shortcuts one hop between its two endpoints.
                    int ca = RingIndexOf(ring, network.GetChordNeighbor(ring[a]));
                    if (ca >= 0) best = Mathf.Min(best, 1 + RingDistance(ca, b, ring.Count));
                    int cb = RingIndexOf(ring, network.GetChordNeighbor(ring[b]));
                    if (cb >= 0) best = Mathf.Min(best, 1 + RingDistance(a, cb, ring.Count));
                    if (ReferenceEquals(network.GetChordNeighbor(from), to)) best = 1;
                    return best;
                }
            }
            return -1;
        }

        private static int RingDistance(int a, int b, int count)
        {
            int diff = Mathf.Abs(a - b);
            return Mathf.Min(diff, count - diff);
        }

        private static int RingIndexOf(IReadOnlyList<VentNode> ring, VentNode node)
        {
            if (ring == null || node == null) return -1;
            for (int i = 0; i < ring.Count; i++)
            {
                if (ReferenceEquals(ring[i], node)) return i;
            }
            return -1;
        }

        // Fallback for non-ring graphs: one bounded breadth-first pass over the connection lists.
        private static Dictionary<VentNode, int> BuildFallbackDepths(VentNode from, IReadOnlyList<VentNode> nodes)
        {
            Dictionary<VentNode, int> depth = new Dictionary<VentNode, int>(nodes != null ? nodes.Count : 8);
            if (from == null) return depth;
            Queue<VentNode> frontier = new Queue<VentNode>(8);
            frontier.Enqueue(from);
            depth[from] = 0;
            while (frontier.Count > 0)
            {
                VentNode node = frontier.Dequeue();
                int current = depth[node];
                IReadOnlyList<VentNode> links = node.Connections;
                if (links == null) continue;
                for (int i = 0; i < links.Count; i++)
                {
                    VentNode next = links[i];
                    if (next == null || depth.ContainsKey(next)) continue;
                    depth[next] = current + 1;
                    frontier.Enqueue(next);
                }
            }
            return depth;
        }

        private void CacheStations()
        {
            if (stations != null) return;
            stations = Object.FindObjectsOfType<TaskStation>(true);
        }

        private static float FlatManhattan(Vector3 a, Vector3 b)
        {
            return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.z - b.z);
        }
    }
}
