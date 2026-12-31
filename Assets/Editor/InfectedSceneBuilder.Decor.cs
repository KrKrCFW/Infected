using UnityEngine;
using UnityEngine.Rendering;

namespace Infected.EditorTools
{
    /// <summary>
    /// Visual polish pass (2026-12-30): door plaques with room names, swung-open door leaves,
    /// zone-accent wayfinding and extra corridor/room dressing. Decorative only: layer 2, no colliders.
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        private static readonly string[] NorthRoomNames = { "MAIN HALL", "CLASSROOM A", "SCIENCE LAB", "GREENHOUSE" };
        private static readonly string[] SouthRoomNames = { "CAFETERIA", "COMPUTER ROOM", "DORMITORY", "MAINTENANCE" };

        private void DressDoorAssembly(Transform parent, string tag, float cx, float z, int d, Material accent)
        {
            bool north = z > 0f;
            float sign = north ? 1f : -1f;
            string roomName = north ? NorthRoomNames[d] : SouthRoomNames[d];

            float wallZ = north ? CorridorNorthZ : CorridorSouthZ;
            float corridorFaceZ = wallZ - sign * (WallThickness * 0.5f);
            float roomFaceZ = wallZ + sign * (WallThickness * 0.5f);

            // Corridor-facing and room-facing name plaques above the doorway.
            DressRoomSign(parent, $"RoomSign_{tag}_Corridor", roomName,
                new Vector3(cx, 2.86f, corridorFaceZ - sign * 0.035f), north ? 0f : 180f, accent);
            DressRoomSign(parent, $"RoomSign_{tag}_Room", roomName,
                new Vector3(cx, 2.86f, roomFaceZ + sign * 0.035f), north ? 180f : 0f, accent);

            // Emissive accent marker on the corridor floor in front of each door.
            DressBox(parent, $"DoorMarker_{tag}", cx, 0.008f, corridorFaceZ - sign * 0.34f, 1.30f, 0.014f, 0.10f, accent);

            // Two wood door leaves swung ~74 degrees into the room from the frame posts.
            float inward = north ? 1f : -1f;
            float openAngle = 74f;
            float leafWidth = 0.82f;
            for (int s = -1; s <= 1; s += 2)
            {
                float hingeX = cx + s * 0.88f;
                float hingeZ = roomFaceZ + inward * 0.06f;
                float yaw = -inward * s * openAngle;
                Transform leaf = DressRoot(parent, $"DoorLeaf_{tag}_{(s < 0 ? "L" : "R")}",
                    new Vector3(hingeX, 0f, hingeZ), yaw);
                float lx = s * (leafWidth * 0.5f);
                DressBox(leaf, "Panel", lx, 1.10f, 0f, leafWidth, 2.18f, 0.05f, matWood);
                DressBox(leaf, "Header", lx, 2.15f, 0f, leafWidth, 0.08f, 0.065f, matMetal);
                DressBox(leaf, "Window", lx, 1.62f, 0f, leafWidth * 0.46f, 0.52f, 0.062f, matNightGlass);
                DressBox(leaf, "KickPlate", lx, 0.16f, 0f, leafWidth, 0.26f, 0.065f, matMetal);
                DressBox(leaf, "Handle", s * (leafWidth * 0.84f), 1.02f, 0f, 0.05f, 0.16f, 0.11f, matMetal);
            }
        }

        private void DressRoomSign(Transform parent, string name, string label, Vector3 localPosition, float yaw, Material accent)
        {
            Transform root = DressRoot(parent, name, localPosition, yaw);
            RoomDoorSign sign = root.gameObject.AddComponent<RoomDoorSign>();
            SetString(sign, "label", label);
            SetColor(sign, "textColor", new Color(0.98f, 0.94f, 0.82f, 1f));
            SetFloat(sign, "maxTextWidth", 1.74f);
            SetFloat(sign, "maxTextHeight", 0.20f);
            SetFloat(sign, "textOffset", 0.045f);

            DressBox(root, "Plaque", 0f, 0f, 0f, 2.08f, 0.38f, 0.05f, matPlaque);
            DressBox(root, "StripTop", 0f, 0.185f, -0.032f, 2.08f, 0.035f, 0.02f, accent);
            DressBox(root, "StripBottom", 0f, -0.185f, -0.032f, 2.08f, 0.035f, 0.02f, accent);
        }
    }
}
