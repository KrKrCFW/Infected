using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;

namespace Infected.EditorTools
{
    /// <summary>
    /// Procedural room dressing, wayfinding accents, ceiling fixtures and visual-only tuning (D09 + D14 non-collider fixes).
    /// Every decorative primitive is created with keepCollider:false and assigned to layer 2 (Ignore Raycast);
    /// never parented to TaskStations, Vents, Player or Managers roots.
    /// Call site: Run() in InfectedSceneBuilder.cs, after BuildPlayer() and before BuildHud()
    /// (needs worldRoot, managersRoot, materials and the Player Flashlight light).
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        private const int DressLayer = 2; // Ignore Raycast: belt-and-braces if a collider is ever reintroduced.
        private const int DressingHardLimit = 1300; // Phase 2 trim: baseboards, chair rails, crown, conduits, fixtures.

        private int dressingObjectCount;
        private bool dressingLimitLogged;

        // ------------------------------------------------------------------ Entry point

        private void BuildDressing()
        {
            if (worldRoot == null)
            {
                Debug.LogWarning("[InfectedSceneBuilder] BuildDressing skipped: worldRoot is null.");
                return;
            }

            dressingObjectCount = 0;
            dressingLimitLogged = false;

            // D14 material/light/ceiling tuning lives in InfectedSceneBuilder.cs / World.cs so it is applied once at creation.

            Transform dressing = DressEmptyRoot(worldRoot.transform, "Dressing");
            Transform trim = DressEmptyRoot(dressing, "Trim");
            Transform fixtures = DressEmptyRoot(dressing, "Fixtures");
            Transform wayfinding = DressEmptyRoot(dressing, "Wayfinding");

            Transform mainHall = DressEmptyRoot(dressing, "Room_MainHall");
            Transform classroomA = DressEmptyRoot(dressing, "Room_ClassroomA");
            Transform scienceLab = DressEmptyRoot(dressing, "Room_ScienceLab");
            Transform greenhouse = DressEmptyRoot(dressing, "Room_Greenhouse");
            Transform cafeteria = DressEmptyRoot(dressing, "Room_Cafeteria");
            Transform computerRoom = DressEmptyRoot(dressing, "Room_ComputerRoom");
            Transform dormitory = DressEmptyRoot(dressing, "Room_Dormitory");
            Transform maintenance = DressEmptyRoot(dressing, "Room_Maintenance");

            DressBuildTrimAndFrames(trim, wayfinding);
            DressBuildFixtures(fixtures);

            DressMainHall(mainHall);
            DressClassroomA(classroomA);
            DressScienceLab(scienceLab);
            DressGreenhouse(greenhouse);
            DressCafeteria(cafeteria);
            DressComputerRoom(computerRoom);
            DressDormitory(dormitory);
            DressMaintenance(maintenance);

            DressAllRoomExtras(mainHall, classroomA, scienceLab, greenhouse, cafeteria, computerRoom, dormitory, maintenance);
            DressCorridorExtras(wayfinding);
            PlaceSchoolModelProps(dressing); // Grab3D FBX props for Greenhouse / Cafeteria / Computer Room / Maintenance.
            BuildWingDressing(dressing, fixtures); // Expansion: East Gallery, Library wing and open Courtyard.

            Debug.Log($"[InfectedSceneBuilder] Dressing built: {dressingObjectCount} decorative objects on layer {DressLayer}, no colliders.");
        }

        // ------------------------------------------------------------------ Primitive helpers

        private static Transform DressEmptyRoot(Transform parent, string name)
        {
            GameObject go = CreateEmpty(name, parent, Vector3.zero, Vector3.zero);
            go.layer = DressLayer;
            return go.transform;
        }

        private static Transform DressRoot(Transform parent, string name, Vector3 localPosition, float yaw)
        {
            GameObject go = CreateEmpty(name, parent, localPosition, new Vector3(0f, yaw, 0f));
            go.layer = DressLayer;
            return go.transform;
        }

        private GameObject DressDeco(Transform parent, string name, PrimitiveType type, Vector3 localPosition,
            Vector3 localScale, Vector3 localEuler, Material material)
        {
            if (dressingObjectCount >= DressingHardLimit)
            {
                if (!dressingLimitLogged)
                {
                    dressingLimitLogged = true;
                    Debug.LogWarning($"[InfectedSceneBuilder] Dressing hit its {DressingHardLimit}-object hard limit; remaining props were skipped.");
                }
                return null;
            }

            GameObject go = CreatePrimitive(name, type, parent, localPosition, localScale, localEuler, material, false);
            go.layer = DressLayer;
            dressingObjectCount++;
            return go;
        }

        private GameObject DressBox(Transform parent, string name, float x, float y, float z,
            float sx, float sy, float sz, Material material)
        {
            return DressDeco(parent, name, PrimitiveType.Cube, new Vector3(x, y, z), new Vector3(sx, sy, sz), Vector3.zero, material);
        }

        // ------------------------------------------------------------------ Trim: skirting, door frames, thresholds, wayfinding bars

