using System;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Infected.Networking
{
    public enum NetcodeLaunchMode
    {
        Off = 0,
        Host = 1,
        Server = 2,
        Client = 3
    }

    /// <summary>Launch configuration parsed from CLI args / environment. Off = plain single-player.</summary>
    public struct NetcodeLaunchConfig
    {
        public NetcodeLaunchMode mode;
        public string address;
        public ushort port;
        public bool logAuthority;
        public bool smoke;

        public bool Enabled => mode != NetcodeLaunchMode.Off;

        /// <summary>
        /// Parses launch flags so single-player behaviour is unchanged unless explicitly requested:
        ///   -infectedHost                      listen as listen-host (local player + server)
        ///   -infectedServer                    dedicated server, no local player
        ///   -infectedClient &lt;address&gt;         connect as client
        ///   -infectedAddress &lt;address&gt;        bind/connect address (default 127.0.0.1)
        ///   -infectedPort &lt;port&gt;             UDP port (default 7777)
        ///   -infectedLogAuthority              wrap host/server authority in NetworkTransportStub logging
        /// Env fallbacks: INFECTED_NET_MODE (host|server|client), INFECTED_NET_ADDRESS, INFECTED_NET_PORT.
        /// </summary>
        public static NetcodeLaunchConfig FromCommandLine(string[] args)
        {
            NetcodeLaunchConfig config = new NetcodeLaunchConfig
            {
                mode = NetcodeLaunchMode.Off,
                address = "127.0.0.1",
                port = 7777,
                logAuthority = false,
                smoke = false
            };

            string envMode = Environment.GetEnvironmentVariable("INFECTED_NET_MODE");
            if (!string.IsNullOrEmpty(envMode))
            {
                string m = envMode.Trim().ToLowerInvariant();
                if (m == "host") config.mode = NetcodeLaunchMode.Host;
                else if (m == "server") config.mode = NetcodeLaunchMode.Server;
                else if (m == "client") config.mode = NetcodeLaunchMode.Client;
            }
            string envAddress = Environment.GetEnvironmentVariable("INFECTED_NET_ADDRESS");
            if (!string.IsNullOrEmpty(envAddress)) config.address = envAddress.Trim();
            string envPort = Environment.GetEnvironmentVariable("INFECTED_NET_PORT");
            if (!string.IsNullOrEmpty(envPort) && ushort.TryParse(envPort.Trim(), out ushort parsedEnvPort)) config.port = parsedEnvPort;

            if (args == null) return config;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i] ?? string.Empty;
                if (string.Equals(arg, "-infectedHost", StringComparison.OrdinalIgnoreCase))
                {
                    config.mode = NetcodeLaunchMode.Host;
                }
                else if (string.Equals(arg, "-infectedServer", StringComparison.OrdinalIgnoreCase))
                {
                    config.mode = NetcodeLaunchMode.Server;
                }
                else if (string.Equals(arg, "-infectedClient", StringComparison.OrdinalIgnoreCase))
                {
                    config.mode = NetcodeLaunchMode.Client;
                    if (i + 1 < args.Length && !string.IsNullOrEmpty(args[i + 1]) && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                    {
                        config.address = args[++i].Trim();
                    }
                }
                else if (string.Equals(arg, "-infectedAddress", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    config.address = (args[++i] ?? config.address).Trim();
                }
                else if (string.Equals(arg, "-infectedPort", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (ushort.TryParse((args[++i] ?? string.Empty).Trim(), out ushort port)) config.port = port;
                }
                else if (string.Equals(arg, "-infectedLogAuthority", StringComparison.OrdinalIgnoreCase))
                {
                    config.logAuthority = true;
                }
                else if (string.Equals(arg, "-infectedSmoke", StringComparison.OrdinalIgnoreCase))
                {
                    config.smoke = true;
                }
            }

            if (config.port == 0) config.port = 7777;
            if (string.IsNullOrEmpty(config.address)) config.address = "127.0.0.1";
            return config;
        }
    }

    /// <summary>
    /// Runtime Netcode for GameObjects session host. Auto-boots only when launch flags/env request a
    /// session; otherwise does nothing and single-player keeps the LocalGameAuthority path untouched.
    /// Builds NetworkManager + UnityTransport in code so no scene or prefab edits are required:
    ///  - Host / Server: installs the local authority as GameAuthority.Current and a NetcodeAuthorityServer
    ///    that handles client commands via named messages.
    ///  - Client: installs NetcodeAuthorityClient, which serialises AuthorityCommands POCOs to the server.
    /// Sets DebugCommandGate.NetworkedSession while a session is live.
    /// </summary>
    public sealed class NetcodeSessionBootstrap : MonoBehaviour
    {
        public static NetcodeSessionBootstrap Instance { get; private set; }
        public static bool SessionActive { get; private set; }

        private NetworkManager networkManager;
        private UnityTransport transport;
        private NetcodeAuthorityServer server;
        private NetcodeAuthorityClient client;
        private NetcodeStateSync stateSync;
        private NetcodeLaunchConfig config;
        private bool overlayAdded;
        private bool serverRegistered;
        private bool clientRegistered;
        private bool intentionalShutdown;
        private bool pendingHostLost;
        private string hostLostReason = string.Empty;
        private float smokeOfflineQuitTimer;
        private bool smokeOfflineQuitArmed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBoot()
        {
            if (Instance != null) return;
            NetcodeLaunchConfig launch = NetcodeLaunchConfig.FromCommandLine(Environment.GetCommandLineArgs());
            if (!launch.Enabled) return;
            Create(launch);
        }

        /// <summary>Creates and starts a session from code (CLI auto-boot and tests use this).</summary>
        public static NetcodeSessionBootstrap Create(NetcodeLaunchConfig launch)
        {
            if (Instance != null) return Instance;
            if (launch.mode == NetcodeLaunchMode.Off) return null;

            GameObject go = new GameObject("InfectedNetcodeSession");
            NetcodeSessionBootstrap bootstrap = go.AddComponent<NetcodeSessionBootstrap>();
            bootstrap.config = launch;
            bootstrap.Init();
            return bootstrap;
        }

        private void Init()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);

            // Compose the manager on an inactive object so Awake runs only after NetworkConfig is set.
            GameObject netGo = new GameObject("InfectedNetworkManager");
            netGo.SetActive(false);
            networkManager = netGo.AddComponent<NetworkManager>();
            transport = netGo.AddComponent<UnityTransport>();
            networkManager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                EnableSceneManagement = false,
                ForceSamePrefabs = false,
                ConnectionApproval = false,
                PlayerPrefab = null,
                TickRate = 30
            };
            netGo.SetActive(true);
            DontDestroyOnLoad(netGo);

            bool isClient = config.mode == NetcodeLaunchMode.Client;
            if (isClient)
            {
                transport.SetConnectionData(config.address, config.port);
            }
            else
            {
                // Bind all interfaces so remote clients can reach host/server; local connects use config.address.
                transport.SetConnectionData(config.address, config.port, "0.0.0.0");
            }

            bool started;
            if (config.mode == NetcodeLaunchMode.Client) started = networkManager.StartClient();
            else if (config.mode == NetcodeLaunchMode.Server) started = networkManager.StartServer();
            else started = networkManager.StartHost();

            if (!started)
            {
                Debug.LogError("[NetcodeSession] Failed to start NetworkManager in mode " + config.mode + " on " + config.address + ":" + config.port + ". Falling back to single-player authority.");
                Cleanup();
                return;
            }

            networkManager.OnClientConnectedCallback += HandleClientConnected;
            networkManager.OnClientDisconnectCallback += HandleClientDisconnected;

            SessionActive = true;
            DebugCommandGate.NetworkedSession = true;

            if (isClient)
            {
                client = new NetcodeAuthorityClient(networkManager);
                GameAuthority.Current = client;
                TryRegisterClient();
                Debug.Log("[NetcodeSession] Client started -> " + config.address + ":" + config.port + " (authority: NetcodeAuthorityClient).");
            }
            else
            {
                IGameAuthority local = new LocalGameAuthority();
                IGameAuthority serverAuthority = config.logAuthority ? new NetworkTransportStub(local) : local;
                server = new NetcodeAuthorityServer(networkManager, serverAuthority);
                GameAuthority.Current = local;
                TryRegisterServer();
                Debug.Log("[NetcodeSession] " + config.mode + " started on " + config.address + ":" + config.port + " (authority: LocalGameAuthority + NetcodeAuthorityServer).");
            }

            // State replication + roster + session sync (inert in single-player; only exists in a session).
            stateSync = gameObject.AddComponent<NetcodeStateSync>();
            stateSync.Init(networkManager, isServer: !isClient, isClientOnly: isClient, smoke: config.smoke);
            stateSync.RegisterHandlers();
            if (client != null) client.ReplyReceived += stateSync.ReportReply;

            if (!overlayAdded)
            {
                overlayAdded = true;
                gameObject.AddComponent<NetworkedSessionOverlay>();
            }
        }

        private void HandleClientConnected(ulong clientId)
        {
            Debug.Log((networkManager != null && networkManager.IsServer ? "[NetcodeSession] Client connected: " : "[NetcodeSession] Connected to server as client ")
                + clientId + ".");
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (intentionalShutdown) return;

            // Pure client: the only remote peer is the server, so any disconnect callback here means the
            // host closed the session (or the connection never came up). Schedule a graceful offline return.
            // (NGO may still report IsConnectedClient == true during the callback, so do not gate on it.)
            if (client != null && networkManager != null && !networkManager.IsServer)
            {
                NotifyHostDisconnected("Host disconnected (client " + clientId + " dropped).");
                return;
            }
            Debug.Log("[NetcodeSession] Client disconnected: " + clientId + ".");
        }

        /// <summary>
        /// Client-side host-loss handler (called from NetcodeStateSync / the disconnect callback). Defers
        /// teardown to the next Update so NGO has finished unwinding its callback before Shutdown() runs;
        /// then Cleanup() restores LocalGameAuthority and the client returns to a fresh offline lobby.
        /// </summary>
        public static void NotifyHostDisconnected(string reason)
        {
            if (Instance == null) return;
            if (Instance.config.mode != NetcodeLaunchMode.Client) return;
            if (Instance.pendingHostLost) return;
            Instance.pendingHostLost = true;
            Instance.hostLostReason = string.IsNullOrEmpty(reason) ? "Host disconnected." : reason;
            Debug.LogWarning("[NetcodeSession] " + Instance.hostLostReason + " Returning to WaitingLobby in offline single-player mode.");
        }

        private void ReturnToOfflineLobbyAfterHostLoss()
        {
            Debug.LogWarning("[NetcodeSession] Host lost (" + hostLostReason + "): cleaning up Netcode session, restoring LocalGameAuthority and reloading WaitingLobby offline.");
            string reason = hostLostReason;
            LobbySession.PreferLocalInfected = false;
            LobbySession.LaunchedFromLobby = false;
            PauseMenu.ForceResumeIfOpen();
            Cleanup();
            Debug.Log("[NetcodeSession] Offline state restored (authority=" + GameAuthority.Current.GetType().Name + ", NetworkedSession=" + DebugCommandGate.NetworkedSession + "); loading WaitingLobby. Reason: " + reason);

            bool smoke = config.smoke;
            LobbySession.ReturnToLobby();
            if (smoke)
            {
                // Smoke: keep this (now inert) bootstrap alive long enough for the Update quit timer;
                // SessionActive is false so the overlay and registration paths stay off.
                smokeOfflineQuitArmed = true;
                smokeOfflineQuitTimer = 2.0f;
            }
            else if (gameObject != null)
            {
                Destroy(gameObject);
            }
        }

        private void Update()
        {
            if (pendingHostLost)
            {
                pendingHostLost = false;
                ReturnToOfflineLobbyAfterHostLoss();
                return;
            }

            if (smokeOfflineQuitArmed)
            {
                smokeOfflineQuitTimer -= Time.unscaledDeltaTime;
                if (smokeOfflineQuitTimer <= 0f)
                {
                    smokeOfflineQuitArmed = false;
                    Debug.Log("[NETSMOKE] client smoke complete: host-disconnect cleanup returned to offline lobby in '" + SceneManager.GetActiveScene().name + "', authority=" + GameAuthority.Current.GetType().Name + ".");
                    Application.Quit();
                }
            }

            // CustomMessagingManager is created during StartHost/StartClient; register once it is available.
            if (!SessionActive) return;
            if (server != null && !serverRegistered) TryRegisterServer();
            if (client != null && !clientRegistered) TryRegisterClient();
        }

        private void TryRegisterServer()
        {
            if (server == null || serverRegistered || networkManager == null || networkManager.CustomMessagingManager == null) return;
            serverRegistered = server.Register();
        }

        private void TryRegisterClient()
        {
            if (client == null || clientRegistered || networkManager == null || networkManager.CustomMessagingManager == null) return;
            clientRegistered = client.Register();
        }

        private void OnApplicationQuit()
        {
            Cleanup();
        }

        private void OnDestroy()
        {
            Cleanup();
        }

        private void Cleanup()
        {
            intentionalShutdown = true;
            if (stateSync != null)
            {
                if (client != null) client.ReplyReceived -= stateSync.ReportReply;
                stateSync.Shutdown();
                stateSync = null;
            }
            if (server != null)
            {
                server.Dispose();
                server = null;
            }
            if (client != null)
            {
                client.Dispose();
                client = null;
            }
            serverRegistered = false;
            clientRegistered = false;

            if (SessionActive)
            {
                SessionActive = false;
                DebugCommandGate.NetworkedSession = false;
                GameAuthority.ResetToLocal();
            }

            if (networkManager != null)
            {
                networkManager.OnClientConnectedCallback -= HandleClientConnected;
                networkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
                try
                {
                    if (networkManager.IsListening) networkManager.Shutdown();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[NetcodeSession] shutdown error: " + e.Message);
                }
                if (networkManager.gameObject != null) Destroy(networkManager.gameObject);
                networkManager = null;
            }

            if (Instance == this) Instance = null;
        }
    }
}
