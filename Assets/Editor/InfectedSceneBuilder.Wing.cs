using UnityEngine;
using UnityEngine.Rendering;

namespace Infected.EditorTools
{
    /// <summary>
    /// Expansion pass: East Wing attached to the old school's east wall.
    ///  - A 2.8 m arch in the old corridor end wall opens into the East Gallery (x 24.5..28.5, z -12.5..12.5),
    ///    a glazed hallway whose courtyard-facing wall is a full run of large framed windows.
    ///  - East of the gallery is an open-air Courtyard (x 28.5..43.5, z -12.5..6.5) ringed by a 1.35 m
    ///    parapet, so sun/moonlight and the DayCycle sky colour are visible from both the gallery and the old
    ///    corridor through the arch.
    ///  - North-east of the courtyard is a new Library / Study wing (x 28.5..43.5, z 6.5..12.5) entered from
    ///    the gallery through a framed doorway, with its own glazed south wall looking into the courtyard.
    /// All existing rooms, stations, vents, spawns and validator counts are untouched; the wing only adds
    /// non-gameplay geometry, lighting and visual dressing (colliders on the new walls/floors, layer-2
    /// Ignore Raycast on all trim/glass/frames so interaction raycasts are never blocked).
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        // Wing layout lines (metres; floor y = 0, ceiling 3.2).
        private const float GalleryEastX = 28.5f;       // glazed wall between gallery and courtyard
        private const float WingEastX = 43.5f;          // east wall of the library / courtyard parapet
        private const float WingNorthZ = 12.5f;         // north wall of gallery + library
        private const float WingSouthZ = -12.5f;        // south wall of gallery / courtyard parapet
        private const float LibrarySouthZ = 6.5f;       // library's glazed south wall (courtyard-facing)
        private const float LibraryDoorZ = 9.2f;        // gallery -> library doorway centre
        private const float LibraryDoorHalf = 1.0f;     // doorway clear half-width (2.0 m wide)
        private const float CorridorArchHalfWidth = 1.4f;
        private const float CorridorArchHeight = 2.5f;
        private const float WingWallThickness = 0.22f;
        private const float GlazingSillY = 0.86f;
        private const float GlazingHeadY = 2.72f;
        private const float GlazingPierWidth = 0.36f;
        private const float CourtyardParapetHeight = 1.35f;

        // Wing light/fixture grid (shared by BuildLighting, BuildWingDressing and FluorescentFlicker lookup).
        private static readonly float[] GalleryFixtureZs = { -10f, -6f, -2f, 2f, 6f, 10f };
        private const float GalleryLightX = 26.5f;
        private const float LibraryLightX = 36.0f;
        private const float LibraryLightZ = 9.5f;
        private static readonly Vector3[] CourtyardBollards =
        {
            new Vector3(30.4f, 0.66f, 5.2f),
            new Vector3(42.3f, 0.66f, -11.5f)
        };

        // ------------------------------------------------------------------ lighting

        private static FluorescentFlicker.TubeState WingFixtureState(int index)
        {
            // Deterministic horror mix: dead south bay, two subtle flickers, the rest steady.
            if (index == 0) return FluorescentFlicker.TubeState.Dead;
            if (index == 1 || index == 4) return FluorescentFlicker.TubeState.Flicker;
            return FluorescentFlicker.TubeState.Steady;
        }

        private void BuildWingLights(Transform parent)
        {
            for (int i = 0; i < GalleryFixtureZs.Length; i++)
            {
                CreateRoomLight(parent, $"WingGalleryLight_{i}", new Vector3(GalleryLightX, 2.85f, GalleryFixtureZs[i]),
                    10.5f, 0.55f, new Color(0.86f, 0.92f, 1.0f));
            }

            // Library: warm overhead fixture + reading pool + two small desk-lamp glows.
            CreateRoomLight(parent, "WingLibraryLight", new Vector3(LibraryLightX, 2.85f, LibraryLightZ), 12f, 0.95f, new Color(1f, 0.9f, 0.78f));
            CreateRoomLight(parent, "WingLibraryReadingPool", new Vector3(36.2f, 2.55f, 9.2f), 7.5f, 1.45f, new Color(1f, 0.88f, 0.72f));
            CreateRoomLight(parent, "WingLibraryDeskLamp_A", new Vector3(33.0f, 1.12f, 9.32f), 4.5f, 0.85f, new Color(1f, 0.82f, 0.55f));
            CreateRoomLight(parent, "WingLibraryDeskLamp_B", new Vector3(39.4f, 1.12f, 9.32f), 4.5f, 0.85f, new Color(1f, 0.82f, 0.55f));

            // Courtyard bollards: warm low pools so the open yard reads at night beside the blue moonlight.
            for (int i = 0; i < CourtyardBollards.Length; i++)
            {
                CreateRoomLight(parent, $"WingCourtyardBollard_{i}", CourtyardBollards[i], 5.5f, 0.60f, new Color(1f, 0.82f, 0.60f));
            }
        }

