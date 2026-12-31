using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Lightweight portal-graph navigator for a bot body. No NavMesh, no physics, no per-frame allocations:
    /// a route is planned once per goal (room portal -> corridor portals -> room portal -> goal) and then
    /// followed with eased speed, rotation, separation from other living players, wall/footprint validation
    /// and a stuck watchdog. Bots have no colliders; positions are written directly and clamped to the map.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BotNavigator : MonoBehaviour
    {
        private const float WaypointReachRadius = 0.24f;
        private const float MinGoalReachRadius = 0.10f;
        private const float MaxGoalReachRadius = 0.30f;
        private const float Acceleration = 4.5f;
        private const float Deceleration = 6.5f;
        private const float FinalApproachFactor = 2.2f;
        private const float MinFinalSpeed = 0.55f;
        // Polish pass: wider personal-space ring and a firmer push so bots fan out in rooms and corridors
        // instead of stacking shoulder to shoulder. Final-leg approach still suppresses the push inside
        // the ring so reserved stations stay reachable.
        private const float SeparationRadius = 1.15f;
        private const float SeparationStrength = 1.05f;
        private const float StuckSpeedThreshold = 0.15f;
        private const float StuckIntermediateLimit = 1.0f;
        private const float StuckFinalLimit = 2.0f;
        private const float BlockerInflation = 0.08f;
        private const float DuplicatePointSqr = 0.03f;

        private readonly List<Vector3> path = new List<Vector3>(8);
        private readonly List<Bounds> blockers = new List<Bounds>(24);

        private PlayerState self;
        private GameManager gameManager;
        private float baseSpeed = 1.6f;
        private float turnSpeed = 300f;
        private float goalReachRadius = 0.14f;
        private int pathIndex;
        private float currentSpeed;
        private float stuckTimer;
        private bool blockersCached;
        private bool hasFacingOverride;
        private Vector3 facingOverride;

        public bool HasGoal { get; private set; }
        public bool Arrived { get; private set; }

        /// <summary>
        /// True after the final leg watchdog gave up on an unreachable goal and cleared it. Owners must
        /// drop or blacklist their target; never treat a failed approach as an arrival.
        /// </summary>
        public bool GoalFailed { get; private set; }

        public Vector3 Goal { get; private set; }
        public float CurrentSpeed => currentSpeed;

        public float RemainingDistance
        {
            get
            {
                if (!HasGoal || path.Count == 0) return 0f;
                int index = Mathf.Clamp(pathIndex, 0, path.Count - 1);
                Vector3 position = transform.position;
                float total = FlatDistance(position, path[index]);
                for (int i = index + 1; i < path.Count; i++) total += FlatDistance(path[i - 1], path[i]);
                return total;
            }
        }

        public void Bind(PlayerState player, float speed, float turnDegrees, float arriveRadius = 0.14f)
        {
            self = player;
            baseSpeed = Mathf.Max(0.4f, speed);
            turnSpeed = Mathf.Max(60f, turnDegrees);
            goalReachRadius = Mathf.Clamp(arriveRadius, MinGoalReachRadius, MaxGoalReachRadius);
        }

        public void SetBaseSpeed(float speed)
        {
            baseSpeed = Mathf.Max(0.4f, speed);
        }

        public void FacePoint(Vector3 worldPoint)
        {
            facingOverride = worldPoint;
            hasFacingOverride = true;
        }

        public void ClearFacing()
        {
            hasFacingOverride = false;
        }

        public void ClearGoal()
        {
            HasGoal = false;
            Arrived = false;
            GoalFailed = false;
            path.Clear();
            pathIndex = 0;
            currentSpeed = 0f;
            stuckTimer = 0f;
        }

        public void SnapTo(Vector3 position)
        {
            transform.position = new Vector3(position.x, InfectedMapLayout.FloorY, position.z);
            ClearGoal();
        }

        /// <summary>Plans a route to the point. Returns false when no walkable route can be formed.</summary>
        public bool SetGoal(Vector3 point)
        {
            EnsureBlockers();
            GoalFailed = false;
            point = InfectedMapLayout.ClampToMap(point);
            Vector3 start = transform.position;
            start.y = InfectedMapLayout.FloorY;

            int startRoom = InfectedMapLayout.RoomFromPoint(start);
            int goalRoom = InfectedMapLayout.RoomFromPoint(point);
            if (startRoom == InfectedMapLayout.OutsideMap || goalRoom == InfectedMapLayout.OutsideMap) return false;

            if (goalRoom == InfectedMapLayout.CorridorRoom)
            {
                point.z = Mathf.Clamp(point.z, -InfectedMapLayout.CorridorLaneHalfWidth, InfectedMapLayout.CorridorLaneHalfWidth);
            }

            path.Clear();
            if (startRoom == goalRoom)
            {
                path.Add(point);
            }
            else if (startRoom == InfectedMapLayout.CorridorRoom)
            {
                if (goalRoom != InfectedMapLayout.CorridorRoom)
                {
                    int toColumn = InfectedMapLayout.RoomColumn(goalRoom);
                    AppendPoint(InfectedMapLayout.CorridorPortal(toColumn));
                    AppendPoint(InfectedMapLayout.RoomPortal(goalRoom));
                }
                AppendPoint(point);
            }
            else
            {
                int fromColumn = InfectedMapLayout.RoomColumn(startRoom);
                AppendPoint(InfectedMapLayout.RoomPortal(startRoom));
                AppendPoint(InfectedMapLayout.CorridorPortal(fromColumn));
                if (goalRoom != InfectedMapLayout.CorridorRoom)
                {
                    int toColumn = InfectedMapLayout.RoomColumn(goalRoom);
                    if (toColumn != fromColumn) AppendPoint(InfectedMapLayout.CorridorPortal(toColumn));
                    AppendPoint(InfectedMapLayout.RoomPortal(goalRoom));
                }
                AppendPoint(point);
            }

            // Drop leading points the bot is already standing on (e.g. re-issued goal after a meeting).
            while (path.Count > 0 && FlatSqr(path[0], start) <= DuplicatePointSqr) path.RemoveAt(0);
            if (path.Count == 0) path.Add(point);

            Goal = point;
            pathIndex = 0;
            HasGoal = true;
            Arrived = false;
            stuckTimer = 0f;
            return true;
        }

        private void AppendPoint(Vector3 point)
        {
            point.y = InfectedMapLayout.FloorY;
            if (path.Count > 0 && FlatSqr(path[path.Count - 1], point) <= DuplicatePointSqr) return;
            path.Add(point);
        }

        public void Tick(float dt)
        {
            if (dt <= 0f) return;
            if (!HasGoal || path.Count == 0)
            {
                currentSpeed = Mathf.MoveTowards(currentSpeed, 0f, Deceleration * dt);
                return;
            }

            Vector3 position = transform.position;
            position.y = InfectedMapLayout.FloorY;

            while (pathIndex < path.Count)
            {
                bool final = pathIndex == path.Count - 1;
                float reach = final ? goalReachRadius : WaypointReachRadius;
                if (FlatSqr(path[pathIndex], position) <= reach * reach)
                {
                    if (final)
                    {
                        Arrived = true;
                        currentSpeed = 0f;
                        stuckTimer = 0f;
                        return;
                    }
                    pathIndex++;
                    continue;
                }
                break;
            }

            if (Arrived)
            {
                currentSpeed = 0f;
                if (hasFacingOverride)
                {
                    Vector3 face = facingOverride - position;
                    face.y = 0f;
                    if (face.sqrMagnitude > 0.0004f) RotateToward(face.normalized, dt);
                }
                return;
            }

            Vector3 target = path[pathIndex];
            Vector3 flat = new Vector3(target.x - position.x, 0f, target.z - position.z);
            float dist = flat.magnitude;
            if (dist < 0.0001f)
            {
                currentSpeed = 0f;
                return;
            }
            Vector3 dir = flat / dist;
            bool finalLeg = pathIndex == path.Count - 1;

            float targetSpeed = baseSpeed;
            if (finalLeg)
            {
                targetSpeed = Mathf.Min(baseSpeed, Mathf.Max(MinFinalSpeed, dist * FinalApproachFactor));
            }
            float rate = currentSpeed < targetSpeed ? Acceleration : Deceleration;
            currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, rate * dt);

            float step = currentSpeed * dt;
            if (finalLeg && step >= dist) step = dist;

            Vector3 push = ComputeSeparation(position);
            // Inside the last metre of a final approach the goal is already reserved and stepping onto
            // another bot's separation ring would cancel progress until the stuck watchdog fired.
            if (finalLeg && dist < SeparationRadius) push = Vector3.zero;
            Vector3 next = position + dir * step + push * dt;
            next.y = InfectedMapLayout.FloorY;

            if (IsBlocked(next))
            {
                next = position + dir * step;
                next.y = InfectedMapLayout.FloorY;
                if (IsBlocked(next))
                {
                    // Axis-separated slide along the obstacle edge so corners, station footprints and
                    // separation pushes off the corridor lane do not deadlock the direct step.
                    Vector3 slideX = new Vector3(position.x + dir.x * step, InfectedMapLayout.FloorY, position.z);
                    Vector3 slideZ = new Vector3(position.x, InfectedMapLayout.FloorY, position.z + dir.z * step);
                    bool xFree = Mathf.Abs(dir.x) > 0.0001f && !IsBlocked(slideX);
                    bool zFree = Mathf.Abs(dir.z) > 0.0001f && !IsBlocked(slideZ);
                    if (xFree && zFree) next = Mathf.Abs(dir.x) >= Mathf.Abs(dir.z) ? slideX : slideZ;
                    else if (xFree) next = slideX;
                    else if (zFree) next = slideZ;
                    else next = position;
                }
            }

            float movedSqr = FlatSqr(next, position);
            transform.position = next;

            if (currentSpeed > StuckSpeedThreshold)
            {
                float expected = step * 0.3f;
                if (movedSqr <= expected * expected)
                {
                    stuckTimer += dt;
                    float limit = finalLeg ? StuckFinalLimit : StuckIntermediateLimit;
                    if (stuckTimer >= limit)
                    {
                        stuckTimer = 0f;
                        Debug.Log($"[BotNav] {(self != null ? self.DisplayName : name)} stuck at {transform.position} heading to {(finalLeg ? "goal " + path[pathIndex] : "waypoint " + path[pathIndex])} (blocked={IsBlocked(position + dir * step)}).");
                        if (finalLeg)
                        {
                            // Never fake an arrival at a blocked spot: work must only happen at the station.
                            currentSpeed = 0f;
                            Arrived = false;
                            GoalFailed = true;
                            HasGoal = false;
                            path.Clear();
                            pathIndex = 0;
                            return;
                        }
                        else
                        {
                            pathIndex++;
                        }
                    }
                }
                else
                {
                    stuckTimer = 0f;
                }
            }

            if (!Arrived) RotateToward(dir, dt);
        }

        private void RotateToward(Vector3 dir, float dt)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            Quaternion facing = Quaternion.LookRotation(dir.normalized, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, facing, turnSpeed * dt);
        }

        private Vector3 ComputeSeparation(Vector3 position)
        {
            if (gameManager == null) gameManager = GameManager.Instance;
            if (gameManager == null) return Vector3.zero;

            // Narrow no-push band: only inside the actual door throat (walls sit at |z| = 2) so bots
            // still spread out on the approaches and no longer queue on top of each other.
            float az = Mathf.Abs(position.z);
            if (az > 1.72f && az < 2.28f) return Vector3.zero;

            IReadOnlyList<PlayerState> players = gameManager.Players;
            Vector3 push = Vector3.zero;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState other = players[i];
                if (other == null || ReferenceEquals(other, self) || !other.IsAlive) continue;
                Vector3 delta = position - other.transform.position;
                delta.y = 0f;
                float sqr = delta.sqrMagnitude;
                if (sqr >= SeparationRadius * SeparationRadius || sqr < 0.0001f) continue;
                float d = Mathf.Sqrt(sqr);
                push += delta / d * ((1f - d / SeparationRadius) * SeparationStrength);
            }

            float mag = push.magnitude;
            if (mag > SeparationStrength) push = push / mag * SeparationStrength;
            return push;
        }

        private bool IsBlocked(Vector3 point)
        {
            if (!InfectedMapLayout.IsWalkable(point, InfectedMapLayout.BotRadius)) return true;
            for (int i = 0; i < blockers.Count; i++)
            {
                Bounds b = blockers[i];
                if (point.x > b.min.x && point.x < b.max.x && point.z > b.min.z && point.z < b.max.z) return true;
            }
            return false;
        }

        private void EnsureBlockers()
        {
            if (blockersCached) return;
            blockersCached = true;
            blockers.Clear();

            TaskStation[] stations = FindObjectsOfType<TaskStation>(true);
            for (int i = 0; i < stations.Length; i++)
            {
                TaskStation station = stations[i];
                if (station == null) continue;
                Collider col = station.GetComponent<Collider>();
                if (col == null) continue;
                blockers.Add(Inflate(col.bounds));
            }

            ItemPickup[] pickups = FindObjectsOfType<ItemPickup>(true);
            for (int i = 0; i < pickups.Length; i++)
            {
                ItemPickup pickup = pickups[i];
                if (pickup == null) continue;
                Collider col = pickup.GetComponent<Collider>();
                if (col == null) continue;
                blockers.Add(Inflate(col.bounds));
            }
        }

        private static Bounds Inflate(Bounds bounds)
        {
            float margin = InfectedMapLayout.BotRadius + BlockerInflation;
            bounds.Expand(new Vector3(margin * 2f, 0f, margin * 2f));
            return bounds;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float FlatSqr(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
