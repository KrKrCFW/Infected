using UnityEngine;

namespace Infected.EditorTools
{
    /// <summary>
    /// Visual polish pass (2026-12-30): corridor service runs, notice boards, fire cabinets and
    /// room corner props. Decorative only (layer 2, no colliders), positioned against walls and
    /// corners so door lanes and station approach zones stay clear.
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        // ------------------------------------------------------------------ Corridor extras

        private void DressCorridorExtras(Transform parent)
        {
            // Ceiling service pipes with brackets along both corridor walls.
            DressBox(parent, "CorridorPipe_N", 2.5f, 3.06f, 1.62f, 43.6f, 0.07f, 0.07f, matMetal);
            DressBox(parent, "CorridorPipe_S", 2.5f, 3.06f, -1.62f, 43.6f, 0.07f, 0.07f, matMetal);
            for (int i = 0; i < 6; i++)
            {
                float bx = -16.5f + i * 7.8f;
                DressBox(parent, $"PipeBracket_N{i}", bx, 3.06f, 1.66f, 0.14f, 0.12f, 0.16f, matVent);
                DressBox(parent, $"PipeBracket_S{i}", bx, 3.06f, -1.66f, 0.14f, 0.12f, 0.16f, matVent);
            }

            // Locker banks on the long wall spans between doorways.
            DressBuildLockerBank(parent, "CorridorLockers_W", new Vector3(-17.3f, 0f, 1.655f), 180f, 4, matAccent[0]);
            DressBuildLockerBank(parent, "CorridorLockers_E", new Vector3(21.8f, 0f, -1.655f), 0f, 4, matAccent[5]);

            // Framed notice boards on corridor walls between door bays.
            DressNoticeBoard(parent, "NoticeBoard_0", new Vector3(-7.7f, 1.72f, 1.87f), 180f, matAccent[1]);
            DressNoticeBoard(parent, "NoticeBoard_1", new Vector3(3.3f, 1.72f, 1.87f), 180f, matAccent[2]);
            DressNoticeBoard(parent, "NoticeBoard_2", new Vector3(-7.7f, 1.72f, -1.87f), 0f, matAccent[4]);
            DressNoticeBoard(parent, "NoticeBoard_3", new Vector3(13.8f, 1.72f, -1.87f), 0f, matAccent[6]);

            // Fire extinguisher cabinets.
            DressFireCabinet(parent, "FireCabinet_0", new Vector3(-10.4f, 1.25f, -1.87f), 0f);
            DressFireCabinet(parent, "FireCabinet_1", new Vector3(16.0f, 1.25f, 1.87f), 180f);

            // Trash bins tucked by the corridor walls.
            DressTrashBin(parent, "CorridorBin_0", new Vector3(-15.4f, 0f, -1.70f));
            DressTrashBin(parent, "CorridorBin_1", new Vector3(7.0f, 0f, 1.70f));
            DressTrashBin(parent, "CorridorBin_2", new Vector3(1.1f, 0f, -1.70f));
        }

        private void DressNoticeBoard(Transform parent, string name, Vector3 pos, float yaw, Material accent)
        {
            Transform root = DressRoot(parent, name, pos, yaw);
            DressBox(root, "Frame", 0f, 0f, 0f, 1.64f, 1.02f, 0.04f, matWood);
            DressBox(root, "Cork", 0f, 0f, 0.022f, 1.50f, 0.88f, 0.012f, matFabric);
            DressBox(root, "Paper_A", -0.42f, 0.14f, 0.032f, 0.34f, 0.42f, 0.008f, matPaper);
            DressBox(root, "Paper_B", 0.02f, -0.02f, 0.032f, 0.38f, 0.30f, 0.008f, matPaper);
            DressBox(root, "Paper_C", 0.44f, 0.20f, 0.032f, 0.30f, 0.36f, 0.008f, matPaper);
            DressBox(root, "AccentBar", 0f, 0.455f, 0.028f, 1.50f, 0.045f, 0.014f, accent);
        }

        private void DressFireCabinet(Transform parent, string name, Vector3 pos, float yaw)
        {
            Transform root = DressRoot(parent, name, pos, yaw);
            DressBox(root, "Cabinet", 0f, 0f, 0f, 0.44f, 0.62f, 0.18f, matJerrycan);
            DressBox(root, "Glass", 0f, 0.02f, 0.095f, 0.32f, 0.40f, 0.012f, matScreen);
            DressBox(root, "Stripe", 0f, 0.24f, 0.096f, 0.40f, 0.04f, 0.012f, matPaper);
        }

