using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Compact "current room" readout under the day panel. Classification is pure XZ bounds math
    /// mirroring the layout constants in Assets/Editor/InfectedSceneBuilder.World.cs — no physics,
    /// no raycasts. UGUI text is rebuilt only when the displayed state changes.
    /// </summary>
    public class ZoneHud : MonoBehaviour
    {
        // Layout constants — mirror InfectedSceneBuilder.World.cs: corridor z -2..2, rooms out to +-14.5,
        // outer x -19.5..24.5, partitions at -7.5 / 3.5 / 13.5. Update both files together if the map moves.
        private const float CorridorNorthZ = 2f;
        private const float CorridorSouthZ = -2f;
        private const float OuterNorthZ = 14.5f;
        private const float OuterSouthZ = -14.5f;
        private const float OuterWestX = -19.5f;
        private const float OuterEastX = 24.5f;
        private static readonly float[] PartitionXs = { -7.5f, 3.5f, 13.5f };

        private const int ZoneOutside = -1;
        private const int ZoneCorridor = 0;
        private const int ZoneNorthBase = 1;   // 1..4, west -> east
        private const int ZoneSouthBase = 5;   // 5..8, west -> east
        public const int ZoneCount = 9;

        private static readonly string[] ZoneNames =
        {
            "CORRIDOR",
            "MAIN HALL", "CLASSROOM A", "SCIENCE LAB", "GREENHOUSE",
            "CAFETERIA", "COMPUTER ROOM", "DORMITORY", "MAINTENANCE"
        };

        private const string VentPrefix = "VENT: ";
        private static readonly Color PanelColor = new Color(0.04f, 0.05f, 0.07f, 0.72f);
        private static readonly Color VentColor = new Color(0.78f, 0.55f, 1f, 1f); // same tint CrosshairHud uses for the vent dot

        [Header("Scene references (auto-resolved if empty)")]
        [SerializeField] private PlayerState player;
        [SerializeField] private PlayerVentController ventController;

        [Header("Optional UI references (auto-built if empty)")]
        [SerializeField] private GameObject zonePanel;
        [SerializeField] private Text zoneText;

        private bool built;
        private PlayerState cachedPlayer;
        private Transform cachedTransform;
        private bool panelVisible = true;
        private bool hasShownState;
        private int shownZone;
        private int shownVentNodeId;
        private bool shownExiled;

        /// <summary>
        /// Existing serialized scenes carry HUD_Root with DayCycleHud but no ZoneHud component.
        /// Attach one on scene load when absent so the panel works without editing the scene asset.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void BootstrapOnLegacyScenes()
        {
            DayCycleHud[] huds = FindObjectsOfType<DayCycleHud>(true);
            if (huds == null || huds.Length == 0) return;

            ZoneHud[] existingZones = FindObjectsOfType<ZoneHud>(true);
            if (existingZones != null && existingZones.Length > 0) return;

            for (int i = 0; i < huds.Length; i++)
            {
                if (huds[i] == null) continue;
                huds[i].gameObject.AddComponent<ZoneHud>();
                return;
            }
        }

        private void Awake()
        {
            EnsureBuilt();
        }

        private void EnsureBuilt()
        {
            if (built) return;

            Transform root = RuntimeUi.GetOrCreateUiRoot(this, "HUDCanvas", 0);

            if (zonePanel == null)
            {
                Transform existing = root.Find("ZonePanel");
                if (existing != null)
                {
                    zonePanel = existing.gameObject;
                }
                else
                {
                    Image panel = RuntimeUi.CreateImage(root, "ZonePanel", PanelColor);
                    // Top-left stack: sits 6 px under DayPanel (26,-22, 360x124).
                    RuntimeUi.Place(panel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                        new Vector2(26f, -152f), new Vector2(360f, 42f));
                    zonePanel = panel.gameObject;
                }
            }

            Image panelImage = zonePanel.GetComponent<Image>();
            if (panelImage != null) panelImage.raycastTarget = false;

            if (zonePanel.transform.Find("ZoneCaption") == null)
            {
                RuntimeUi.CreateText(zonePanel.transform, "ZoneCaption", "LOCATION", 12, RuntimeUi.TextMuted,
                    TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(18f, -1f), new Vector2(74f, 40f), FontStyle.Bold);
            }

            if (zoneText == null)
            {
                Transform existingText = zonePanel.transform.Find("ZoneText");
                if (existingText != null) zoneText = existingText.GetComponent<Text>();
                if (zoneText == null)
                {
                    zoneText = RuntimeUi.CreateText(zonePanel.transform, "ZoneText", "MAIN HALL", 20, RuntimeUi.TextPrimary,
                        TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                        new Vector2(96f, -1f), new Vector2(248f, 40f), FontStyle.Bold);
                }
            }

            if (zoneText != null) zoneText.raycastTarget = false;

            built = zonePanel != null && zoneText != null;
        }

        private void ResolveReferences()
        {
            if (player == null) player = PlayerState.LocalPlayer;

            if (player != cachedPlayer)
            {
                cachedPlayer = player;
                cachedTransform = player != null ? player.transform : null;
                ventController = null; // re-bind to whichever player is now local
                hasShownState = false;
            }

            if (ventController == null && player != null)
            {
                ventController = player.GetComponent<PlayerVentController>();
            }
        }

        /// <summary>Maps a world XZ point to a zone id: -1 outside, 0 corridor, 1..4 north (west to east), 5..8 south.</summary>
        public static int Classify(float x, float z)
        {
            if (float.IsNaN(x) || float.IsNaN(z)) return ZoneOutside;
            if (x < OuterWestX || x > OuterEastX || z < OuterSouthZ || z > OuterNorthZ) return ZoneOutside;

            int column = 0;
            while (column < PartitionXs.Length && x >= PartitionXs[column]) column++;

            if (z > CorridorNorthZ) return ZoneNorthBase + column;
            if (z < CorridorSouthZ) return ZoneSouthBase + column;
            return ZoneCorridor;
        }

        /// <summary>Display label for a zone id (vent prefix optional). Returns an empty string for outside/unknown ids.</summary>
        public static string GetZoneLabel(int zone, bool inVent)
        {
            if (zone < 0 || zone >= ZoneNames.Length) return string.Empty;
            return inVent ? VentPrefix + ZoneNames[zone] : ZoneNames[zone];
        }

        private void LateUpdate()
        {
            EnsureBuilt();
            if (!built) return;

            ResolveReferences();

            bool hidden = false;
            int zone = ZoneOutside;
            VentNode ventNode = null;
            bool exiled = false;

            if (player == null || cachedTransform == null)
            {
                hidden = true;
            }
            else
            {
                GameManager gm = GameManager.Instance;
                if (gm != null && gm.IsRoundOver)
                {
                    hidden = true;
                }
                else
                {
                    exiled = player.Role == PlayerRole.Exiled;

                    if (ventController != null && ventController.IsInVent)
                    {
                        VentNode focus = ventController.VentFocusNode;
                        if (focus != null)
                        {
                            Vector3 nodePos = focus.transform.position;
                            int nodeZone = Classify(nodePos.x, nodePos.z);
                            if (nodeZone >= 0)
                            {
                                ventNode = focus;
                                zone = nodeZone;
                            }
                        }
                    }

                    if (ventNode == null)
                    {
                        Vector3 pos = cachedTransform.position;
                        zone = Classify(pos.x, pos.z);
                    }

                    if (zone < 0) hidden = true;
                }
            }

            if (hidden)
            {
                if (panelVisible)
                {
                    panelVisible = false;
                    zonePanel.SetActive(false);
                }
                return;
            }

            if (!panelVisible)
            {
                panelVisible = true;
                zonePanel.SetActive(true);
            }

            int ventNodeId = ventNode != null ? ventNode.GetInstanceID() : 0;
            if (hasShownState && zone == shownZone && ventNodeId == shownVentNodeId && exiled == shownExiled)
                return;

            hasShownState = true;
            shownZone = zone;
            shownVentNodeId = ventNodeId;
            shownExiled = exiled;

            bool inVent = ventNode != null;
            zoneText.text = inVent ? VentPrefix + ZoneNames[zone] : ZoneNames[zone];
            zoneText.fontSize = inVent ? 18 : 20;
            zoneText.color = inVent ? VentColor : (exiled ? RuntimeUi.TextMuted : RuntimeUi.TextPrimary);
        }
    }
}
