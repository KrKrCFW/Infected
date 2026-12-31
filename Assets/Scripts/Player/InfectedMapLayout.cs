using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Runtime copy of the school geometry (InfectedSceneBuilder.World / ZoneHud) used by bot navigation.
    /// Rooms follow the same ring order as the scene builder's bot routes:
    /// 0..3 = north rooms west -> east (Main Hall, Classroom A, Science Lab, Greenhouse),
    /// 4..7 = south rooms east -> west (Maintenance, Dormitory, Computer Room, Cafeteria).
    /// Doorways sit on the corridor wall (z = ±2) at the four room-centre X positions; the water fountain
    /// blocks its footprint and approach (x -7.34..-5.66, z &gt; 0.975) while its stand spot in front
    /// (z ~0.63) and the corridor lane stay walkable.
    /// </summary>
    public static class InfectedMapLayout
    {
        public const float FloorY = 0.05f;
        public const float BotRadius = 0.28f;
        public const float CorridorLaneHalfWidth = 1.0f;
        public const int CorridorRoom = -1;
        public const int OutsideMap = -2;

        private const float OuterMinX = -19.15f;
        private const float OuterMaxX = 24.15f;
        private const float OuterMaxZ = 14.15f;
        private const float CorridorWallZ = 2.0f;
        private const float CorridorWallHalfThickness = 0.10f;
        private const float DoorHalfWidth = 0.90f;
        private const float RoomPortalZNorth = 2.75f;
        private const float RoomPortalZSouth = -2.75f;
        private const float StationStandoff = 0.62f;

        private static readonly float[] DoorXs = { -13.5f, -2f, 8.5f, 19f };
        private static readonly float[] Partitions = { -7.5f, 3.5f, 13.5f };
        private static readonly float[] AnchorZs = { 5.2f, 5.2f, 5.2f, 5.2f, -5.2f, -5.2f, -5.2f, -5.2f };

        // Water fountain footprint (Wall_World.cs BuildWaterFountain: centre -6.5, 1.58; size 1.1 x 0.65).
        // Only the footprint and its approach from the corridor side are blocked: the stand spot in front
        // (z ~0.63) and the corridor lane stay walkable, so bots can reach the station instead of hitting
        // the half-corridor keep-out at z > 0.
        private const float FountainMinX = -7.06f;
        private const float FountainMaxX = -5.94f;
        private const float FountainFrontZ = 1.255f;
        private const float FountainMaxZ = 1.91f;

        public static int RoomColumn(int room)
        {
            return room <= 3 ? room : 7 - room;
        }

        public static bool IsNorthRoom(int room)
        {
            return room >= 0 && room <= 3;
        }

        public static float DoorX(int column)
        {
            int clamped = Mathf.Clamp(column, 0, DoorXs.Length - 1);
            return DoorXs[clamped];
        }

        private static int ColumnFromX(float x)
        {
            if (x < Partitions[0]) return 0;
            if (x < Partitions[1]) return 1;
            if (x < Partitions[2]) return 2;
            return 3;
        }

        /// <summary>Room index 0..7 for a point inside a room, CorridorRoom for the corridor/wall band, OutsideMap beyond the building.</summary>
        public static int RoomFromPoint(Vector3 point)
        {
            if (point.x < OuterMinX || point.x > OuterMaxX || point.z < -OuterMaxZ || point.z > OuterMaxZ) return OutsideMap;
            float az = Mathf.Abs(point.z);
            if (az <= CorridorWallZ + CorridorWallHalfThickness) return CorridorRoom;
            int column = ColumnFromX(point.x);
            return point.z > 0f ? column : 7 - column;
        }

        public static Vector3 Anchor(int room)
        {
            int clamped = Mathf.Clamp(room, 0, AnchorZs.Length - 1);
            return new Vector3(DoorX(RoomColumn(clamped)), FloorY, AnchorZs[clamped]);
        }

        /// <summary>Point just inside a room, clear of the corridor wall band.</summary>
        public static Vector3 RoomPortal(int room)
        {
            int clamped = Mathf.Clamp(room, 0, AnchorZs.Length - 1);
            float z = IsNorthRoom(clamped) ? RoomPortalZNorth : RoomPortalZSouth;
            return new Vector3(DoorX(RoomColumn(clamped)), FloorY, z);
        }

        /// <summary>Point in the corridor directly in front of a room doorway.</summary>
        public static Vector3 CorridorPortal(int column)
        {
            return new Vector3(DoorX(column), FloorY, 0f);
        }

        public static Vector3 ClampToMap(Vector3 point)
        {
            point.x = Mathf.Clamp(point.x, OuterMinX, OuterMaxX);
            point.z = Mathf.Clamp(point.z, -OuterMaxZ, OuterMaxZ);
            point.y = FloorY;
            return point;
        }

        /// <summary>
        /// Walkable test with a bot radius margin: outer walls, partition walls, the corridor wall band
        /// (only passable inside a doorway gap) and the corridor water fountain.
        /// </summary>
        public static bool IsWalkable(Vector3 point, float radius = BotRadius)
        {
            if (point.x < OuterMinX || point.x > OuterMaxX || point.z < -OuterMaxZ || point.z > OuterMaxZ) return false;

            float az = Mathf.Abs(point.z);
            float wallInner = CorridorWallZ - CorridorWallHalfThickness - radius;
            float wallOuter = CorridorWallZ + CorridorWallHalfThickness + radius;

            if (az > wallInner && az < wallOuter)
            {
                float gap = DoorHalfWidth - 0.03f - radius;
                bool inDoorway = false;
                for (int i = 0; i < DoorXs.Length; i++)
                {
                    if (Mathf.Abs(point.x - DoorXs[i]) <= gap) { inDoorway = true; break; }
                }
                if (!inDoorway) return false;
            }

            if (az > CorridorWallZ)
            {
                float partitionMargin = 0.10f + radius;
                for (int i = 0; i < Partitions.Length; i++)
                {
                    if (Mathf.Abs(point.x - Partitions[i]) < partitionMargin) return false;
                }
            }

            if (az <= CorridorWallZ)
            {
                if (point.x > FountainMinX - radius && point.x < FountainMaxX + radius
                    && point.z > FountainFrontZ - radius && point.z < FountainMaxZ + radius)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Standing spot in front of a task station. Stations face the corridor (yaw 180 north rooms, yaw 0
        /// south rooms); FruitTree's interactive side is its local -Z. Derived from the collider bounds so it
        /// stays correct without per-station serialized anchors.
        /// </summary>
        public static Vector3 UsePointFor(TaskStation station, out Vector3 lookPoint)
        {
            Transform t = station.transform;
            Collider col = station.GetComponent<Collider>();
            Vector3 centre = col != null ? col.bounds.center : t.position;
            float extentX = col != null ? col.bounds.extents.x : 0.35f;
            float extentZ = col != null ? col.bounds.extents.z : 0.35f;

            Vector3 front = station is FruitTree ? -t.forward : t.forward;
            front.y = 0f;
            if (front.sqrMagnitude < 0.0001f) front = Vector3.back;
            front.Normalize();

            float halfDepth = Mathf.Abs(front.x) * extentX + Mathf.Abs(front.z) * extentZ;
            Vector3 spot = new Vector3(centre.x, FloorY, centre.z) + front * (halfDepth + StationStandoff);
            lookPoint = new Vector3(centre.x, 1.05f, centre.z);
            return ClampToMap(spot);
        }
    }
}