        private void DressTrashBin(Transform parent, string name, Vector3 pos)
        {
            Transform root = DressRoot(parent, name, pos, 0f);
            DressDeco(root, "Body", PrimitiveType.Cylinder, new Vector3(0f, 0.38f, 0f),
                new Vector3(0.36f, 0.38f, 0.36f), Vector3.zero, matVent);
            DressDeco(root, "Rim", PrimitiveType.Cylinder, new Vector3(0f, 0.77f, 0f),
                new Vector3(0.40f, 0.025f, 0.40f), Vector3.zero, matMetal);
        }

        // ------------------------------------------------------------------ Room extras

        private void DressAllRoomExtras(Transform mainHall, Transform classroomA, Transform scienceLab, Transform greenhouse,
            Transform cafeteria, Transform computerRoom, Transform dormitory, Transform maintenance)
        {
            // Main Hall: plants flanking the door, boards on the corridor wall.
            DressBuildPottedPlant(mainHall, "Pot_0", new Vector3(-16.2f, 0f, 3.0f));
            DressBuildPottedPlant(mainHall, "Pot_1", new Vector3(-10.8f, 0f, 3.0f));
            DressNoticeBoard(mainHall, "Board_0", new Vector3(-18.2f, 1.72f, 2.14f), 0f, matAccent[0]);
            DressNoticeBoard(mainHall, "Board_1", new Vector3(-8.6f, 1.72f, 2.14f), 0f, matAccent[0]);

            // Classroom A.
            DressBuildPottedPlant(classroomA, "Pot_0", new Vector3(-6.9f, 0f, 3.05f));
            DressBuildPottedPlant(classroomA, "Pot_1", new Vector3(2.9f, 0f, 3.05f));
            DressNoticeBoard(classroomA, "Board_0", new Vector3(0.6f, 1.72f, 2.14f), 0f, matAccent[1]);

            // Science Lab.
            DressBuildPottedPlant(scienceLab, "Pot_0", new Vector3(4.15f, 0f, 3.0f));
            DressBuildPottedPlant(scienceLab, "Pot_1", new Vector3(12.95f, 0f, 13.6f));
            DressNoticeBoard(scienceLab, "Board_0", new Vector3(12.6f, 1.72f, 2.14f), 0f, matAccent[2]);

            // Greenhouse.
            DressBuildPottedPlant(greenhouse, "Pot_0", new Vector3(14.15f, 0f, 3.0f));
            DressBuildPottedPlant(greenhouse, "Pot_1", new Vector3(23.9f, 0f, 3.05f));
            DressNoticeBoard(greenhouse, "Board_0", new Vector3(22.6f, 1.72f, 2.14f), 0f, matAccent[3]);

            // Cafeteria.
            DressBuildPottedPlant(cafeteria, "Pot_0", new Vector3(-18.5f, 0f, -3.0f));
            DressBuildPottedPlant(cafeteria, "Pot_1", new Vector3(-8.4f, 0f, -3.0f));
            DressNoticeBoard(cafeteria, "Board_0", new Vector3(-17.0f, 1.72f, -2.14f), 180f, matAccent[4]);
            DressTrashBin(cafeteria, "Bin_0", new Vector3(-15.2f, 0f, -13.7f));
            DressTrashBin(cafeteria, "Bin_1", new Vector3(-11.8f, 0f, -13.7f));

            // Computer Room.
            DressBuildPottedPlant(computerRoom, "Pot_0", new Vector3(-6.9f, 0f, -3.0f));
            DressBuildPottedPlant(computerRoom, "Pot_1", new Vector3(3.0f, 0f, -3.0f));
            DressNoticeBoard(computerRoom, "Board_0", new Vector3(-6.2f, 1.72f, -2.14f), 180f, matAccent[5]);
            DressFireCabinet(computerRoom, "FireCabinet", new Vector3(1.9f, 1.25f, -14.26f), 0f);

            // Dormitory.
            DressBuildPottedPlant(dormitory, "Pot_0", new Vector3(4.2f, 0f, -3.0f));
            DressBuildPottedPlant(dormitory, "Pot_1", new Vector3(12.8f, 0f, -3.0f));
            DressNoticeBoard(dormitory, "Board_0", new Vector3(11.2f, 1.72f, -2.14f), 180f, matAccent[6]);

            // Maintenance. Visibility pass: the three bare Crate cubes that used to sit at (23.6, -4.2)
            // are replaced by Grab3D locker / school-desk / chair / bookshelf in PlaceMaintenanceModelProps.
            DressNoticeBoard(maintenance, "Board_0", new Vector3(17.4f, 1.72f, -2.14f), 180f, matAccent[7]);
            DressFireCabinet(maintenance, "FireCabinet", new Vector3(22.4f, 1.25f, -2.2f), 180f);
        }
    }
}
