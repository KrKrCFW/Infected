using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Infected.Networking
{
    /// <summary>
    /// State replication + networked lobby/scene driver for a Netcode for GameObjects session.
    /// Server/host authoritative; created at runtime by <see cref="NetcodeSessionBootstrap"/> and completely
    /// inert when no network session is active (single-player never instantiates it).
    ///
    /// Channels (all NGO named messages, JSON POCO frames):
    ///  - Roster: clientId -> stable playerId (host 0, clients 1..maxPlayers-1), displayName, joined/left.
    ///  - Moves: bounded 15 Hz upload from clients -> host merge -> 15 Hz broadcast to clients; remote avatars
    ///    interpolate locally.
    ///  - Core state: role, infectionRisk, weakness, tasksCompleted/tasksRequired + completed station ids.
    ///  - Phase: host DayCycleManager (day/phase/remaining) mirrored to client replicas.
    ///  - Lobby: preference, countdown start/cancel/remaining, joined count, shared SchoolPrototype load.
    /// </summary>
    public sealed class NetcodeStateSync : MonoBehaviour
    {
        public const int MaxRosterPlayers = 10;
        private const float MoveSendInterval = 1f / 15f;
        private const float CoreSendInterval = 0.25f;
        private const float PhaseSendInterval = 0.25f;
        private const int MaxNameLength = 24;

        public static NetcodeStateSync Instance { get; private set; }
        public static bool IsClientReplica => Instance != null && !Instance.serverRole;
        public static bool IsHostAuthority => Instance != null && Instance.serverRole;
        public static bool Active => Instance != null;

        private NetworkManager networkManager;
        private bool serverRole; // host or dedicated server
        private bool clientOnlyRole; // pure client replica
        private bool smokeMode;

        private readonly Dictionary<long, RosterEntryDto> roster = new Dictionary<long, RosterEntryDto>();
        private readonly Dictionary<long, RemoteAvatar> avatars = new Dictionary<long, RemoteAvatar>();
        private readonly Dictionary<long, TransformStateDto> remoteMoves = new Dictionary<long, TransformStateDto>();
        private readonly Dictionary<long, CoreStateDto> remoteCore = new Dictionary<long, CoreStateDto>();

        private Transform avatarRoot;
        private int nextPlayerId = 1;
        private float moveTimer;
        private float coreTimer;
        private float phaseTimer;
        private bool handlersRegistered;
        private bool helloSent;
        private bool sceneLoadSent;
        private bool clientSceneLoaded;
        private int ownPlayerId = -1;
        private string ownDisplayName = "Player";
        private long lastLoggedRosterCount = -1;

        // Smoke automation (-infectedSmoke): host auto-starts the lobby countdown once 2 players are in the
        // roster; client submits its first-task command in the school and logs the authoritative reply.
        private float smokeStartTimer;
        private bool smokeTaskSent;
        private float smokeLogTimer;
        private string lastReplyText = string.Empty;

        public IReadOnlyDictionary<long, RosterEntryDto> Roster => roster;
        public int RosterCount => roster.Count;
        public int OwnPlayerId => ownPlayerId;
        public string LastReplyText => lastReplyText;

        public void Init(NetworkManager manager, bool isServer, bool isClientOnly, bool smoke)
        {
            Instance = this;
            networkManager = manager;
            serverRole = isServer;
            clientOnlyRole = isClientOnly;
            smokeMode = smoke;

            GameObject root = new GameObject("InfectedRemoteAvatars");
            DontDestroyOnLoad(root);
            avatarRoot = root.transform;

            if (serverRole)
            {
                EnsureHostRosterEntry(NetworkManager.ServerClientId);
                networkManager.OnClientConnectedCallback += HandleClientConnected;
                networkManager.OnClientDisconnectCallback += HandleClientDisconnected;
            }
            if (clientOnlyRole)
            {
                networkManager.OnClientConnectedCallback += HandleClientConnected;
                networkManager.OnClientDisconnectCallback += HandleClientDisconnected;
            }
        }

        public bool RegisterHandlers()
        {
            if (handlersRegistered) return true;
            if (networkManager == null || networkManager.CustomMessagingManager == null) return false;
            CustomMessagingManager msg = networkManager.CustomMessagingManager;
            if (serverRole)
            {
                msg.RegisterNamedMessageHandler(NetStateMessages.Hello, HandleHello);
                msg.RegisterNamedMessageHandler(NetStateMessages.MoveUp, HandleMoveUp);
                msg.RegisterNamedMessageHandler(NetStateMessages.CoreUp, HandleCoreUp);
                msg.RegisterNamedMessageHandler(NetStateMessages.LobbyAction, HandleLobbyAction);
            }
            if (clientOnlyRole)
            {
                msg.RegisterNamedMessageHandler(NetStateMessages.Roster, HandleRosterMessage);
                msg.RegisterNamedMessageHandler(NetStateMessages.MoveDown, HandleMoveDown);
                msg.RegisterNamedMessageHandler(NetStateMessages.CoreDown, HandleCoreDown);
                msg.RegisterNamedMessageHandler(NetStateMessages.Phase, HandlePhaseMessage);
                msg.RegisterNamedMessageHandler(NetStateMessages.LobbyState, HandleLobbyStateMessage);
                msg.RegisterNamedMessageHandler(NetStateMessages.SceneLoad, HandleSceneLoadMessage);
            }
            handlersRegistered = true;
            Debug.Log("[NetcodeStateSync] handlers registered (" + (serverRole ? "server " : "") + (clientOnlyRole ? "client" : "") + ").");
            return true;
        }

        public void Shutdown()
        {
            if (handlersRegistered && networkManager != null)
            {
                try
                {
                    CustomMessagingManager msg = networkManager.CustomMessagingManager;
                    if (msg != null)
                    {
                        if (serverRole)
                        {
                            msg.UnregisterNamedMessageHandler(NetStateMessages.Hello);
                            msg.UnregisterNamedMessageHandler(NetStateMessages.MoveUp);
                            msg.UnregisterNamedMessageHandler(NetStateMessages.CoreUp);
                            msg.UnregisterNamedMessageHandler(NetStateMessages.LobbyAction);
                        }
                        if (clientOnlyRole)
                        {
                            msg.UnregisterNamedMessageHandler(NetStateMessages.Roster);
                            msg.UnregisterNamedMessageHandler(NetStateMessages.MoveDown);
                            msg.UnregisterNamedMessageHandler(NetStateMessages.CoreDown);
                            msg.UnregisterNamedMessageHandler(NetStateMessages.Phase);
                            msg.UnregisterNamedMessageHandler(NetStateMessages.LobbyState);
                            msg.UnregisterNamedMessageHandler(NetStateMessages.SceneLoad);
                        }
                    }
                    if (networkManager != null)
                    {
                        networkManager.OnClientConnectedCallback -= HandleClientConnected;
                        networkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[NetcodeStateSync] shutdown: " + e.Message);
                }
            }
            handlersRegistered = false;
            if (Instance == this) Instance = null;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- connection callbacks

        private void HandleClientConnected(ulong clientId)
        {
            if (serverRole)
            {
                EnsureHostRosterEntry(clientId);
                SendRosterToAll();
            }
            else if (clientOnlyRole && clientId == networkManager.LocalClientId)
            {
                SendHello();
            }
        }

        private void SendHello()
        {
            if (!clientOnlyRole || networkManager == null) return;
            helloSent = true;
            ownDisplayName = PlayerState.LocalPlayer != null ? PlayerState.LocalPlayer.DisplayName : "Player" + networkManager.LocalClientId;
            HelloDto hello = new HelloDto { displayName = ownDisplayName, preferLocalInfected = LobbySession.PreferLocalInfected };
            NetMessageCodec.Send(networkManager, NetStateMessages.Hello, NetworkManager.ServerClientId, JsonUtility.ToJson(hello));
            Debug.Log("[NetcodeStateSync] client " + networkManager.LocalClientId + " sent hello as '" + ownDisplayName + "'.");
        }

        public void SendLobbyAction(string action)
        {
            if (!clientOnlyRole || networkManager == null || !networkManager.IsConnectedClient) return;
            LobbyActionDto dto = new LobbyActionDto { action = action };
            NetMessageCodec.Send(networkManager, NetStateMessages.LobbyAction, NetworkManager.ServerClientId, JsonUtility.ToJson(dto));
            Debug.Log("[NetcodeStateSync] client -> host lobby action '" + action + "'.");
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (!serverRole) return;
            roster.Remove((long)clientId);
            remoteMoves.Remove((long)clientId);
            remoteCore.Remove((long)clientId);
            DestroyAvatar((long)clientId);
            SendRosterToAll();
            Debug.Log("[NetcodeStateSync] client " + clientId + " left roster (" + roster.Count + " entries).");
        }

        private void EnsureHostRosterEntry(ulong clientId)
        {
            long key = (long)clientId;
            if (roster.ContainsKey(key)) return;
            int playerId;
            if (clientId == NetworkManager.ServerClientId)
            {
                playerId = 0;
            }
            else
            {
                while (nextPlayerId < MaxRosterPlayers && UsedPlayerId(nextPlayerId)) nextPlayerId++;
                playerId = nextPlayerId < MaxRosterPlayers ? nextPlayerId++ : MaxRosterPlayers - 1;
            }

            RosterEntryDto entry = new RosterEntryDto
            {
                clientId = key,
                playerId = playerId,
                displayName = clientId == NetworkManager.ServerClientId ? "Host" : "Player " + clientId,
                isHost = clientId == NetworkManager.ServerClientId,
                connected = true,
                preferLocalInfected = false
            };
            roster[key] = entry;
            if (clientId != NetworkManager.ServerClientId) DisableBotForSlot(playerId);
            Debug.Log("[NetcodeStateSync] roster add client " + clientId + " -> playerId " + playerId + " (" + roster.Count + " total).");
        }

        private bool UsedPlayerId(int playerId)
        {
            foreach (RosterEntryDto entry in roster.Values)
            {
                if (entry != null && entry.playerId == playerId) return true;
            }
            return false;
        }

        /// <summary>Host-side ownership handover: a connected client owns the scene slot playerId, so stop bot AI for it.</summary>
        private void DisableBotForSlot(int playerId)
        {
            GameManager gm = GameManager.Instance;
            if (gm == null) return;
            IReadOnlyList<PlayerState> players = gm.Players;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState player = players[i];
                if (player == null || player.IsLocalPlayer || player.PlayerId != playerId) continue;
                // BotTaskAgent / BotSaboteur are plain classes ticked by BotMind, so disabling BotMind
                // plus the controller/navigator stops the whole bot loop for this slot.
                BotMind mind = player.GetComponent<BotMind>();
                if (mind != null) mind.enabled = false;
                BotNavigator nav = player.GetComponent<BotNavigator>();
                if (nav != null) nav.enabled = false;
                BotController ctrl = player.GetComponent<BotController>();
                if (ctrl != null) ctrl.enabled = false;
                Debug.Log("[NetcodeStateSync] slot " + playerId + " claimed by remote client; bot AI disabled on '" + player.DisplayName + "'.");
                return;
            }
        }

        // ---------------------------------------------------------------- roster

        private void SendRosterToAll()
        {
            if (!serverRole) return;
            List<RosterEntryDto> entries = new List<RosterEntryDto>(roster.Values);
            entries.Sort((a, b) => a.playerId.CompareTo(b.playerId));
            RosterMessageDto dto = new RosterMessageDto { entries = entries.ToArray() };
            string json = JsonUtility.ToJson(dto);
            NetMessageCodec.Broadcast(networkManager, NetStateMessages.Roster, json);
        }

        private void HandleHello(ulong senderClientId, FastBufferReader reader)
        {
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            HelloDto hello;
            try { hello = JsonUtility.FromJson<HelloDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad hello: " + e.Message); return; }
            RosterEntryDto entry;
            if (!roster.TryGetValue((long)senderClientId, out entry) || entry == null) return;
            string name = string.IsNullOrEmpty(hello.displayName) ? entry.displayName : hello.displayName.Trim();
            if (name.Length > MaxNameLength) name = name.Substring(0, MaxNameLength);
            entry.displayName = name;
            entry.preferLocalInfected = hello.preferLocalInfected;
            SendRosterToAll();
            Debug.Log("[NetcodeStateSync] hello from client " + senderClientId + " -> playerId " + entry.playerId + " '" + entry.displayName + "'.");
        }

        private void HandleRosterMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (!clientOnlyRole) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            RosterMessageDto dto;
            try { dto = JsonUtility.FromJson<RosterMessageDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad roster: " + e.Message); return; }
            if (dto.entries == null) return;
            roster.Clear();
            for (int i = 0; i < dto.entries.Length; i++)
            {
                RosterEntryDto entry = dto.entries[i];
                if (entry != null) roster[entry.clientId] = entry;
            }
            SyncProxiesFromRoster();
            ApplyOwnRosterIdentity();
            if (roster.Count != lastLoggedRosterCount)
            {
                lastLoggedRosterCount = roster.Count;
                Debug.Log("[NetcodeStateSync] roster synced: " + roster.Count + " player(s) -> " + RosterSummary());
            }
        }

        private void ApplyOwnRosterIdentity()
        {
            if (!clientOnlyRole || networkManager == null) return;
            long self = (long)networkManager.LocalClientId;
            RosterEntryDto own;
            if (!roster.TryGetValue(self, out own) || own == null) return;
            ownPlayerId = own.playerId;
            ownDisplayName = own.displayName;
            PlayerState local = PlayerState.LocalPlayer;
            if (local != null) local.SetNetworkIdentity(own.playerId, own.displayName);
        }

        private string RosterSummary()
        {
            List<RosterEntryDto> entries = new List<RosterEntryDto>(roster.Values);
            entries.Sort((a, b) => a.playerId.CompareTo(b.playerId));
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(entries[i].displayName).Append("#").Append(entries[i].playerId).Append("(client ").Append(entries[i].clientId).Append(")");
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- proxies

        private sealed class RemoteAvatar
        {
            public long clientId;
            public int playerId;
            public GameObject root;
            public TextMesh label;
            public Vector3 targetPosition;
            public Quaternion targetRotation = Quaternion.identity;
            public bool crouching;
            public bool sprinting;
            public int heldIndex;
            public bool hasState;
        }

        private void SyncProxiesFromRoster()
        {
            long localClient = networkManager != null ? (long)networkManager.LocalClientId : -1;
            List<long> stale = null;
            foreach (KeyValuePair<long, RemoteAvatar> kv in avatars)
            {
                if (!roster.ContainsKey(kv.Key) || kv.Key == localClient)
                {
                    if (stale == null) stale = new List<long>();
                    stale.Add(kv.Key);
                }
            }
            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++) DestroyAvatar(stale[i]);
            }

            foreach (RosterEntryDto entry in roster.Values)
            {
                if (entry == null || entry.clientId == localClient) continue;
                if (entry.isHost && serverRole && entry.clientId == 0) continue;
                if (!avatars.ContainsKey(entry.clientId)) CreateAvatar(entry);
                else UpdateAvatarLabel(entry);
            }
        }

        private void CreateAvatar(RosterEntryDto entry)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "RemoteAvatar_" + entry.displayName + "_" + entry.playerId;
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(avatarRoot, false);
            go.transform.localScale = new Vector3(0.5f, 0.9f, 0.5f);
            go.transform.position = new Vector3(0f, -100f, 0f); // hidden until first state arrives

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                Material mat = new Material(Shader.Find("Standard"));
                mat.color = AvatarColor(entry.playerId);
                renderer.material = mat;
            }

            GameObject labelGo = new GameObject("Name");
            labelGo.transform.SetParent(go.transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            TextMesh mesh = labelGo.AddComponent<TextMesh>();
            mesh.text = entry.displayName;
            mesh.fontSize = 48;
            mesh.characterSize = 0.04f;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = Color.white;

            RemoteAvatar avatar = new RemoteAvatar
            {
                clientId = entry.clientId,
                playerId = entry.playerId,
                root = go,
                label = mesh
            };
            avatars[entry.clientId] = avatar;
        }

        private void UpdateAvatarLabel(RosterEntryDto entry)
        {
            RemoteAvatar avatar;
            if (avatars.TryGetValue(entry.clientId, out avatar) && avatar != null && avatar.label != null)
            {
                avatar.label.text = entry.displayName;
            }
        }

        private void DestroyAvatar(long clientId)
        {
            RemoteAvatar avatar;
            if (!avatars.TryGetValue(clientId, out avatar)) return;
            avatars.Remove(clientId);
            if (avatar != null && avatar.root != null) Destroy(avatar.root);
        }

        private static Color AvatarColor(int playerId)
        {
            switch (playerId % 6)
            {
                case 0: return new Color(0.95f, 0.85f, 0.3f);
                case 1: return new Color(0.3f, 0.75f, 0.95f);
                case 2: return new Color(0.95f, 0.45f, 0.35f);
                case 3: return new Color(0.45f, 0.9f, 0.5f);
                case 4: return new Color(0.8f, 0.45f, 0.95f);
                default: return new Color(0.95f, 0.7f, 0.85f);
            }
        }

        // ---------------------------------------------------------------- transforms

        private TransformStateDto BuildLocalTransform()
        {
            PlayerState local = PlayerState.LocalPlayer;
            if (local == null) return null;
            Transform t = local.transform;
            return new TransformStateDto
            {
                clientId = networkManager != null ? (long)networkManager.LocalClientId : 0,
                playerId = local.PlayerId,
                x = t.position.x,
                y = t.position.y,
                z = t.position.z,
                yaw = t.eulerAngles.y,
                pitch = 0f,
                crouching = local.GetComponent<FirstPersonController>() != null && local.GetComponent<FirstPersonController>().IsCrouching,
                sprinting = local.GetComponent<FirstPersonController>() != null && local.GetComponent<FirstPersonController>().PlanarVelocity.magnitude > 4.5f,
                heldIndex = (int)local.Inventory.CarriedItem
            };
        }

        private void ApplyRemoteMove(TransformStateDto dto)
        {
            if (dto == null) return;
            long key = dto.clientId;
            long localClient = networkManager != null ? (long)networkManager.LocalClientId : -1;
            if (key == localClient) return;
            remoteMoves[key] = dto;
            RemoteAvatar avatar;
            if (avatars.TryGetValue(key, out avatar) && avatar != null && avatar.root != null)
            {
                avatar.hasState = true;
                avatar.playerId = dto.playerId;
                avatar.targetPosition = new Vector3(dto.x, dto.y, dto.z);
                avatar.targetRotation = Quaternion.Euler(0f, dto.yaw, 0f);
                avatar.crouching = dto.crouching;
                avatar.sprinting = dto.sprinting;
                avatar.heldIndex = dto.heldIndex;
                if (!avatar.root.activeSelf) avatar.root.SetActive(true);
            }
        }

        private void HandleMoveUp(ulong senderClientId, FastBufferReader reader)
        {
            if (!serverRole) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            TransformStateDto dto;
            try { dto = JsonUtility.FromJson<TransformStateDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad move: " + e.Message); return; }
            if (dto == null) return;
            dto.clientId = (long)senderClientId; // server-side ownership
            ApplyRemoteMove(dto);
        }

        private void HandleMoveDown(ulong senderClientId, FastBufferReader reader)
        {
            if (!clientOnlyRole) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            TransformBatchDto batch;
            try { batch = JsonUtility.FromJson<TransformBatchDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad move batch: " + e.Message); return; }
            if (batch != null && batch.players != null)
            {
                for (int i = 0; i < batch.players.Length; i++) ApplyRemoteMove(batch.players[i]);
            }
        }

        private void Update()
        {
            if (networkManager == null) return;
            if (!networkManager.IsListening) return;
            if (!handlersRegistered && !RegisterHandlers()) return;

            moveTimer -= Time.unscaledDeltaTime;
            coreTimer -= Time.unscaledDeltaTime;
            phaseTimer -= Time.unscaledDeltaTime;

            if (serverRole)
            {
                if (moveTimer <= 0f)
                {
                    moveTimer = MoveSendInterval;
                    BroadcastTransformsFromHost();
                }
                if (coreTimer <= 0f)
                {
                    coreTimer = CoreSendInterval;
                    BroadcastCoreFromHost();
                }
                if (phaseTimer <= 0f)
                {
                    phaseTimer = PhaseSendInterval;
                    BroadcastPhaseFromHost();
                }
                UpdateHostLobby();
                UpdateHostSmoke();
            }
            else if (clientOnlyRole)
            {
                if (!helloSent && networkManager.IsConnectedClient) SendHello();
                // Scene loads create fresh PlayerStates; keep the host-issued roster identity applied.
                if (ownPlayerId >= 0)
                {
                    PlayerState localPlayer = PlayerState.LocalPlayer;
                    if (localPlayer != null && localPlayer.PlayerId != ownPlayerId) ApplyOwnRosterIdentity();
                }
                if (moveTimer <= 0f)
                {
                    moveTimer = MoveSendInterval;
                    TransformStateDto local = BuildLocalTransform();
                    if (local != null) NetMessageCodec.Send(networkManager, NetStateMessages.MoveUp, NetworkManager.ServerClientId, JsonUtility.ToJson(local), NetworkDelivery.UnreliableSequenced);
                }
                if (coreTimer <= 0f)
                {
                    coreTimer = CoreSendInterval;
                    CoreStateDto own = BuildOwnCoreState();
                    if (own != null) NetMessageCodec.Send(networkManager, NetStateMessages.CoreUp, NetworkManager.ServerClientId, JsonUtility.ToJson(own));
                }
                UpdateClientSmoke();
            }

            UpdateAvatarInterpolation();

            if (smokeMode)
            {
                smokeLogTimer -= Time.unscaledDeltaTime;
                if (smokeLogTimer <= 0f)
                {
                    smokeLogTimer = 2f;
                    PlayerState local = PlayerState.LocalPlayer;
                    DayCycleManager cycle = DayCycleManager.Instance;
                    Debug.Log("[NETSMOKE] " + (serverRole ? "host" : "client") + " state: roster=" + roster.Count
                        + " remoteMoves=" + remoteMoves.Count + " remoteCore=" + remoteCore.Count
                        + (local != null ? " local(pid=" + local.PlayerId + " role=" + local.Role + " risk=" + local.InfectionRisk.ToString("0") + " tasks=" + (local.Tasks != null ? local.Tasks.TasksCompleted : 0) + "/" + (local.Tasks != null ? local.Tasks.TasksRequired : 0) + ")" : " local=null")
                        + (cycle != null ? " cycle=" + cycle.CurrentPhase + "/day" + cycle.CurrentDay : string.Empty));
                }
            }
        }

        private void BroadcastTransformsFromHost()
        {
            if (!networkManager.IsListening || networkManager.CustomMessagingManager == null) return;
            List<TransformStateDto> list = new List<TransformStateDto>(roster.Count);
            foreach (RosterEntryDto entry in roster.Values)
            {
                if (entry == null) continue;
                if (entry.clientId == (long)NetworkManager.ServerClientId)
                {
                    TransformStateDto own = BuildLocalTransform();
                    if (own != null)
                    {
                        own.clientId = entry.clientId;
                        own.playerId = 0;
                        list.Add(own);
                    }
                }
                else
                {
                    TransformStateDto remote;
                    if (remoteMoves.TryGetValue(entry.clientId, out remote) && remote != null)
                    {
                        remote.playerId = entry.playerId;
                        list.Add(remote);
                    }
                }
            }
            if (list.Count == 0) return;
            TransformBatchDto batch = new TransformBatchDto { players = list.ToArray() };
            NetMessageCodec.Broadcast(networkManager, NetStateMessages.MoveDown, JsonUtility.ToJson(batch), NetworkDelivery.UnreliableSequenced);
        }

        private void UpdateAvatarInterpolation()
        {
            float t = 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime);
            foreach (RemoteAvatar avatar in avatars.Values)
            {
                if (avatar == null || avatar.root == null || !avatar.hasState) continue;
                Transform tr = avatar.root.transform;
                tr.position = Vector3.Lerp(tr.position, avatar.targetPosition, t);
                tr.rotation = Quaternion.Slerp(tr.rotation, avatar.targetRotation, t);
                float heightScale = avatar.crouching ? 0.6f : 0.9f;
                Vector3 scale = tr.localScale;
                scale.y = Mathf.Lerp(scale.y, heightScale, t);
                tr.localScale = scale;
            }
        }

        // ---------------------------------------------------------------- core state

        private CoreStateDto BuildOwnCoreState()
        {
            PlayerState local = PlayerState.LocalPlayer;
            if (local == null) return null;
            List<string> completed = new List<string>();
            if (local.Tasks != null) local.Tasks.CopyCompletedStations(completed);
            ClassmateMechanicsPrototype mechanics = local.GetComponent<ClassmateMechanicsPrototype>();
            return new CoreStateDto
            {
                clientId = networkManager != null ? (long)networkManager.LocalClientId : 0,
                playerId = local.PlayerId,
                role = (int)local.Role,
                infectionRisk = local.InfectionRisk,
                weakness = mechanics != null ? mechanics.Weakness : 0f,
                tasksCompleted = local.Tasks != null ? local.Tasks.TasksCompleted : 0,
                tasksRequired = local.Tasks != null ? local.Tasks.TasksRequired : 0,
                completedStations = completed.ToArray()
            };
        }

        private CoreStateDto BuildCoreForEntry(RosterEntryDto entry)
        {
            PlayerState player = FindPlayer(entry.playerId);
            if (player != null && !player.IsLocalPlayer)
            {
                // Host-authoritative slot state (remote-claimed scene slot): use the host's PlayerState.
                List<string> completed = new List<string>();
                if (player.Tasks != null) player.Tasks.CopyCompletedStations(completed);
                ClassmateMechanicsPrototype mechanics = player.GetComponent<ClassmateMechanicsPrototype>();
                return new CoreStateDto
                {
                    clientId = entry.clientId,
                    playerId = entry.playerId,
                    role = (int)player.Role,
                    infectionRisk = player.InfectionRisk,
                    weakness = mechanics != null ? mechanics.Weakness : 0f,
                    tasksCompleted = player.Tasks != null ? player.Tasks.TasksCompleted : 0,
                    tasksRequired = player.Tasks != null ? player.Tasks.TasksRequired : 0,
                    completedStations = completed.ToArray()
                };
            }

            CoreStateDto reported;
            if (remoteCore.TryGetValue(entry.clientId, out reported) && reported != null)
            {
                reported.playerId = entry.playerId;
                return reported;
            }

            if (entry.clientId == (long)NetworkManager.ServerClientId)
            {
                return BuildOwnCoreState();
            }
            return null;
        }

        private static PlayerState FindPlayer(int playerId)
        {
            GameManager gm = GameManager.Instance;
            if (gm == null) return null;
            IReadOnlyList<PlayerState> players = gm.Players;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] != null && players[i].PlayerId == playerId) return players[i];
            }
            return null;
        }

        private void HandleCoreUp(ulong senderClientId, FastBufferReader reader)
        {
            if (!serverRole) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            CoreStateDto dto;
            try { dto = JsonUtility.FromJson<CoreStateDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad core state: " + e.Message); return; }
            if (dto == null) return;
            dto.clientId = (long)senderClientId;
            remoteCore[(long)senderClientId] = dto;
        }

        private void BroadcastCoreFromHost()
        {
            if (!networkManager.IsListening || networkManager.CustomMessagingManager == null) return;
            List<CoreStateDto> list = new List<CoreStateDto>(roster.Count);
            foreach (RosterEntryDto entry in roster.Values)
            {
                if (entry == null) continue;
                CoreStateDto state = BuildCoreForEntry(entry);
                if (state != null) list.Add(state);
            }
            if (list.Count == 0) return;
            CoreBatchDto batch = new CoreBatchDto { players = list.ToArray() };
            NetMessageCodec.Broadcast(networkManager, NetStateMessages.CoreDown, JsonUtility.ToJson(batch));
        }

        private void HandleCoreDown(ulong senderClientId, FastBufferReader reader)
        {
            if (!clientOnlyRole) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            CoreBatchDto batch;
            try { batch = JsonUtility.FromJson<CoreBatchDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad core batch: " + e.Message); return; }
            if (batch == null || batch.players == null) return;
            long localClient = (long)networkManager.LocalClientId;
            for (int i = 0; i < batch.players.Length; i++)
            {
                CoreStateDto state = batch.players[i];
                if (state == null) continue;
                remoteCore[state.clientId] = state;
                if (state.clientId != localClient) continue;
                ReconcileLocalCore(state);
            }
        }

        /// <summary>Client reconciliation: host state wins for role/risk/tasks on the local player.</summary>
        private void ReconcileLocalCore(CoreStateDto state)
        {
            PlayerState local = PlayerState.LocalPlayer;
            if (local == null) return;
            PlayerRole role = (PlayerRole)Mathf.Clamp(state.role, (int)PlayerRole.Healthy, (int)PlayerRole.Exiled);
            local.ApplyNetworkState(role, state.infectionRisk);
            if (local.Tasks != null && state.completedStations != null)
            {
                local.Tasks.ApplyNetworkCompleted(state.completedStations);
            }
        }

        // ---------------------------------------------------------------- phase sync (host owns DayCycleManager)

        private void BroadcastPhaseFromHost()
        {
            if (!networkManager.IsListening || networkManager.CustomMessagingManager == null) return;
            DayCycleManager cycle = DayCycleManager.Instance;
            if (cycle == null) return;
            PhaseStateDto dto = new PhaseStateDto
            {
                day = cycle.CurrentDay,
                phase = (int)cycle.CurrentPhase,
                remaining = cycle.PhaseTimeRemaining,
                cycleFinished = cycle.CycleFinished
            };
            NetMessageCodec.Broadcast(networkManager, NetStateMessages.Phase, JsonUtility.ToJson(dto));
        }

        private void HandlePhaseMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (!clientOnlyRole) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            PhaseStateDto dto;
            try { dto = JsonUtility.FromJson<PhaseStateDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad phase: " + e.Message); return; }
            DayCycleManager cycle = DayCycleManager.Instance;
            if (cycle == null || dto == null) return;
            cycle.ApplyNetworkState(dto.day, (GamePhase)dto.phase, dto.remaining, dto.cycleFinished);
        }

        // ---------------------------------------------------------------- lobby & scene

        private void HandleLobbyAction(ulong senderClientId, FastBufferReader reader)
        {
            if (!serverRole) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            LobbyActionDto action;
            try { action = JsonUtility.FromJson<LobbyActionDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad lobby action: " + e.Message); return; }
            if (action == null || string.IsNullOrEmpty(action.action)) return;

            LobbyController lobby = FindObjectOfType<LobbyController>();
            switch (action.action)
            {
                case "toggle_preference":
                    if (lobby != null) lobby.ToggleRolePreference();
                    else LobbySession.PreferLocalInfected = !LobbySession.PreferLocalInfected;
                    Debug.Log("[NetcodeStateSync] client " + senderClientId + " toggled lobby role preference -> " + LobbySession.PreferLocalInfected + ".");
                    break;
                case "start":
                    if (lobby != null) lobby.RequestStart();
                    Debug.Log("[NetcodeStateSync] client " + senderClientId + " requested lobby start.");
                    break;
                case "cancel":
                    if (lobby != null) lobby.CancelCountdown();
                    Debug.Log("[NetcodeStateSync] client " + senderClientId + " requested lobby countdown cancel.");
                    break;
            }
        }

        private void UpdateHostLobby()
        {
            if (!serverRole) return;
            LobbyController lobby = FindObjectOfType<LobbyController>();
            if (lobby == null) return;

            LobbyStateDto state = new LobbyStateDto
            {
                preferLocalInfected = LobbySession.PreferLocalInfected,
                countdownActive = lobby.CountdownActive,
                countdownRemaining = lobby.CountdownRemaining,
                deploying = lobby.IsDeploying,
                joinedCount = lobby.JoinedCount,
                totalCount = lobby.TotalCount
            };
            NetMessageCodec.Broadcast(networkManager, NetStateMessages.LobbyState, JsonUtility.ToJson(state));

            if (lobby.IsDeploying && !sceneLoadSent)
            {
                sceneLoadSent = true;
                SceneLoadDto load = new SceneLoadDto { scene = LobbySession.SchoolSceneName };
                NetMessageCodec.Broadcast(networkManager, NetStateMessages.SceneLoad, JsonUtility.ToJson(load));
                Debug.Log("[NetcodeStateSync] host deploying; broadcast scene load '" + LobbySession.SchoolSceneName + "'.");
            }
            else if (!lobby.IsDeploying && SceneManager.GetActiveScene().name == LobbySession.LobbySceneName)
            {
                sceneLoadSent = false;
            }
        }

        private void HandleLobbyStateMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (!clientOnlyRole) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            LobbyStateDto state;
            try { state = JsonUtility.FromJson<LobbyStateDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad lobby state: " + e.Message); return; }
            if (state == null) return;
            LobbySession.PreferLocalInfected = state.preferLocalInfected;
            LobbyController lobby = FindObjectOfType<LobbyController>();
            if (lobby != null)
            {
                lobby.ApplyNetworkState(state.countdownActive, state.countdownRemaining, state.joinedCount);
            }
        }

        private void HandleSceneLoadMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (!clientOnlyRole || clientSceneLoaded) return;
            if (!NetMessageCodec.TryReadJson(ref reader, out string json)) return;
            SceneLoadDto dto;
            try { dto = JsonUtility.FromJson<SceneLoadDto>(json); }
            catch (Exception e) { Debug.LogWarning("[NetcodeStateSync] bad scene load: " + e.Message); return; }
            if (dto == null || string.IsNullOrEmpty(dto.scene)) return;
            clientSceneLoaded = true;
            Debug.Log("[NetcodeStateSync] client loading scene '" + dto.scene + "' with host.");
            if (dto.scene == LobbySession.SchoolSceneName)
            {
                LobbyController lobby = FindObjectOfType<LobbyController>();
                if (lobby != null) lobby.NetworkDeployNow();
                else LobbySession.DeployToSchool();
            }
            else if (dto.scene == LobbySession.LobbySceneName)
            {
                LobbySession.ReturnToLobby();
            }
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == LobbySession.LobbySceneName)
            {
                clientSceneLoaded = false;
                sceneLoadSent = false;
            }
            // Proxies survive scene loads; refresh their roster labels/visibility for the new scene.
            SyncProxiesFromRoster();
        }

        // ---------------------------------------------------------------- smoke automation

        private void UpdateHostSmoke()
        {
            if (!smokeMode || !serverRole) return;
            if (SceneManager.GetActiveScene().name != LobbySession.LobbySceneName) return;
            LobbyController lobby = FindObjectOfType<LobbyController>();
            if (lobby == null) return;
            if (roster.Count < 2)
            {
                smokeStartTimer = 0f;
                return;
            }
            if (lobby.CountdownActive || lobby.IsDeploying) return;
            smokeStartTimer += Time.unscaledDeltaTime;
            if (smokeStartTimer >= 2.0f)
            {
                smokeStartTimer = 0f;
                Debug.Log("[NETSMOKE] host roster has " + roster.Count + " players; starting lobby countdown.");
                lobby.RequestStart();
            }
        }

        private void UpdateClientSmoke()
        {
            if (!smokeMode || !clientOnlyRole) return;
            if (smokeTaskSent) return;
            if (ownPlayerId < 0) return;
            if (SceneManager.GetActiveScene().name != LobbySession.SchoolSceneName) return;
            RoundFlowDirector director = RoundFlowDirector.Instance;
            if (director == null || director.Stage != RoundFlowStage.FirstTasks) return;

            FirstTaskStation station = director.StationFor(ownPlayerId);
            if (station == null)
            {
                FirstTaskStation[] stations = FindObjectsOfType<FirstTaskStation>();
                if (stations != null && stations.Length > 0) station = stations[0];
            }
            if (station == null) return;

            smokeTaskSent = true;
            AuthorityResult result = GameAuthority.Current.CompleteFirstTask(ownPlayerId, station.StationId);
            Debug.Log("[NETSMOKE] client submitted CompleteFirstTask(playerId=" + ownPlayerId + ", station=" + station.StationId + ") -> " + result);
        }

        public void ReportReply(NetcodeAuthorityClient.ReplyRecord record)
        {
            lastReplyText = record.ToString();
            Debug.Log("[NETSMOKE] client command reply " + record);
            // Task-reconciliation nudge: push a fresh core report right after an accepted task command.
            if (record.Result.IsOk && record.Command != null && record.Command.IndexOf("Submit", StringComparison.Ordinal) >= 0)
            {
                coreTimer = 0f;
            }
        }
    }
}