        private void DressBuildTrimAndFrames(Transform trim, Transform wayfinding)
        {
            // Phase 2: skirting on the outer shell. Dark scuffed wood baseboard with a rubber cove above it.
            DressSkirting(trim, "Skirt_OuterNorth", 2.5f, OuterNorthZ - WallThickness * 0.5f - 0.015f, 43.8f, true);
            DressSkirting(trim, "Skirt_OuterSouth", 2.5f, OuterSouthZ + WallThickness * 0.5f + 0.015f, 43.8f, true);
            DressSkirting(trim, "Skirt_OuterWest", OuterWestX + WallThickness * 0.5f + 0.015f, 0f, 28.8f, false);
            // East wall split around the new 2.8 m corridor arch into the East Gallery wing.
            float eastSkirtFace = OuterEastX - WallThickness * 0.5f - 0.015f;
            float eastSkirtLen = 14.4f - CorridorArchHalfWidth;
            float eastSkirtCenter = (CorridorArchHalfWidth + 14.4f) * 0.5f;
            DressSkirting(trim, "Skirt_OuterEast_N", eastSkirtFace, eastSkirtCenter, eastSkirtLen, false);
            DressSkirting(trim, "Skirt_OuterEast_S", eastSkirtFace, -eastSkirtCenter, eastSkirtLen, false);

            // Corridor walls: solid spans between the 1.8 m door gaps, clipped to the outer inner faces.
            float[] spanStart = { -19.4f, -12.6f, -1.1f, 9.4f, 19.9f };
            float[] spanEnd = { -14.4f, -2.9f, 7.6f, 18.1f, 24.4f };
            for (int i = 0; i < spanStart.Length; i++)
            {
                float cx = (spanStart[i] + spanEnd[i]) * 0.5f;
                float w = spanEnd[i] - spanStart[i];
                DressSkirting(trim, $"Skirt_CorridorNorth_Room_{i}", cx, CorridorNorthZ + WallThickness * 0.5f + 0.015f, w, true);
                DressSkirting(trim, $"Skirt_CorridorNorth_Corr_{i}", cx, CorridorNorthZ - WallThickness * 0.5f - 0.015f, w, true);
                DressSkirting(trim, $"Skirt_CorridorSouth_Room_{i}", cx, CorridorSouthZ - WallThickness * 0.5f - 0.015f, w, true);
                DressSkirting(trim, $"Skirt_CorridorSouth_Corr_{i}", cx, CorridorSouthZ + WallThickness * 0.5f + 0.015f, w, true);
            }

            // Partition walls: both faces, 2.1..14.4 (north) and -14.4..-2.1 (south).
            for (int p = 0; p < PartitionXs.Length; p++)
            {
                float x = PartitionXs[p];
                for (int side = -1; side <= 1; side += 2)
                {
                    float sx = x + side * (WallThickness * 0.5f + 0.015f);
                    DressSkirting(trim, $"Skirt_PartitionNorth_{p}_{side}", sx, 8.25f, 12.3f, false);
                    DressSkirting(trim, $"Skirt_PartitionSouth_{p}_{side}", sx, -8.25f, 12.3f, false);
                }
            }

            // Phase 2: crown moulding + chair-rail/wainscot band around every corridor span and the room
            // perimeter, so the flat wall slabs read as real school architecture instead of grey boxes.
            DressChairRailRuns(trim);
            DressCrownRuns(trim);
            DressConduitRuns(trim);
            DressDoorFrames(trim, wayfinding);
        }

        /// <summary>
        /// Dark scuffed wood baseboard with a thin rubber cove along its top edge. Runs a horizontal strip
        /// along a wall: for x-aligned walls pass alongX true (x fixed, length along X), else alongZ.
        /// Both strips are visual-only (layer 2, no colliders) so navigation is never snagged.
        /// </summary>
        private void DressSkirting(Transform parent, string name, float x, float z, float length, bool alongX)
        {
            float baseY = 0.05f;              // board centre
            float boardH = 0.12f;             // baseboard height
            float coveH = 0.06f;              // rubber cove band height

            if (alongX)
            {
                DressBox(parent, name + "_Board", x, baseY, z, length, boardH, 0.03f, matBaseboard);
                DressBox(parent, name + "_Cove", x, baseY + boardH * 0.5f + coveH * 0.5f, z, length, coveH, 0.035f, matRubberBase);
            }
            else
            {
                DressBox(parent, name + "_Board", x, baseY, z, 0.03f, boardH, length, matBaseboard);
                DressBox(parent, name + "_Cove", x, baseY + boardH * 0.5f + coveH * 0.5f, z, 0.035f, coveH, length, matRubberBase);
            }
        }