        // ------------------------------------------------------------------ geometry

        private void BuildEastWingGeometry()
        {
            Transform wing = CreateEmpty("EastWing", worldRoot.transform, Vector3.zero, Vector3.zero).transform;

            // Floors (tops at y = 0, flush with the old school; separate courtyard paving material).
            CreatePrimitive("Gallery_Floor", PrimitiveType.Cube, wing, new Vector3(26.5f, -0.05f, 0f),
                new Vector3(4.2f, 0.1f, 25.3f), Vector3.zero, matFloor, true);
            CreatePrimitive("Library_Floor", PrimitiveType.Cube, wing, new Vector3(36.05f, -0.05f, 9.55f),
                new Vector3(15.3f, 0.1f, 6.3f), Vector3.zero, matFloor, true);
            CreatePrimitive("Courtyard_Floor", PrimitiveType.Cube, wing, new Vector3(36.05f, -0.05f, -3.05f),
                new Vector3(15.3f, 0.1f, 19.2f), Vector3.zero, matCourtyard, true);

            // Roof slabs over the gallery and library; the courtyard stays open to the sky.
            GameObject galleryCeiling = CreatePrimitive("Gallery_Ceiling", PrimitiveType.Cube, wing, new Vector3(26.5f, WallHeight + 0.05f, 0f),
                new Vector3(4.2f, 0.1f, 25.3f), Vector3.zero, matCeiling, true);
            DisableWingShadowCasting(galleryCeiling);
            GameObject libraryCeiling = CreatePrimitive("Library_Ceiling", PrimitiveType.Cube, wing, new Vector3(36.05f, WallHeight + 0.05f, 9.55f),
                new Vector3(15.3f, 0.1f, 6.3f), Vector3.zero, matCeiling, true);
            DisableWingShadowCasting(libraryCeiling);

            // Outer shell of the wing (colliders true: players stay inside the gallery/library).
            AddWallSegment(wing, "Wing_NorthWall", new Vector3(34.05f, WallHeight * 0.5f, WingNorthZ + WallThickness * 0.5f),
                new Vector3(19.3f, WallHeight, WallThickness));
            AddWallSegment(wing, "Gallery_SouthWall", new Vector3(26.5f, WallHeight * 0.5f, WingSouthZ - WallThickness * 0.5f),
                new Vector3(4.4f, WallHeight, WallThickness));
            AddWallSegment(wing, "Library_EastWall", new Vector3(WingEastX + WallThickness * 0.5f, WallHeight * 0.5f, 9.5f),
                new Vector3(WallThickness, WallHeight, 6.4f));

            // Library west wall (shared with the gallery) with the 2.0 m doorway at LibraryDoorZ.
            float doorSouth = LibraryDoorZ - LibraryDoorHalf; // 8.2
            float doorNorth = LibraryDoorZ + LibraryDoorHalf; // 10.2
            AddWallSegment(wing, "Library_WestWall_S", new Vector3(GalleryEastX, WallHeight * 0.5f, (6.4f + doorSouth) * 0.5f),
                new Vector3(WingWallThickness, WallHeight, doorSouth - 6.4f));
            AddWallSegment(wing, "Library_WestWall_N", new Vector3(GalleryEastX, WallHeight * 0.5f, (doorNorth + WingNorthZ) * 0.5f),
                new Vector3(WingWallThickness, WallHeight, WingNorthZ - doorNorth));
            AddWallSegment(wing, "Library_DoorLintel", new Vector3(GalleryEastX, 2.8f, LibraryDoorZ),
                new Vector3(WingWallThickness, 0.8f, LibraryDoorHalf * 2f), matWallLintel);

            // Glazing: gallery's courtyard-facing wall (7 large bays along Z) and the library's south
            // wall (5 large bays along X) looking straight into the courtyard and the sky.
            BuildGlazedWall(wing, "Gallery_Glazing", GalleryEastX, WingSouthZ + 0.15f, LibrarySouthZ, false, 7);
            BuildGlazedWall(wing, "Library_Glazing", LibrarySouthZ, GalleryEastX + 0.15f, WingEastX - 0.05f, true, 5);

            // Courtyard parapets (low walls so the sky and sun/moon angles are visible from every window).
            AddWallSegment(wing, "Courtyard_SouthParapet", new Vector3(36.05f, CourtyardParapetHeight * 0.5f, WingSouthZ - WallThickness * 0.5f),
                new Vector3(15.3f, CourtyardParapetHeight, WallThickness));
            AddWallSegment(wing, "Courtyard_EastParapet", new Vector3(WingEastX + WallThickness * 0.5f, CourtyardParapetHeight * 0.5f, (WingSouthZ + LibrarySouthZ) * 0.5f),
                new Vector3(WallThickness, CourtyardParapetHeight, LibrarySouthZ - WingSouthZ));
            AddWingDeco(wing, "Courtyard_SouthCoping", new Vector3(36.05f, CourtyardParapetHeight + 0.04f, WingSouthZ - WallThickness * 0.5f),
                new Vector3(15.42f, 0.08f, WallThickness + 0.12f), matWallLintel);
            AddWingDeco(wing, "Courtyard_EastCoping", new Vector3(WingEastX + WallThickness * 0.5f, CourtyardParapetHeight + 0.04f, (WingSouthZ + LibrarySouthZ) * 0.5f),
                new Vector3(WallThickness + 0.12f, 0.08f, LibrarySouthZ - WingSouthZ + 0.12f), matWallLintel);
        }

