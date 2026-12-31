using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace Infected.EditorTools
{
    /// <summary>
    /// School-side opening flow: six FirstTaskStations (one per deployment room) and the RoundFlowDirector
    /// that teleports the roster into separate rooms, hands out the first tasks and reveals the infected.
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        private static readonly Vector3[] FirstTaskStationPositions =
        {
            new Vector3(-13.5f, 0f, 6.6f),   // 0 local player — Main Hall
            new Vector3(-2f, 0f, 12.2f),     // 1 bot_1 — Classroom A
            new Vector3(8.5f, 0f, 6.4f),     // 2 bot_2 — Science Lab
            new Vector3(19f, 0f, 6.6f),      // 3 bot_3 — Greenhouse
            new Vector3(19f, 0f, -6.8f),     // 4 bot_4 — Maintenance
            new Vector3(-2f, 0f, -6.6f)      // 5 bot_5 — Computer Room
        };

        private static readonly float[] FirstTaskStationYaws = { 0f, 180f, 180f, 180f, 0f, 0f };

        private static readonly Vector3[] FirstTaskSpawnPositions =
        {
            new Vector3(-13.5f, 0.05f, 9f),
            new Vector3(-2f, 0.05f, 10.2f),
            new Vector3(8.5f, 0.05f, 4.6f),
            new Vector3(19f, 0.05f, 4.8f),
            new Vector3(19f, 0.05f, -5.0f),
            new Vector3(-2f, 0.05f, -4.8f)
        };

        private static readonly float[] FirstTaskSpawnYaws = { 180f, 0f, 0f, 0f, 180f, 180f };

        private static readonly string[] FirstTaskStationTitles =
        {
            "CHECK IN TERMINAL", "ROLL CALL BOARD", "SAMPLE LOG",
            "WATER THE SEEDLINGS", "RESET BREAKER", "BOOT THE TERMINAL"
        };

        private static readonly string[] FirstTaskRoomNames =
        {
            "MAIN HALL", "CLASSROOM A", "SCIENCE LAB", "GREENHOUSE", "MAINTENANCE", "COMPUTER ROOM"
        };

        private static readonly int[] FirstTaskRoomIndices = { 0, 1, 2, 3, 7, 5 };

        private Material matFirstTaskGlow;
        private Material matFirstTaskDone;
        private Material matFirstTaskScreen;

        private void BuildRoundFlow()
        {
            matFirstTaskGlow = MakeMaterial("FirstTaskGlow", new Color(0.95f, 0.6f, 0.2f), new Color(1f, 0.55f, 0.15f) * 0.9f, 0.3f);
            matFirstTaskDone = MakeMaterial("FirstTaskDone", new Color(0.2f, 0.85f, 0.45f), new Color(0.2f, 1f, 0.5f) * 1.1f, 0.3f);
            // Dim terminal glass: readable panel instead of a bloomed white slab under the corridor lights.
            matFirstTaskScreen = MakeMaterial("FirstTaskScreen", new Color(0.04f, 0.06f, 0.08f), new Color(0.85f, 0.45f, 0.12f) * 0.28f, 0.2f);

            GameObject stationsRoot = new GameObject("FirstTaskStations");
            FirstTaskStation[] stations = new FirstTaskStation[FirstTaskStationPositions.Length];

            for (int i = 0; i < FirstTaskStationPositions.Length; i++)
            {
                stations[i] = BuildFirstTaskStation(stationsRoot.transform, i);
            }

            GameObject flowGo = new GameObject("RoundFlowDirector");
            flowGo.transform.SetParent(managersRoot.transform, false);
            RoundFlowDirector director = flowGo.AddComponent<RoundFlowDirector>();
            SetRef(director, "gameManager", gameManager);
            SetRef(director, "dayCycle", dayCycle);
            SetRef(director, "controlLock", playerControlLock);
            SetObjectList(director, "firstTaskStations", stations);
            SetVector3Array(director, "spawnPositions", FirstTaskSpawnPositions);
            SetFloatArray(director, "spawnYaws", FirstTaskSpawnYaws);
            SetStringArray(director, "roomNames", FirstTaskRoomNames);
            SetFloat(director, "deploySeconds", 2.4f);
        }

        private FirstTaskStation BuildFirstTaskStation(Transform parent, int index)
        {
            Vector3 position = FirstTaskStationPositions[index];
            float yaw = FirstTaskStationYaws[index];
            int playerId = index;
            string roomName = FirstTaskRoomNames[index];
            Material accent = matAccent[Mathf.Clamp(FirstTaskRoomIndices[index], 0, matAccent.Length - 1)];

            GameObject root = CreateEmpty($"FirstTaskStation_{playerId}_{roomName.Replace(' ', '_')}", parent, position, new Vector3(0f, yaw, 0f));
            // Tall hit box: the ray from a standing eye (y ~1.65) must land on the terminal at spawn yaw 180.
            BoxCollider box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1.05f, 0f);
            box.size = new Vector3(1.15f, 2.0f, 0.72f);

            Transform t = root.transform;
            CreatePrimitive("Pedestal", PrimitiveType.Cube, t, new Vector3(0f, 0.45f, 0f),
                new Vector3(0.9f, 0.9f, 0.5f), Vector3.zero, matTaskBody, false);
            CreatePrimitive("Top", PrimitiveType.Cube, t, new Vector3(0f, 0.92f, 0f),
                new Vector3(1.0f, 0.06f, 0.58f), Vector3.zero, matMetal, false);
            CreatePrimitive("ScreenHousing", PrimitiveType.Cube, t, new Vector3(0f, 1.22f, 0.2f),
                new Vector3(0.74f, 0.46f, 0.08f), new Vector3(-16f, 0f, 0f), matTaskBody, false);
            CreatePrimitive("Screen", PrimitiveType.Cube, t, new Vector3(0f, 1.23f, 0.245f),
                new Vector3(0.62f, 0.34f, 0.02f), new Vector3(-16f, 0f, 0f), matFirstTaskScreen, false);
            CreatePrimitive("ScreenTrim", PrimitiveType.Cube, t, new Vector3(0f, 1.42f, 0.25f),
                new Vector3(0.62f, 0.035f, 0.025f), new Vector3(-16f, 0f, 0f), accent, false);

            GameObject pendingVisual = CreateEmpty("PendingBeacon", t, new Vector3(0f, 1.62f, 0f), Vector3.zero);
            CreatePrimitive("Orb", PrimitiveType.Sphere, pendingVisual.transform, Vector3.zero,
                new Vector3(0.2f, 0.2f, 0.2f), Vector3.zero, matFirstTaskGlow, false);
            // Offset forward of the screen: on-axis the point light mirrored into a white specular slab.
            GameObject pendingLightGo = CreateEmpty("Glow", pendingVisual.transform, new Vector3(0.35f, 0.2f, 0.4f), Vector3.zero);
            Light pendingLight = pendingLightGo.AddComponent<Light>();
            pendingLight.type = LightType.Point;
            pendingLight.color = new Color(1f, 0.6f, 0.2f);
            pendingLight.intensity = 0.9f;
            pendingLight.range = 3.2f;
            pendingLight.shadows = LightShadows.None;

            GameObject completedVisual = CreateEmpty("CompletedBeacon", t, new Vector3(0f, 1.62f, 0f), Vector3.zero);
            CreatePrimitive("Orb", PrimitiveType.Sphere, completedVisual.transform, Vector3.zero,
                new Vector3(0.2f, 0.2f, 0.2f), Vector3.zero, matFirstTaskDone, false);
            completedVisual.SetActive(false);

            Transform usePoint = CreateEmpty("UsePoint", t, new Vector3(0f, 0.05f, 1.5f), Vector3.zero).transform;
            Transform lookPoint = CreateEmpty("LookPoint", t, new Vector3(0f, 1.1f, 0f), Vector3.zero).transform;

            FirstTaskStation station = root.AddComponent<FirstTaskStation>();
            SetString(station, "stationId", $"first_task_{playerId}");
            SetInt(station, "assignedPlayerId", playerId);
            SetString(station, "title", FirstTaskStationTitles[index]);
            SetString(station, "roomName", roomName);
            SetFloat(station, "holdDuration", 1.8f);
            SetRef(station, "pendingVisual", pendingVisual);
            SetRef(station, "completedVisual", completedVisual);
            SetRef(station, "usePoint", usePoint);
            SetRef(station, "lookPoint", lookPoint);
            return station;
        }

        private static void SetStringArray(Object target, string propertyName, string[] values)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null || !prop.isArray)
            {
                Debug.LogError($"[InfectedSceneBuilder] {target.GetType().Name} has no array property '{propertyName}'.");
                return;
            }
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                prop.GetArrayElementAtIndex(i).stringValue = values[i];
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        // ------------------------------------------------------------------ Validation

        private static int ValidateRoundFlow()
        {
            int errors = 0;
            RoundFlowDirector director = Object.FindObjectOfType<RoundFlowDirector>(true);
            if (director == null)
            {
                Debug.LogError("[InfectedSceneBuilder] RoundFlowDirector missing from the school scene.");
                return 1;
            }

            errors += ValidateRef(director, "gameManager");
            errors += ValidateRef(director, "dayCycle");
            errors += ValidateRef(director, "controlLock");
            errors += ValidateArrayMin(director, "firstTaskStations", 6);
            errors += ValidateArrayMin(director, "spawnPositions", 6);
            errors += ValidateArrayMin(director, "spawnYaws", 6);
            errors += ValidateArrayMin(director, "roomNames", 6);

            FirstTaskStation[] stations = Object.FindObjectsOfType<FirstTaskStation>(true);
            if (stations.Length != 6)
            {
                Debug.LogError($"[InfectedSceneBuilder] Expected 6 FirstTaskStations, found {stations.Length}.");
                errors++;
            }

            HashSet<int> ids = new HashSet<int>();
            foreach (FirstTaskStation station in stations)
            {
                errors += ValidateRef(station, "usePoint");
                errors += ValidateRef(station, "lookPoint");
                errors += ValidateRef(station, "pendingVisual");
                errors += ValidateRef(station, "completedVisual");
                errors += ValidateNonEmptyString(station, "title");
                errors += ValidateNonEmptyString(station, "roomName");
                errors += ValidatePositiveFloat(station, "holdDuration");

                int id = station.AssignedPlayerId;
                if (id < 0 || id > 5 || !ids.Add(id))
                {
                    Debug.LogError($"[InfectedSceneBuilder] FirstTaskStation '{station.name}' has invalid or duplicate assignedPlayerId {id}.");
                    errors++;
                }
                else
                {
                    int stationRoom = InfectedMapLayout.RoomFromPoint(station.transform.position);
                    int spawnRoom = InfectedMapLayout.RoomFromPoint(FirstTaskSpawnPositions[id]);
                    if (stationRoom != spawnRoom)
                    {
                        Debug.LogError($"[InfectedSceneBuilder] FirstTaskStation '{station.name}' room {stationRoom} does not match spawn room {spawnRoom}.");
                        errors++;
                    }
                    if (!InfectedMapLayout.IsWalkable(FirstTaskSpawnPositions[id]))
                    {
                        Debug.LogError($"[InfectedSceneBuilder] First-task spawn for player {id} at {FirstTaskSpawnPositions[id]} is not walkable.");
                        errors++;
                    }
                }
            }

            Debug.Log($"[InfectedSceneBuilder] RoundFlow validation — stations: {stations.Length}, spawns: {FirstTaskSpawnPositions.Length}, errors so far: {errors}.");
            return errors;
        }
    }
}