        /// <summary>
        /// Wainscot chair rails and the two-tone wall split. The wall texture already bakes the lower wainscot
        /// band and chair-rail line, but only on x-aligned corridor slabs; here we run a physical rail strip
        /// around every corridor and room so the two-tone read is continuous even across door lintels.
        /// </summary>
        private void DressChairRailRuns(Transform trim)
        {
            float railY = 1.245f;             // chair-rail band height from the wall texture (v 0.365..0.398 over 3.2 m)
            float railThick = 0.05f;

            // Corridor walls, both faces, between the door gaps.
            float[] spanStart = { -19.4f, -12.6f, -1.1f, 9.4f, 19.9f };
            float[] spanEnd = { -14.4f, -2.9f, 7.6f, 18.1f, 24.4f };
            for (int i = 0; i < spanStart.Length; i++)
            {
                float cx = (spanStart[i] + spanEnd[i]) * 0.5f;
                float w = spanEnd[i] - spanStart[i];
                DressBox(trim, $"Rail_CorrN_Room_{i}", cx, railY, CorridorNorthZ + WallThickness * 0.5f + 0.02f, w, railThick, 0.05f, matWainscot);
                DressBox(trim, $"Rail_CorrN_Corr_{i}", cx, railY, CorridorNorthZ - WallThickness * 0.5f - 0.02f, w, railThick, 0.05f, matWainscot);
                DressBox(trim, $"Rail_CorrS_Room_{i}", cx, railY, CorridorSouthZ - WallThickness * 0.5f - 0.02f, w, railThick, 0.05f, matWainscot);
                DressBox(trim, $"Rail_CorrS_Corr_{i}", cx, railY, CorridorSouthZ + WallThickness * 0.5f + 0.02f, w, railThick, 0.05f, matWainscot);
            }

            // Partition walls, both faces.
            for (int p = 0; p < PartitionXs.Length; p++)
            {
                float x = PartitionXs[p];
                for (int side = -1; side <= 1; side += 2)
                {
                    float sx = x + side * (WallThickness * 0.5f + 0.02f);
                    DressBox(trim, $"Rail_PartNorth_{p}_{side}", sx, railY, 8.25f, 0.05f, railThick, 12.3f, matWainscot);
                    DressBox(trim, $"Rail_PartSouth_{p}_{side}", sx, railY, -8.25f, 0.05f, railThick, 12.3f, matWainscot);
                }
            }

            // Room perimeter chair rails: four walls of each of the 8 rooms (2 corridor-split halves each).
            float[] roomXs = { -13.5f, -2f, 8.5f, 19f };
            float[] roomZs = { 8.25f, -8.25f };
            for (int z = 0; z < roomZs.Length; z++)
            {
                for (int x = 0; x < roomXs.Length; x++)
                {
                    DressRoomPerimeterRail(trim, $"Rail_Room{x}_{z}", roomXs[x], roomZs[z]);
                }
            }
        }

        private void DressRoomPerimeterRail(Transform parent, string name, float cx, float cz)
        {
            // Inner faces: room walls sit at the corridor lines (z ±2) and the outer shell (z ±14.5),
            // plus partitions between rooms (x -7.5/3.5/13.5). Rail runs on the inner face at y 1.245.
            float railY = 1.245f;
            float t = WallThickness;
            float zNear = cz > 0f ? CorridorNorthZ - t * 0.5f : CorridorSouthZ + t * 0.5f;
            float zFar = cz > 0f ? OuterNorthZ - t * 0.5f : OuterSouthZ + t * 0.5f;
            float xWest = OuterWestX + t * 0.5f;
            float xEast = OuterEastX - t * 0.5f;

            // North/south walls run along X (span the full room width to the partitions).
            DressBox(parent, name + "_NS", cx, railY, zNear, 10.6f, 0.05f, 0.05f, matWainscot);
            DressBox(parent, name + "_NF", cx, railY, zFar, 10.6f, 0.05f, 0.05f, matWainscot);
            // West/east partition rails (skip at the open outer ends - handled by shell rails elsewhere).
            DressBox(parent, name + "_W", xWest, railY, cz, 0.05f, 0.05f, 10.8f, matWainscot);
            DressBox(parent, name + "_E", xEast, railY, cz, 0.05f, 0.05f, 10.8f, matWainscot);
        }

        /// <summary>Thin plaster crown moulding where the ceiling meets every wall, plus the exposed ceiling
        /// service runs already present in DecorMore are left as-is.</summary>
        private void DressCrownRuns(Transform trim)
        {
            // Thin plaster crown along the ceiling underside of every wall. The solid outer walls run
            // continuous; the corridor walls break at the door gaps.
            float crownY = WallHeight - 0.05f;
            DressBox(trim, "Crown_OuterWest", OuterWestX + WallThickness * 0.5f, crownY, 0f, 0.05f, 0.05f, 29.0f, matWallLintel);
            // East crown split around the corridor arch (header crown runs across the opening at the ceiling line).
            float eastCrownCenter = (CorridorArchHalfWidth + 14.4f) * 0.5f;
            float eastCrownLen = 14.4f - CorridorArchHalfWidth;
            DressBox(trim, "Crown_OuterEast_N", OuterEastX - WallThickness * 0.5f, crownY, eastCrownCenter, 0.05f, 0.05f, eastCrownLen, matWallLintel);
            DressBox(trim, "Crown_OuterEast_S", OuterEastX - WallThickness * 0.5f, crownY, -eastCrownCenter, 0.05f, 0.05f, eastCrownLen, matWallLintel);
            DressBox(trim, "Crown_OuterEast_Arch", OuterEastX - WallThickness * 0.5f, crownY, 0f, 0.05f, 0.05f, CorridorArchHalfWidth * 2f, matWallLintel);
            DressBox(trim, "Crown_OuterNorth", 2.5f, crownY, OuterNorthZ - WallThickness * 0.5f, 43.6f, 0.05f, 0.05f, matWallLintel);
            DressBox(trim, "Crown_OuterSouth", 2.5f, crownY, OuterSouthZ + WallThickness * 0.5f, 43.6f, 0.05f, 0.05f, matWallLintel);

            float[] doorXs = { -13.5f, -2f, 8.5f, 19f };
            float[] corridorZs = { CorridorNorthZ + WallThickness * 0.5f, CorridorSouthZ - WallThickness * 0.5f };
            for (int wall = 0; wall < corridorZs.Length; wall++)
            {
                DressWallSpanWithGaps(trim, $"Crown_Corr{wall}", corridorZs[wall], -19.4f, 24.4f, doorXs, crownY, 0.05f, 0.05f);
            }
        }