        /// <summary>
        /// Builds a framed glazed wall: collidable sill beam (blocks walking through), header beam and
        /// full-height piers, with transparent glass panes + wood mullions/transoms + sill/head caps in
        /// the clear bays (all visual only, layer 2). alongX true: wall runs along X at z = fixedCoord.
        /// </summary>
        private void BuildGlazedWall(Transform parent, string name, float fixedCoord, float start, float end, bool alongX, int bays)
        {
            float length = end - start;
            if (length <= 0.2f || bays < 1) return;
            float bayLength = length / bays;
            float mid = (start + end) * 0.5f;
            float thickness = WingWallThickness;

            Vector3 sillPos = alongX ? new Vector3(mid, GlazingSillY * 0.5f, fixedCoord) : new Vector3(fixedCoord, GlazingSillY * 0.5f, mid);
            Vector3 sillSize = alongX ? new Vector3(length, GlazingSillY, thickness) : new Vector3(thickness, GlazingSillY, length);
            CreatePrimitive($"{name}_Sill", PrimitiveType.Cube, parent, sillPos, sillSize, Vector3.zero, matWall, true);

            float headH = WallHeight - GlazingHeadY;
            Vector3 headPos = alongX ? new Vector3(mid, GlazingHeadY + headH * 0.5f, fixedCoord) : new Vector3(fixedCoord, GlazingHeadY + headH * 0.5f, mid);
            Vector3 headSize = alongX ? new Vector3(length, headH, thickness) : new Vector3(thickness, headH, length);
            CreatePrimitive($"{name}_Header", PrimitiveType.Cube, parent, headPos, headSize, Vector3.zero, matWallLintel, true);

            for (int i = 0; i <= bays; i++)
            {
                float p = start + i * bayLength;
                Vector3 pierPos = alongX ? new Vector3(p, WallHeight * 0.5f, fixedCoord) : new Vector3(fixedCoord, WallHeight * 0.5f, p);
                Vector3 pierSize = alongX ? new Vector3(GlazingPierWidth, WallHeight, thickness + 0.08f) : new Vector3(thickness + 0.08f, WallHeight, GlazingPierWidth);
                CreatePrimitive($"{name}_Pier{i}", PrimitiveType.Cube, parent, pierPos, pierSize, Vector3.zero, matWall, true);
            }

            float glassH = GlazingHeadY - GlazingSillY;
            float glassMidY = (GlazingHeadY + GlazingSillY) * 0.5f;
            float transomY = GlazingSillY + glassH * 0.62f;
            for (int i = 0; i < bays; i++)
            {
                float center = start + (i + 0.5f) * bayLength;
                float clear = bayLength - GlazingPierWidth - 0.04f;
                Vector3 glassPos = alongX ? new Vector3(center, glassMidY, fixedCoord) : new Vector3(fixedCoord, glassMidY, center);
                Vector3 glassSize = alongX ? new Vector3(clear, glassH, 0.035f) : new Vector3(0.035f, glassH, clear);
                AddWingDeco(parent, $"{name}_Glass{i}", glassPos, glassSize, matWindowGlass);

                Vector3 mullionPos = alongX ? new Vector3(center, glassMidY, fixedCoord) : new Vector3(fixedCoord, glassMidY, center);
                Vector3 mullionSize = alongX ? new Vector3(0.06f, glassH, 0.10f) : new Vector3(0.10f, glassH, 0.06f);
                AddWingDeco(parent, $"{name}_Mullion{i}", mullionPos, mullionSize, matWood);

                Vector3 transomPos = alongX ? new Vector3(center, transomY, fixedCoord) : new Vector3(fixedCoord, transomY, center);
                Vector3 transomSize = alongX ? new Vector3(clear, 0.055f, 0.10f) : new Vector3(0.10f, 0.055f, clear);
                AddWingDeco(parent, $"{name}_Transom{i}", transomPos, transomSize, matWood);
            }

            Vector3 capSillPos = alongX ? new Vector3(mid, GlazingSillY + 0.025f, fixedCoord) : new Vector3(fixedCoord, GlazingSillY + 0.025f, mid);
            Vector3 capSillSize = alongX ? new Vector3(length, 0.05f, thickness + 0.12f) : new Vector3(thickness + 0.12f, 0.05f, length);
            AddWingDeco(parent, $"{name}_SillCap", capSillPos, capSillSize, matWood);
            Vector3 capHeadPos = alongX ? new Vector3(mid, GlazingHeadY - 0.025f, fixedCoord) : new Vector3(fixedCoord, GlazingHeadY - 0.025f, mid);
            AddWingDeco(parent, $"{name}_HeadCap", capHeadPos, capSillSize, matMetal);
        }