        /// <summary>Builds a horizontal wall strip along X from xStart..xEnd, breaking at each door gap centre.</summary>
        private void DressWallSpanWithGaps(Transform parent, string name, float z, float xStart, float xEnd,
            float[] gaps, float y, float thick, float sizeY)
        {
            float cursor = xStart;
            for (int i = 0; i < gaps.Length; i++)
            {
                float left = gaps[i] - DoorWidth * 0.5f;
                float right = gaps[i] + DoorWidth * 0.5f;
                if (left > cursor + 0.02f)
                {
                    DressBox(parent, name + "_Seg" + i, (cursor + left) * 0.5f, y, z, left - cursor, sizeY, thick, matWallLintel);
                }
                cursor = right;
            }
            if (xEnd > cursor + 0.02f)
            {
                DressBox(parent, name + "_End", (cursor + xEnd) * 0.5f, y, z, xEnd - cursor, sizeY, thick, matWallLintel);
            }
        }

        /// <summary>Exposed metal conduit runs across the corridor ceilings and down the corridor wall faces,
        /// reinforcing the institutional feel. Purely visual.</summary>
        private void DressConduitRuns(Transform trim)
        {
            // Two long ceiling conduits running the corridor length above the pipe runs in DecorMore.
            float y = 3.10f;
            DressBox(trim, "Conduit_CorrN", 2.5f, y, 1.70f, 43.6f, 0.05f, 0.05f, matMetal);
            DressBox(trim, "Conduit_CorrS", 2.5f, y, -1.70f, 43.6f, 0.05f, 0.05f, matMetal);
            // A single vertical conduit drop on each corridor end wall.
            DressBox(trim, "Conduit_Drop_W", OuterWestX + WallThickness * 0.5f, 1.6f, 0f, 0.05f, 2.6f, 0.05f, matMetal);
            // East conduit drops on the arch jamb (the old corridor-end wall is open to the East Gallery).
            DressBox(trim, "Conduit_Drop_E", OuterEastX - WallThickness * 0.5f, 1.6f, CorridorArchHalfWidth + 0.28f, 0.05f, 2.6f, 0.05f, matMetal);
        }

        /// <summary>
        /// Door frames (posts outside the clear 1.8 m gap), thresholds and corridor-side wayfinding bars.
        /// The frames are visual-only (layer 2, no colliders) and never shrink the doorway, so navigation
        /// and the RoomDoorSign plaques both stay clear.
        /// </summary>
        private void DressDoorFrames(Transform trim, Transform wayfinding)
        {
            float[] wallZ = { -2f, 2f };
            for (int d = 0; d < RoomCenterXs.Length; d++)
            {
                float cx = RoomCenterXs[d];
                for (int wi = 0; wi < wallZ.Length; wi++)
                {
                    float z = wallZ[wi];
                    string tag = $"{(z > 0f ? "N" : "S")}{d}";
                    DressBox(trim, $"Frame_{tag}_L", cx - 0.95f, 1.2f, z, 0.10f, 2.40f, WallThickness + 0.08f, matWood);
                    DressBox(trim, $"Frame_{tag}_R", cx + 0.95f, 1.2f, z, 0.10f, 2.40f, WallThickness + 0.08f, matWood);
                    DressBox(trim, $"Frame_{tag}_H", cx, 2.46f, z, DoorWidth + 0.2f, 0.12f, WallThickness + 0.08f, matWood);
                    DressBox(trim, $"Threshold_{tag}", cx, 0.012f, z, DoorWidth, 0.024f, WallThickness + 0.06f, matMetal);
                    Material accent = matAccent[z > 0f ? d : d + 4];
                    DressDoorAssembly(wayfinding, tag, cx, z, d, accent);
                }
            }
        }

        private void DressBuildFixtures(Transform fixtures)
        {
            // V3A: housing + diffuser strip under every existing room/corridor point light (16 fixtures).
            // Phase 2: a deliberate mix of steady-dim, subtly flickering and dead tubes for horror tension.
            for (int r = 0; r < RoomCenterZs.Length; r++)
            {
                for (int c = 0; c < RoomCenterXs.Length; c++)
                    DressFixture(fixtures, $"Fixture_Room_{c}_{r}", new Vector3(RoomCenterXs[c], 2.85f, RoomCenterZs[r]), FixtureStateFor(c, r));
            }
            for (int c = 0; c < RoomCenterXs.Length; c++)
                DressFixture(fixtures, $"Fixture_Corridor_{c}", new Vector3(RoomCenterXs[c], 2.85f, 0f), FixtureStateFor(c, -1));
        }

        // Deterministic fixture states (no UnityEngine.Random so rebuilds are stable): corridor bays 1 and 3
        // flicker, corridor bay 2 is dead; the rest run steady-dim. Rooms keep a single dead tube in the
        // Dormitory for a little dorm-horror texture.
        private static FluorescentFlicker.TubeState FixtureStateFor(int c, int r)
        {
            if (r < 0)
            {
                if (c == 1 || c == 3) return FluorescentFlicker.TubeState.Flicker;
                if (c == 2) return FluorescentFlicker.TubeState.Dead;
                return FluorescentFlicker.TubeState.Steady;
            }
            if (r == 1 && c == 0) return FluorescentFlicker.TubeState.Dead; // Dormitory north bay
            return FluorescentFlicker.TubeState.Steady;
        }

        private void DressFixture(Transform parent, string name, Vector3 lightPos, FluorescentFlicker.TubeState state)
        {
            DressBox(parent, $"{name}_Housing", lightPos.x, lightPos.y + 0.34f, lightPos.z, 1.02f, 0.05f, 0.36f, matVent);
            // Readable-horror pass: larger warm diffuser strip with a hotter HDR emissive so the tube itself
            // reads as the light source from across the room and washes the ceiling tiles around it.
            Material stripMat = state == FluorescentFlicker.TubeState.Dead ? matVent : matFixture;
            GameObject strip = DressBox(parent, $"{name}_Strip", lightPos.x, lightPos.y + 0.30f, lightPos.z, 0.96f, 0.045f, 0.28f, stripMat);
            // Twin-tube core: a slim brighter bar under the diffuser for a crisp hot centre line.
            if (state == FluorescentFlicker.TubeState.Steady)
                DressBox(parent, $"{name}_Core", lightPos.x, lightPos.y + 0.27f, lightPos.z, 0.80f, 0.018f, 0.10f, matFixture);

            // Flicker needs a light reference; point lights are built in BuildLighting under Lighting/. Find the
            // matching light by the fixture's room/corridor grid position, or drive emission only when absent.
            Light lamp = FindFixtureLamp(lightPos);
            FluorescentFlicker flicker = strip.AddComponent<FluorescentFlicker>();
            SetRef(flicker, "diffuser", strip.GetComponent<Renderer>());
            SetRef(flicker, "lamp", lamp);
            SetInt(flicker, "state", (int)state);
            SetColor(flicker, "glowColor", new Color(1f, 0.95f, 0.84f));
            SetFloat(flicker, "hdrScale", 3.4f);
            SetFloat(flicker, "baseBrightness", state == FluorescentFlicker.TubeState.Dead ? 0.02f : 1.0f);
            SetFloat(flicker, "deadResidual", 0.045f);
        }