        private static GameObject AddWingDeco(Transform parent, string name, Vector3 pos, Vector3 size, Material mat)
        {
            GameObject go = CreatePrimitive(name, PrimitiveType.Cube, parent, pos, size, Vector3.zero, mat, false);
            if (go != null) go.layer = DressLayer;
            return go;
        }

        private static void DisableWingShadowCasting(GameObject go)
        {
            if (go == null) return;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null) r.shadowCastingMode = ShadowCastingMode.Off;
        }

        // ------------------------------------------------------------------ dressing

        /// <summary>
        /// Wing dressing: trim (skirting, chair rails, crown) around the gallery and library, ceiling
        /// fluorescent fixtures (wired to the wing lights), library furniture from the Grab3D FBX pack,
        /// the LIBRARY doorway frame + plaque and courtyard paving joints, planters, trees, benches,
        /// bollards and dry fountain. All primitives are visual-only layer-2 (DressBox); only the library
        /// furniture uses colliders so a player exploring the new room cannot walk through the shelves.
        /// </summary>
        private void BuildWingDressing(Transform dressing, Transform fixtures)
        {
            Transform wing = DressEmptyRoot(dressing, "EastWing");
            Transform gallery = DressEmptyRoot(wing, "Gallery");
            Transform library = DressEmptyRoot(wing, "Library");
            Transform courtyard = DressEmptyRoot(wing, "Courtyard");

            // ---- Wing ceiling fixtures (lamps already exist at matching 2.85 grid positions).
            for (int i = 0; i < GalleryFixtureZs.Length; i++)
            {
                DressFixture(fixtures, $"Fixture_Gallery_{i}", new Vector3(GalleryLightX, 2.85f, GalleryFixtureZs[i]), WingFixtureState(i));
            }
            DressFixture(fixtures, "Fixture_Library_0", new Vector3(LibraryLightX, 2.85f, LibraryLightZ), FluorescentFlicker.TubeState.Steady);

            BuildGalleryDressing(gallery);
            BuildLibraryDressing(library, gallery);
            BuildCourtyardDressing(courtyard);
        }

        private void BuildGalleryDressing(Transform gallery)
        {
            // Wall inner faces (old east wall outer face / glazing inner face / wing end walls).
            float westFace = OuterEastX + WallThickness * 0.5f + 0.015f;      // 24.615
            float eastFace = GalleryEastX - WingWallThickness * 0.5f - 0.015f; // 28.375
            float railY = 1.245f;
            float crownY = WallHeight - 0.05f;
            float northInner = WingNorthZ - 0.1f - 0.015f;   // 12.385
            float southInner = WingSouthZ + 0.1f + 0.015f;   // -12.385
            float doorSouth = LibraryDoorZ - LibraryDoorHalf;
            float doorNorth = LibraryDoorZ + LibraryDoorHalf;

            // West wall (old OuterEast outer face): skirting / chair rail / crown split around the corridor arch.
            float[] westSegCenter = { (-12.35f + -CorridorArchHalfWidth) * 0.5f, (CorridorArchHalfWidth + 12.35f) * 0.5f };
            float westSegLen = 12.35f - CorridorArchHalfWidth;
            for (int i = 0; i < 2; i++)
            {
                string tag = i == 0 ? "S" : "N";
                DressSkirting(gallery, $"WingSkirt_GalleryW_{tag}", westFace, westSegCenter[i], westSegLen, false);
                DressBox(gallery, $"WingRail_GalleryW_{tag}", westFace + 0.005f, railY, westSegCenter[i], 0.05f, 0.05f, westSegLen, matWainscot);
                DressBox(gallery, $"WingCrown_GalleryW_{tag}", westFace + 0.01f, crownY, westSegCenter[i], 0.05f, 0.05f, westSegLen, matWallLintel);
            }

            // East glazing wall inner face (continuous run south of the library wall).
            float glazingLen = LibrarySouthZ - 0.35f - (WingSouthZ + 0.15f);
            float glazingCenter = (WingSouthZ + 0.15f + LibrarySouthZ - 0.35f) * 0.5f;
            DressSkirting(gallery, "WingSkirt_GalleryE", eastFace, glazingCenter, glazingLen, false);
            DressBox(gallery, "WingRail_GalleryE", eastFace - 0.005f, railY, glazingCenter, 0.05f, 0.05f, glazingLen, matWainscot);
            DressBox(gallery, "WingCrown_GalleryE", eastFace - 0.01f, crownY, glazingCenter, 0.05f, 0.05f, glazingLen, matWallLintel);

            // Library west wall gallery-side segments either side of the doorway.
            float segS = doorSouth - 6.6f;
            float segN = 12.35f - doorNorth;
            DressSkirting(gallery, "WingSkirt_GalleryLibW_S", eastFace, (6.6f + doorSouth) * 0.5f, segS, false);
            DressSkirting(gallery, "WingSkirt_GalleryLibW_N", eastFace, (doorNorth + 12.35f) * 0.5f, segN, false);
            DressBox(gallery, "WingRail_GalleryLibW_S", eastFace - 0.005f, railY, (6.6f + doorSouth) * 0.5f, 0.05f, 0.05f, segS, matWainscot);
            DressBox(gallery, "WingRail_GalleryLibW_N", eastFace - 0.005f, railY, (doorNorth + 12.35f) * 0.5f, 0.05f, 0.05f, segN, matWainscot);

            // Gallery north and south end walls.
            float endLen = 28.5f - 24.6f;
            float endCenter = (24.6f + 28.5f) * 0.5f;
            DressSkirting(gallery, "WingSkirt_GalleryN", endCenter, northInner, endLen, true);
            DressSkirting(gallery, "WingSkirt_GalleryS", endCenter, southInner, endLen, true);
            DressBox(gallery, "WingRail_GalleryN", endCenter, railY, northInner - 0.005f, endLen, 0.05f, 0.05f, matWainscot);
            DressBox(gallery, "WingRail_GalleryS", endCenter, railY, southInner + 0.005f, endLen, 0.05f, 0.05f, matWainscot);
            DressBox(gallery, "WingCrown_GalleryN", endCenter, crownY, northInner - 0.01f, endLen, 0.05f, 0.05f, matWallLintel);
            DressBox(gallery, "WingCrown_GalleryS", endCenter, crownY, southInner + 0.01f, endLen, 0.05f, 0.05f, matWallLintel);

            // Gallery -> Library doorway frame, threshold and plaque (plaque faces the gallery, -X).
            DressBox(gallery, "WingDoorFrame_S", GalleryEastX, 1.2f, doorSouth - 0.06f, 0.34f, 2.40f, 0.12f, matWood);
            DressBox(gallery, "WingDoorFrame_N", GalleryEastX, 1.2f, doorNorth + 0.06f, 0.34f, 2.40f, 0.12f, matWood);
            DressBox(gallery, "WingDoorFrame_Header", GalleryEastX, 2.46f, LibraryDoorZ, 0.34f, 0.12f, LibraryDoorHalf * 2f + 0.24f, matWood);
            DressBox(gallery, "WingDoorThreshold", GalleryEastX, 0.015f, LibraryDoorZ, 0.34f, 0.03f, LibraryDoorHalf * 2f, matMetal);
            DressRoomSign(gallery, "Sign_Library_Gallery", "LIBRARY", new Vector3(GalleryEastX - 0.14f, 2.88f, LibraryDoorZ), 90f, matAccent[0]);
        }

        private void BuildLibraryDressing(Transform library, Transform gallery)
        {
            float railY = 1.245f;
            float crownY = WallHeight - 0.05f;
            float northInner = WingNorthZ - 0.1f - 0.015f;       // 12.385
            float eastInner = WingEastX - 0.1f - 0.015f;         // 43.385
            float southInner = LibrarySouthZ + 0.11f + 0.015f;   // 6.625 (library side of the glazed wall)
            float westInner = GalleryEastX + WingWallThickness * 0.5f + 0.015f; // 28.625
            float doorSouth = LibraryDoorZ - LibraryDoorHalf;
            float doorNorth = LibraryDoorZ + LibraryDoorHalf;

            // Skirting / chair rail / crown around all four library walls (west wall split at the doorway).
            float libWidth = 43.35f - 28.65f;
            float libCenterX = (28.65f + 43.35f) * 0.5f;
            DressSkirting(library, "WingSkirt_LibraryN", libCenterX, northInner, libWidth, true);
            DressSkirting(library, "WingSkirt_LibraryS", libCenterX, southInner, libWidth, true);
            DressSkirting(library, "WingSkirt_LibraryE", eastInner, 9.5f, 5.7f, false);
            float westSegS = doorSouth - 6.55f;
            float westSegN = 12.35f - doorNorth;
            DressSkirting(library, "WingSkirt_LibraryW_S", westInner, (6.55f + doorSouth) * 0.5f, westSegS, false);
            DressSkirting(library, "WingSkirt_LibraryW_N", westInner, (doorNorth + 12.35f) * 0.5f, westSegN, false);

            DressBox(library, "WingRail_LibraryN", libCenterX, railY, northInner - 0.005f, libWidth, 0.05f, 0.05f, matWainscot);
            DressBox(library, "WingRail_LibraryS", libCenterX, railY, southInner + 0.005f, libWidth, 0.05f, 0.05f, matWainscot);
            DressBox(library, "WingRail_LibraryE", eastInner - 0.005f, railY, 9.5f, 0.05f, 0.05f, 5.7f, matWainscot);
            DressBox(library, "WingRail_LibraryW_S", westInner + 0.005f, railY, (6.55f + doorSouth) * 0.5f, 0.05f, 0.05f, westSegS, matWainscot);
            DressBox(library, "WingRail_LibraryW_N", westInner + 0.005f, railY, (doorNorth + 12.35f) * 0.5f, 0.05f, 0.05f, westSegN, matWainscot);

            DressBox(library, "WingCrown_LibraryN", libCenterX, crownY, northInner - 0.01f, libWidth + 0.2f, 0.05f, 0.05f, matWallLintel);
            DressBox(library, "WingCrown_LibraryS", libCenterX, crownY, southInner + 0.01f, libWidth + 0.2f, 0.05f, 0.05f, matWallLintel);
            DressBox(library, "WingCrown_LibraryE", eastInner - 0.01f, crownY, 9.5f, 0.05f, 0.05f, 5.8f, matWallLintel);
            DressBox(library, "WingCrown_LibraryW_S", westInner + 0.01f, crownY, (6.55f + doorSouth) * 0.5f, 0.05f, 0.05f, westSegS, matWallLintel);
            DressBox(library, "WingCrown_LibraryW_N", westInner + 0.01f, crownY, (doorNorth + 12.35f) * 0.5f, 0.05f, 0.05f, westSegN, matWallLintel);

            // Library doorway frame on the library side too, so both faces read framed.
            DressBox(library, "WingDoorFrame_LibS", GalleryEastX, 1.2f, doorSouth - 0.06f, 0.34f, 2.40f, 0.12f, matWood);
            DressBox(library, "WingDoorFrame_LibN", GalleryEastX, 1.2f, doorNorth + 0.06f, 0.34f, 2.40f, 0.12f, matWood);
            DressRoomSign(library, "Sign_Library_Room", "LIBRARY", new Vector3(GalleryEastX + 0.14f, 2.88f, LibraryDoorZ), 270f, matAccent[0]);

            // Notice board + potted plant on the east side.
            DressNoticeBoard(library, "Board_0", new Vector3(43.37f, 1.72f, 9.5f), 270f, matAccent[0]);
            DressBuildPottedPlant(library, "Pot_0", new Vector3(42.85f, 0f, 11.85f));

            // Grab3D furnishings: six bookshelves along the north wall, two study tables with chairs.
            float[] shelfXs = { 30.0f, 31.05f, 32.1f, 38.2f, 39.25f, 40.3f };
            for (int i = 0; i < shelfXs.Length; i++)
            {
                PlacePropModel("bookshelf", library, new Vector3(shelfXs[i], 0f, 12.2f), 180f, 1.8f, true);
            }

            float[] tableXs = { 33.0f, 39.4f };
            for (int i = 0; i < tableXs.Length; i++)
            {
                float tx = tableXs[i];
                PlacePropModel("cafeteria-table", library, new Vector3(tx, 0f, 9.6f), 0f, 0.76f, true);
                // Desk lamp: metal base + stem, warm emissive shade (matches WingLibraryDeskLamp light).
                DressBox(library, $"DeskLamp_Base_{i}", tx, 0.785f, 9.25f, 0.16f, 0.04f, 0.16f, matMetal);
                DressBox(library, $"DeskLamp_Stem_{i}", tx, 0.92f, 9.25f, 0.035f, 0.28f, 0.035f, matMetal);
                DressBox(library, $"DeskLamp_Shade_{i}", tx, 1.07f, 9.25f, 0.24f, 0.09f, 0.16f, matFixture);
                // Chairs on both long sides of each table.
                PlacePropModel("stackable-school-chair", library, new Vector3(tx - 0.8f, 0f, 8.82f), 0f, 0.82f, true);
                PlacePropModel("stackable-school-chair", library, new Vector3(tx + 0.8f, 0f, 8.82f), 0f, 0.82f, true);
                PlacePropModel("stackable-school-chair", library, new Vector3(tx - 0.8f, 0f, 10.38f), 180f, 0.82f, true);
                PlacePropModel("stackable-school-chair", library, new Vector3(tx + 0.8f, 0f, 10.38f), 180f, 0.82f, true);
            }
        }

        private void BuildCourtyardDressing(Transform courtyard)
        {
            // Paving joints: thin dark strips laid over the courtyard paving for scale and damp-flagstone rhythm.
            float[] jointXs = { 31.3f, 34.8f, 38.3f, 41.8f };
            for (int i = 0; i < jointXs.Length; i++)
            {
                DressBox(courtyard, $"CourtyardJoint_Z{i}", jointXs[i], 0.008f, -3.0f, 0.05f, 0.012f, 18.4f, matBaseboard);
            }
            float[] jointZs = { -10.2f, -6.4f, -2.6f, 1.2f, 5.0f };
            for (int i = 0; i < jointZs.Length; i++)
            {
                DressBox(courtyard, $"CourtyardJoint_X{i}", 36.0f, 0.008f, jointZs[i], 14.3f, 0.012f, 0.05f, matBaseboard);
            }

            // Dry fountain focal point in the middle of the courtyard (visual only).
            DressDeco(courtyard, "Fountain_Basin", PrimitiveType.Cylinder, new Vector3(36.0f, 0.18f, -3.0f), new Vector3(2.7f, 0.18f, 2.7f), Vector3.zero, matWall);
            DressDeco(courtyard, "Fountain_Water", PrimitiveType.Cylinder, new Vector3(36.0f, 0.35f, -3.0f), new Vector3(2.35f, 0.02f, 2.35f), Vector3.zero, matNightGlass);
            DressDeco(courtyard, "Fountain_Pedestal", PrimitiveType.Cylinder, new Vector3(36.0f, 0.62f, -3.0f), new Vector3(0.46f, 0.30f, 0.46f), Vector3.zero, matWall);
            DressDeco(courtyard, "Fountain_Bowl", PrimitiveType.Cylinder, new Vector3(36.0f, 1.02f, -3.0f), new Vector3(1.15f, 0.12f, 1.15f), Vector3.zero, matWall);
            DressDeco(courtyard, "Fountain_Spout", PrimitiveType.Cylinder, new Vector3(36.0f, 1.30f, -3.0f), new Vector3(0.18f, 0.20f, 0.18f), Vector3.zero, matMetal);

            // Planters with low-poly trees (cast long courtyard shadows at the low morning/dusk sun angles).
            EnsureLowPolyTreePrefab();
            float[] treeXs = { 31.6f, 41.2f };
            float[] treeZs = { -10.0f, -10.0f };
            for (int i = 0; i < treeXs.Length; i++)
            {
                DressBox(courtyard, $"Planter_{i}", treeXs[i], 0.24f, treeZs[i], 1.7f, 0.48f, 1.7f, matBaseboard);
                DressBox(courtyard, $"PlanterSoil_{i}", treeXs[i], 0.49f, treeZs[i], 1.46f, 0.04f, 1.46f, matWood);
                PlacePropModel("low-poly-tree", courtyard, new Vector3(treeXs[i], 0f, treeZs[i]), 20f + i * 35f, 3.2f, false);
            }

            // Benches against the parapets and below the library glazing.
            DressBuildBench(courtyard, "Bench_0", new Vector3(34.2f, 0f, -11.5f), 0f, 1.8f, matWood);
            DressBuildBench(courtyard, "Bench_1", new Vector3(42.35f, 0f, -2.6f), 90f, 1.8f, matWood);
            DressBuildBench(courtyard, "Bench_2", new Vector3(38.6f, 0f, 5.65f), 180f, 1.8f, matWood);

            // Potted plants in the north-west and north-east courtyard corners.
            DressBuildPottedPlant(courtyard, "Pot_0", new Vector3(29.45f, 0f, 5.35f));
            DressBuildPottedPlant(courtyard, "Pot_1", new Vector3(42.8f, 0f, 5.35f));

            // Bollard lamps (point lights are built in BuildWingLights at the matching positions).
            for (int i = 0; i < CourtyardBollards.Length; i++)
            {
                Vector3 b = CourtyardBollards[i];
                DressBox(courtyard, $"Bollard_{i}_Post", b.x, 0.31f, b.z, 0.12f, 0.62f, 0.12f, matMetal);
                DressBox(courtyard, $"Bollard_{i}_Lamp", b.x, b.y, b.z, 0.17f, 0.16f, 0.17f, matFixture);
                DressBox(courtyard, $"Bollard_{i}_Cap", b.x, b.y + 0.11f, b.z, 0.21f, 0.05f, 0.21f, matMetal);
            }
        }
    }
}