        private Light FindFixtureLamp(Vector3 pos)
        {
            // Room/corridor lights live at the same grid XZ under Lighting with a near-exact Y (2.85).
            Light[] lights = Object.FindObjectsOfType<Light>(true);
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l == null || l.type != LightType.Point) continue;
                Vector3 p = l.transform.position;
                if (Mathf.Abs(p.x - pos.x) < 0.15f && Mathf.Abs(p.z - pos.z) < 0.15f && Mathf.Abs(p.y - 2.85f) < 0.4f)
                {
                    return l;
                }
            }
            return null;
        }

        // ------------------------------------------------------------------ Prop builders (D09 geometry, existing materials only)

        private void DressBuildLockerBank(Transform parent, string name, Vector3 floorPos, float yaw, int columns, Material accent)
        {
            Transform root = DressRoot(parent, name, floorPos, yaw);
            float width = columns * 0.42f + 0.04f;
            DressBox(root, "Plinth", 0f, 0.05f, 0.01f, width - 0.04f, 0.10f, 0.40f, matTaskBody);
            DressBox(root, "Carcass", 0f, 1.00f, 0f, width, 1.80f, 0.45f, matMetal);
            DressBox(root, "Stripe", 0f, 1.86f, 0.235f, width, 0.05f, 0.02f, accent);
            for (int i = 0; i < columns; i++)
            {
                DressBox(root, $"Door_{i}", -width * 0.5f + 0.21f + i * 0.42f, 1.02f, 0.24f, 0.36f, 1.60f, 0.03f, matTaskBody);
            }
        }

        private void DressBuildBench(Transform parent, string name, Vector3 floorPos, float yaw, float length, Material seat)
        {
            Transform root = DressRoot(parent, name, floorPos, yaw);
            DressBox(root, "Seat", 0f, 0.44f, 0f, length, 0.06f, 0.38f, seat);
            DressBox(root, "Leg_L", -(length * 0.5f - 0.12f), 0.205f, 0f, 0.06f, 0.41f, 0.34f, matMetal);
            DressBox(root, "Leg_R", length * 0.5f - 0.12f, 0.205f, 0f, 0.06f, 0.41f, 0.34f, matMetal);
        }

        private void DressBuildStudentDesk(Transform parent, string name, Vector3 floorPos, float yaw)
        {
            Transform root = DressRoot(parent, name, floorPos, yaw);
            DressBox(root, "Top", 0f, 0.72f, 0f, 0.62f, 0.04f, 0.46f, matWood);
            DressBox(root, "Leg_L", -0.26f, 0.35f, 0f, 0.04f, 0.70f, 0.40f, matMetal);
            DressBox(root, "Leg_R", 0.26f, 0.35f, 0f, 0.04f, 0.70f, 0.40f, matMetal);
            DressBox(root, "Seat", 0f, 0.45f, -0.50f, 0.40f, 0.04f, 0.40f, matTaskBody);
            DressBox(root, "Back", 0f, 0.72f, -0.68f, 0.40f, 0.34f, 0.04f, matTaskBody);
            DressBox(root, "Pedestal", 0f, 0.215f, -0.50f, 0.08f, 0.43f, 0.08f, matMetal);
        }

        private void DressBuildShelfUnit(Transform parent, string name, Vector3 floorPos, float yaw,
            Material frame, Material cargoA, Material cargoB, Material cargoC)
        {
            Transform root = DressRoot(parent, name, floorPos, yaw);
            DressBox(root, "Upright_L", -0.58f, 0.925f, 0f, 0.04f, 1.85f, 0.38f, frame);
            DressBox(root, "Upright_R", 0.58f, 0.925f, 0f, 0.04f, 1.85f, 0.38f, frame);
            DressBox(root, "Shelf_0", 0f, 0.42f, 0f, 1.14f, 0.03f, 0.36f, frame);
            DressBox(root, "Shelf_1", 0f, 0.86f, 0f, 1.14f, 0.03f, 0.36f, frame);
            DressBox(root, "Shelf_2", 0f, 1.30f, 0f, 1.14f, 0.03f, 0.36f, frame);
            DressBox(root, "Shelf_3", 0f, 1.74f, 0f, 1.14f, 0.03f, 0.36f, frame);
            DressBox(root, "Cargo_A", -0.34f, 0.565f, 0.02f, 0.34f, 0.26f, 0.26f, cargoA);
            DressBox(root, "Cargo_B", 0.22f, 1.005f, 0.02f, 0.34f, 0.26f, 0.26f, cargoB);
            DressBox(root, "Cargo_C", -0.10f, 1.445f, -0.01f, 0.34f, 0.26f, 0.26f, cargoC);
        }

        private void DressBuildLabTable(Transform parent, string name, Vector3 floorPos, float yaw)
        {
            Transform root = DressRoot(parent, name, floorPos, yaw);
            DressBox(root, "Top", 0f, 0.875f, 0f, 1.80f, 0.05f, 0.70f, matWood);
            DressBox(root, "Leg_L", -0.82f, 0.425f, 0f, 0.06f, 0.85f, 0.60f, matMetal);
            DressBox(root, "Leg_R", 0.82f, 0.425f, 0f, 0.06f, 0.85f, 0.60f, matMetal);
            DressBox(root, "LowerShelf", 0f, 0.28f, 0f, 1.62f, 0.03f, 0.50f, matWood);
        }

        private void DressBuildLabKit(Transform tableRoot, string name, Vector3 localOnTable)
        {
            Transform root = DressRoot(tableRoot, name, localOnTable, 0f);
            DressBox(root, "RackBase", 0f, 0.025f, 0f, 0.50f, 0.05f, 0.22f, matWood);
            DressDeco(root, "FlaskA", PrimitiveType.Cylinder, new Vector3(-0.14f, 0.15f, 0f),
                new Vector3(0.09f, 0.10f, 0.09f), Vector3.zero, matScreen);
            DressDeco(root, "FlaskB", PrimitiveType.Cylinder, new Vector3(0.02f, 0.13f, 0.02f),
                new Vector3(0.07f, 0.08f, 0.07f), Vector3.zero, matFabric);
            DressBox(root, "TubeBlock", 0.17f, 0.12f, -0.01f, 0.18f, 0.14f, 0.14f, matTaskBody);
        }

        private void DressBuildPlanter(Transform parent, string name, Vector3 floorPos, float yaw)
        {
            Transform root = DressRoot(parent, name, floorPos, yaw);
            DressBox(root, "Box", 0f, 0.21f, 0f, 1.60f, 0.42f, 0.60f, matWood);
            DressBox(root, "Soil", 0f, 0.44f, 0f, 1.50f, 0.05f, 0.50f, matTrunk);
            DressDeco(root, "Plant_L", PrimitiveType.Sphere, new Vector3(-0.50f, 0.665f, 0f),
                new Vector3(0.42f, 0.40f, 0.42f), Vector3.zero, matLeaf);
            DressDeco(root, "Plant_C", PrimitiveType.Sphere, new Vector3(0f, 0.665f, 0f),
                new Vector3(0.42f, 0.40f, 0.42f), Vector3.zero, matLeaf);
            DressDeco(root, "Plant_R", PrimitiveType.Sphere, new Vector3(0.50f, 0.665f, 0f),
                new Vector3(0.42f, 0.40f, 0.42f), Vector3.zero, matLeaf);
        }

        private void DressBuildPottedPlant(Transform parent, string name, Vector3 floorPos)
        {
            Transform root = DressRoot(parent, name, floorPos, 0f);
            DressDeco(root, "Pot", PrimitiveType.Cylinder, new Vector3(0f, 0.25f, 0f),
                new Vector3(0.40f, 0.25f, 0.40f), Vector3.zero, matWood);
            DressDeco(root, "Foliage", PrimitiveType.Sphere, new Vector3(0f, 0.95f, 0f),
                new Vector3(0.70f, 0.85f, 0.70f), Vector3.zero, matLeaf);
        }

        private void DressBuildCafeteriaTable(Transform parent, string name, Vector3 floorPos, float yaw,
            Material trayA, Material trayB)
        {
            Transform root = DressRoot(parent, name, floorPos, yaw);
            DressBox(root, "Top", 0f, 0.775f, 0f, 1.80f, 0.05f, 0.72f, matWood);
            DressBox(root, "Leg_L", -0.82f, 0.375f, 0f, 0.06f, 0.75f, 0.60f, matMetal);
            DressBox(root, "Leg_R", 0.82f, 0.375f, 0f, 0.06f, 0.75f, 0.60f, matMetal);
            DressBox(root, "Bench_N", 0f, 0.45f, 0.62f, 1.80f, 0.05f, 0.28f, matWood);
            DressBox(root, "Bench_S", 0f, 0.45f, -0.62f, 1.80f, 0.05f, 0.28f, matWood);
            DressBox(root, "BenchLeg_NL", -0.82f, 0.2125f, 0.62f, 0.06f, 0.425f, 0.24f, matMetal);
            DressBox(root, "BenchLeg_NR", 0.82f, 0.2125f, 0.62f, 0.06f, 0.425f, 0.24f, matMetal);
            DressBox(root, "BenchLeg_SL", -0.82f, 0.2125f, -0.62f, 0.06f, 0.425f, 0.24f, matMetal);
            DressBox(root, "BenchLeg_SR", 0.82f, 0.2125f, -0.62f, 0.06f, 0.425f, 0.24f, matMetal);
            DressBox(root, "Tray_A", -0.45f, 0.8125f, 0.12f, 0.36f, 0.025f, 0.48f, trayA);
            DressBox(root, "Tray_B", 0.35f, 0.8125f, -0.10f, 0.36f, 0.025f, 0.48f, trayB);
        }

        private void DressBuildBunkBed(Transform parent, string name, Vector3 floorPos, float yaw, Material blanket)
        {
            Transform root = DressRoot(parent, name, floorPos, yaw);
            DressBox(root, "End_N", 0f, 0.93f, 0.965f, 0.88f, 1.86f, 0.07f, matMetal);
            DressBox(root, "End_S", 0f, 0.93f, -0.965f, 0.88f, 1.86f, 0.07f, matMetal);
            DressBox(root, "Deck_Lower", 0f, 0.42f, 0f, 0.80f, 0.06f, 1.86f, matWood);
            DressBox(root, "Deck_Upper", 0f, 1.22f, 0f, 0.80f, 0.06f, 1.86f, matWood);
            DressBox(root, "Mattress_Lower", 0f, 0.51f, 0f, 0.74f, 0.12f, 1.76f, matFabric);
            DressBox(root, "Mattress_Upper", 0f, 1.31f, 0f, 0.74f, 0.12f, 1.76f, matFabric);
            DressBox(root, "Blanket_Lower", 0f, 0.59f, -0.42f, 0.76f, 0.04f, 0.90f, blanket);
            DressBox(root, "Blanket_Upper", 0f, 1.39f, -0.42f, 0.76f, 0.04f, 0.90f, blanket);
            DressBox(root, "LadderRail_A", 0.46f, 0.62f, 0.18f, 0.04f, 1.20f, 0.04f, matMetal);
            DressBox(root, "LadderRail_B", 0.46f, 0.62f, -0.18f, 0.04f, 1.20f, 0.04f, matMetal);
            DressBox(root, "Rung_Lower", 0.46f, 0.42f, 0f, 0.04f, 0.04f, 0.40f, matMetal);
            DressBox(root, "Rung_Upper", 0.46f, 0.82f, 0f, 0.04f, 0.04f, 0.40f, matMetal);
        }

        private void DressBuildChalkboard(Transform parent, float x)
        {
            // North wall inner face is z = 14.4; frame, slate and chalk tray sit 0.00-0.14 m proud.
            float wallZ = OuterNorthZ - WallThickness * 0.5f;
            DressBox(parent, "Chalkboard_Frame", x, 1.8f, wallZ - 0.02f, 3.20f, 1.30f, 0.04f, matWood);
            DressBox(parent, "Chalkboard_Slate", x, 1.8f, wallZ - 0.055f, 3.00f, 1.10f, 0.03f, matTaskBody);
            DressBox(parent, "Chalkboard_Tray", x, 1.13f, wallZ - 0.09f, 3.20f, 0.05f, 0.10f, matWood);
        }

        // ------------------------------------------------------------------ Room dressing layouts

        private void DressMainHall(Transform room)
        {
            // Locker banks along the north wall (front faces -Z, yaw 180), clear of spawn lane and vent.
            DressBuildLockerBank(room, "Lockers_0", new Vector3(-17.6f, 0f, 14.05f), 180f, 4, matScreen);
            DressBuildLockerBank(room, "Lockers_1", new Vector3(-15.3f, 0f, 14.05f), 180f, 4, matScreen);
            DressBuildLockerBank(room, "Lockers_2", new Vector3(-11.3f, 0f, 14.05f), 180f, 4, matScreen);

            // Benches along the west wall (yaw 90, length along Z).
            DressBuildBench(room, "Bench_0", new Vector3(-19.05f, 0f, 6.5f), 90f, 1.8f, matWood);
            DressBuildBench(room, "Bench_1", new Vector3(-19.05f, 0f, 10.5f), 90f, 1.8f, matWood);
            DressBuildShelfUnit(room, "Shelf_West", new Vector3(-19.1f, 0f, 12.7f), 90f, matMetal, matWood, matTaskBody, matScreen);
        }

        private void DressClassroomA(Transform room)
        {
            // Four student desks in two columns on the west side, clear of the code/wire approach zones.
            DressBuildStudentDesk(room, "Desk_0", new Vector3(-6.4f, 0f, 6.2f), 0f);
            DressBuildStudentDesk(room, "Desk_1", new Vector3(-4.9f, 0f, 6.2f), 0f);
            DressBuildStudentDesk(room, "Desk_2", new Vector3(-6.4f, 0f, 9.8f), 0f);
            DressBuildStudentDesk(room, "Desk_3", new Vector3(-4.9f, 0f, 9.8f), 0f);

            DressBuildShelfUnit(room, "Shelf_West", new Vector3(-7.15f, 0f, 12.5f), 90f, matMetal, matWood, matTaskBody, matScreen);
            DressBuildChalkboard(room, -2.5f);
        }

        private void DressScienceLab(Transform room)
        {
            // Three lab tables flank the centre aisle x 6.5..10.1 (door at x 8.5 stays on an unobstructed line to the stations).
            DressBuildLabTable(room, "LabTable_0", new Vector3(5.6f, 0f, 6.1f), 0f);
            DressBuildLabTable(room, "LabTable_1", new Vector3(5.6f, 0f, 7.5f), 0f);
            DressBuildLabTable(room, "LabTable_2", new Vector3(11.0f, 0f, 6.1f), 0f);

            Transform table0 = room.Find("LabTable_0");
            Transform table2 = room.Find("LabTable_2");
            if (table0 != null) DressBuildLabKit(table0, "LabKit_0", new Vector3(-0.35f, 0.90f, 0.05f));
            if (table2 != null) DressBuildLabKit(table2, "LabKit_1", new Vector3(0.35f, 0.90f, -0.05f));

            DressBuildShelfUnit(room, "Shelf_West", new Vector3(3.82f, 0f, 9.4f), 90f, matMetal, matWood, matTaskBody, matScreen);
        }

        private void DressGreenhouse(Transform room)
        {
            // Front and back planter rows; the gap x 18.0..21.8 keeps the door lane open.
            DressBuildPlanter(room, "Planter_Front_0", new Vector3(15.3f, 0f, 5.6f), 0f);
            DressBuildPlanter(room, "Planter_Front_1", new Vector3(17.2f, 0f, 5.6f), 0f);
            DressBuildPlanter(room, "Planter_Front_2", new Vector3(22.6f, 0f, 5.6f), 0f);
            DressBuildPlanter(room, "Planter_Back_0", new Vector3(15.3f, 0f, 14.05f), 0f);
            DressBuildPlanter(room, "Planter_Back_1", new Vector3(17.2f, 0f, 14.05f), 0f);
            DressBuildPlanter(room, "Planter_Back_2", new Vector3(22.6f, 0f, 14.05f), 0f);

            DressBuildPottedPlant(room, "PottedPlant_West", new Vector3(14.2f, 0f, 8.2f));
            DressBuildPottedPlant(room, "PottedPlant_East", new Vector3(23.9f, 0f, 12.6f));
        }

        private void DressCafeteria(Transform room)
        {
            // Tables sit outside the jerrycan lane (x -14.6..-12.4) and vent exit zone.
            DressBuildCafeteriaTable(room, "CafTable_0", new Vector3(-17.3f, 0f, -7.4f), 0f, matMetal, matJerrycan);
            DressBuildCafeteriaTable(room, "CafTable_1", new Vector3(-17.3f, 0f, -11.6f), 0f, matMetal, matJerrycan);
            DressBuildCafeteriaTable(room, "CafTable_2", new Vector3(-9.6f, 0f, -11.4f), 0f, matMetal, matJerrycan);
        }

        private void DressComputerRoom(Transform room)
        {
            // Server racks against the east wall, clear of the station approach corridor (x <= 1.4).
            DressBuildShelfUnit(room, "Rack_0", new Vector3(3.18f, 0f, -12.5f), 90f, matMetal, matTaskBody, matTaskBody, matScreen);
            DressBuildShelfUnit(room, "Rack_1", new Vector3(3.18f, 0f, -9.2f), 90f, matMetal, matTaskBody, matTaskBody, matScreen);

            // Two terminal desks against the south wall, south of the station clear band (z < -11.5).
            DressBuildStudentDesk(room, "Desk_0", new Vector3(-4.9f, 0f, -13.5f), 0f);
            DressBuildStudentDesk(room, "Desk_1", new Vector3(-3.3f, 0f, -13.5f), 0f);
        }

        private void DressDormitory(Transform room)
        {
            DressBuildBunkBed(room, "Bunk_0", new Vector3(4.15f, 0f, -6.8f), 0f, matTaskBody);
            DressBuildBunkBed(room, "Bunk_1", new Vector3(4.15f, 0f, -11.0f), 0f, matTaskBody);
            DressBuildLockerBank(room, "Lockers_South", new Vector3(8.5f, 0f, -14.1f), 0f, 4, matScreen);
        }

        private void DressMaintenance(Transform room)
        {
            DressBuildShelfUnit(room, "Shelf_0", new Vector3(13.82f, 0f, -7.0f), 90f, matMetal, matWood, matTaskBody, matJerrycan);
            DressBuildShelfUnit(room, "Shelf_1", new Vector3(13.82f, 0f, -10.2f), 90f, matMetal, matWood, matTaskBody, matJerrycan);

            // Workbench against the east wall, clear of the code station approach (x 18.1..19.9).
            DressBuildLabTable(room, "Workbench_East", new Vector3(23.75f, 0f, -10.2f), 90f);

            // Wall pipe and valve wheel on the east wall, above head height.
            // Pipe x 24.30..24.40 is flush on the wall face; the valve sits in front at x 24.14..24.30 (touches the pipe, clears the wall).
            DressBox(room, "Pipe_East", 24.35f, 2.5f, -9.5f, 0.10f, 0.10f, 8.0f, matMetal);
            DressBox(room, "Valve_East", 24.22f, 2.5f, -8.0f, 0.16f, 0.22f, 0.16f, matJerrycan);
        }
    }
}
