using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;

namespace VResQ.Core
{
    /// <summary>
    /// Master Network Manager for Unity VR & Surround Cockpit.
    /// Connects to V-ResQ FastAPI Backend (/ws, /api/state, /api/swarm, /api/action).
    /// All Unity JsonUtility calls are strictly executed on the Unity Main Thread so background
    /// WebSocket and HTTP tasks never throw main-thread UnityExceptions.
    /// </summary>
    public class VResqClient : MonoBehaviour
    {
        public static VResqClient Instance { get; private set; }

        [Header("Target Robot Connection")]
        [Tooltip("IP Address of target robot (e.g. 192.168.1.138 / .122 / .149 or 172.20.10.4)")]
        public string robotIp = "";

        [Tooltip("HTTP & WebSocket Port (Default: 8000)")]
        public int port = 8000;

        [Tooltip("Auto-connect when scene starts")]
        public bool connectOnStart = true;

        [Tooltip("Auto-reconnect if connection is lost")]
        public bool autoReconnect = true;

        [Header("Runtime State")]
        [SerializeField] private bool isConnected = false;
        public bool IsConnected => isConnected;
        public bool ControlAuthenticated => _authenticated;
        public bool ControlLeaseRequested { get; private set; }
        public string AssignedWsOwner { get; private set; } = "";
        public bool YouHoldControlLease =>
            !string.IsNullOrEmpty(AssignedWsOwner) &&
            _latestState?.safety != null &&
            string.Equals(_latestState.safety.owner, AssignedWsOwner, StringComparison.Ordinal);
        public bool ControlHeldByOtherOperator =>
            _latestState?.safety != null &&
            !string.IsNullOrEmpty(_latestState.safety.owner) &&
            !string.Equals(_latestState.safety.owner, "held", StringComparison.Ordinal) &&
            !string.IsNullOrEmpty(AssignedWsOwner) &&
            !string.Equals(_latestState.safety.owner, AssignedWsOwner, StringComparison.Ordinal);
        public bool IsMotionAuthorizedForMe =>
            _latestState != null && _latestState.motion_authorized && !ControlHeldByOtherOperator;
        public float StateAgeSeconds => _lastStateReceivedRealtime > 0 ? Time.realtimeSinceStartup - _lastStateReceivedRealtime : float.PositiveInfinity;
        public int OperatorCommandsSent { get; private set; }
        public string LastCommandStatus { get; private set; } = "No operator command";

        [SerializeField] private int activeNodeIndex = 0;
        public int ActiveNodeIndex => activeNodeIndex;

        [SerializeField] private float latencyMs = -1f;
        public float LatencyMs => latencyMs;

        [Header("Swarm Mesh Telemetry")]
        public List<DiscoveredPeerData> DiscoveredSwarmPeers = new List<DiscoveredPeerData>();

        [Header("Events")]
        public UnityEvent OnConnected = new UnityEvent();
        public UnityEvent OnDisconnected = new UnityEvent();
        public UnityEvent<RobotStateSnapshot> OnStateReceived = new UnityEvent<RobotStateSnapshot>();
        public UnityEvent<List<DiscoveredPeerData>> OnSwarmUpdated = new UnityEvent<List<DiscoveredPeerData>>();
        public UnityEvent<string> OnRobotSwitched = new UnityEvent<string>();
        public UnityEvent OnFleetUpdated = new UnityEvent();

        private static readonly HttpClient _httpClient = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(2000) };

        private ClientWebSocket _webSocket;
        private CancellationTokenSource _cts;
        private readonly SemaphoreSlim _wsSendLock = new SemaphoreSlim(1, 1);
        private readonly Queue<Action> _mainThreadQueue = new Queue<Action>();
        private readonly object _queueLock = new object();
        private RobotStateSnapshot _latestState = new RobotStateSnapshot();
        public RobotStateSnapshot LatestState => _latestState;
        public string LastTelemetryError { get; private set; } = "";
        public string LastRawState { get; private set; }
        public string LastReportedCommandRx { get; private set; } = "unreported";
        public string LastCommandAck { get; private set; } = "No Jetson ACK (requires updated backend)";

        // Phase P1: Strict separation of view_node_uid, control_node_uid, coordinator_uid & source fencing
        public string ViewNodeUid => VResqNodeRegistry.Shared.ViewNodeUid;
        public string ControlNodeUid => VResqNodeRegistry.Shared.ControlNodeUid;
        public string CoordinatorUid => VResqNodeRegistry.Shared.CoordinatorUid;
        public int ActiveEndpointGeneration => VResqNodeRegistry.Shared.ActiveEndpointGeneration;
        public string SelectedNodeUid => selectedNodeUid;
        public VResqNodeEntry ActiveRegistryEntry => VResqNodeRegistry.Shared.GetNode(!string.IsNullOrEmpty(selectedNodeUid) ? selectedNodeUid : ViewNodeUid);

        private float _swarmPollTimer = 0f;
        private float _fleetProbeTimer = 0f;
        private float _stateFallbackPollTimer = 0f;
        private float _wsHeartbeatTimer = 0f;
        private float _lastStateReceivedRealtime = 0f;
        private bool _probingFleet = false;
        private bool _pollingStateHttp = false;
        private float _leaseTimer;
        private volatile bool _authenticated;
        private int _connectionGeneration;
        private int _boundWsRegistryGen = -1;
        private string _operatorToken;
        public string LastWebSocketError { get; private set; } = "";

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                bool thisIsHudRoot = GetComponent<RescueRobotVRHUD>() != null;
                bool existingIsHudRoot = Instance.GetComponent<RescueRobotVRHUD>() != null;
                if (thisIsHudRoot && !existingIsHudRoot)
                {
                    VResqClient stale = Instance;
                    Instance = this;
                    Destroy(stale);
                    return;
                }

                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            // Saved endpoints are probe candidates, not live control targets.
            robotIp = "";
            discovery = GetComponent<VResqAutoDiscovery>();
            if (discovery != null) discovery.OnFleetDiscovered.AddListener(HandleDiscoveredFleet);

            // Immediately probe all fleet nodes in parallel and poll initial state
            _ = ProbeFleetNodesAsync(initialStartup: true);
            _ = PollStateFallbackAsync();
            _ = PollSwarmPeersAsync();

            if (connectOnStart)
            {
                Connect();
            }
        }

        public void SyncWithFrameworkConfig()
        {
            var cfg = VResqFrameworkConfig.Instance;
            if (cfg != null && cfg.Profile.fleetNodes != null && cfg.Profile.fleetNodes.Length > 0)
            {
                int idx = Mathf.Clamp(cfg.Profile.defaultNodeIndex, 0, cfg.Profile.fleetNodes.Length - 1);
                activeNodeIndex = idx;
                robotIp = cfg.Profile.fleetNodes[idx].ipAddress;
                port = cfg.Profile.fleetNodes[idx].port;
            }
        }

        private void Update()
        {
            PumpMainThreadQueue();
            if (isConnected && _lastStateReceivedRealtime > 0f &&
                Time.realtimeSinceStartup - _lastStateReceivedRealtime > 3f)
                SetConnected(false);

            _leaseTimer += Time.unscaledDeltaTime;
            if (_authenticated && ControlLeaseRequested && _leaseTimer >= 0.3f)
            {
                _leaseTimer = 0f;
                bool estopActive = _latestState != null && (_latestState.estop || (_latestState.safety != null && _latestState.safety.estop_latched));
                if (!estopActive)
                {
                    bool needAcquire = _latestState == null || !IsMotionAuthorizedForMe;
                    _ = SendRawJsonAsync(needAcquire
                        ? "{\"type\":\"lease\",\"ttl_s\":1.2,\"takeover\":true}"
                        : "{\"type\":\"renew\",\"ttl_s\":1.2}");
                }
            }

            // 1. Periodic Swarm API Poll every 2.5 seconds
            _swarmPollTimer += Time.deltaTime;
            if (_swarmPollTimer >= 2.5f)
            {
                _swarmPollTimer = 0f;
                _ = PollSwarmPeersAsync();
            }

            // 2. Periodic Multi-Node Fleet Health Probe every 2.0 seconds
            _fleetProbeTimer += Time.deltaTime;
            if (_fleetProbeTimer >= 2.0f && !_probingFleet)
            {
                _fleetProbeTimer = 0f;
                _ = ProbeFleetNodesAsync(initialStartup: false);
            }

            // 3. HTTP /api/state poll every 0.25s if WebSocket hasn't pushed state recently
            _stateFallbackPollTimer += Time.deltaTime;
            if (!_pollingStateHttp && (_stateFallbackPollTimer >= 2f ||
                (_stateFallbackPollTimer >= 0.25f && Time.realtimeSinceStartup - _lastStateReceivedRealtime > 0.20f)))
            {
                _stateFallbackPollTimer = 0f;
                _ = PollStateFallbackAsync();
            }

            // 4. WebSocket state keepalive request if idle (FastAPI /ws replies with state on incoming message)
            _wsHeartbeatTimer += Time.deltaTime;
            if (_wsHeartbeatTimer >= 0.15f && _webSocket != null && _webSocket.State == WebSocketState.Open && (Time.realtimeSinceStartup - _lastStateReceivedRealtime > 0.14f))
            {
                _wsHeartbeatTimer = 0f;
                _ = SendRawJsonAsync("{\"type\":\"ping\"}");
            }
        }

        public void PumpMainThreadQueue()
        {
            while (true)
            {
                Action action = null;
                lock (_queueLock)
                {
                    if (_mainThreadQueue.Count > 0)
                    {
                        action = _mainThreadQueue.Dequeue();
                    }
                }
                if (action == null) break;
                try
                {
                    action.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[VResQ MainThreadQueue] {ex.Message}");
                }
            }
        }

        private void OnDestroy()
        {
            if (discovery != null) discovery.OnFleetDiscovered.RemoveListener(HandleDiscoveredFleet);
            Disconnect();
            if (Instance == this) Instance = null;
        }

        public void Connect()
        {
            if (string.IsNullOrWhiteSpace(robotIp)) return;
            Disconnect();
            _cts = new CancellationTokenSource();
            _operatorToken = Environment.GetEnvironmentVariable("VRESQ_OPERATOR_TOKEN") ?? "";
            var token = _cts.Token;
            string ip = robotIp;
            int p = port;
            Task.Run(() => WebSocketLoopAsync(ip, p, token));
        }

        public void Disconnect()
        {
            _connectionGeneration++;
            _boundWsRegistryGen = -1;
            _authenticated = false;
            AssignedWsOwner = "";
            ControlLeaseRequested = false;
            GetComponent<VResQ.Control.VResqTeleopController>()?.SetDriveArmed(false);
            VResqNodeRegistry.Shared.RevokeControlLease("client_disconnect");
            if (!string.IsNullOrEmpty(selectedNodeUid))
                VResqNodeRegistry.Shared.MarkNodeDisconnected(selectedNodeUid, "client_disconnect");
            LastReportedCommandRx = "unreported";
            LastCommandAck = "No Jetson ACK (requires updated backend)";
            OperatorCommandsSent = 0;
            _lastStateReceivedRealtime = 0;
            _cts?.Cancel();
            if (_webSocket != null)
            {
                try
                {
                    if (_webSocket.State == WebSocketState.Open || _webSocket.State == WebSocketState.Connecting)
                    {
                        _webSocket.Abort();
                    }
                    _webSocket.Dispose();
                }
                catch { }
                _webSocket = null;
            }
            SetConnected(false);
        }

        public void SwitchToNodeIndex(int index)
        {
            var cfg = VResqFrameworkConfig.Instance;
            if (cfg != null && cfg.Profile.fleetNodes != null && index >= 0 && index < cfg.Profile.fleetNodes.Length)
            {
                activeNodeIndex = index;
                cfg.Profile.defaultNodeIndex = index;
                var endpoint = cfg.Profile.fleetNodes[index];
                SwitchRobot(endpoint.ipAddress, endpoint.port);
            }
        }

        private bool operatorSelectedEndpoint;
        private VResqAutoDiscovery discovery;
        private string selectedNodeUid = "";

        private void HandleDiscoveredFleet(List<DiscoveredRobot> fleet)
        {
            if (fleet == null || fleet.Count == 0) return;

            var cfg = VResqFrameworkConfig.Instance;
            if (cfg != null)
            {
                var merged = new List<RobotNodeEndpoint>(cfg.Profile.fleetNodes ?? Array.Empty<RobotNodeEndpoint>());
                foreach (var d in fleet)
                {
                    if (d == null || string.IsNullOrEmpty(d.ipAddress)) continue;
                    var reg = !string.IsNullOrEmpty(d.nodeUid) ? VResqNodeRegistry.Shared.GetNode(d.nodeUid) : null;
                    if (reg != null && (reg.hasDuplicateUidConflict || reg.state == VResqNodeState.IdentityMismatch)) continue;
                    VResqAutoDiscovery.MergeEndpoint(merged, d);
                }
                if (merged.Count > 0)
                {
                    cfg.Profile.fleetNodes = merged.ToArray();
                    OnFleetUpdated?.Invoke();
                }
            }

            if (isConnected) return;

            if (!string.IsNullOrEmpty(selectedNodeUid))
            {
                var regNode = VResqNodeRegistry.Shared.GetNode(selectedNodeUid);
                if (regNode != null && (regNode.hasDuplicateUidConflict || regNode.state == VResqNodeState.IdentityMismatch))
                {
                    LastCommandStatus = "Auto-reconnect blocked: " + (regNode.hasDuplicateUidConflict ? regNode.conflictReason : "identity_mismatch");
                    return;
                }
                var recovered = fleet.Find(n => n.nodeUid == selectedNodeUid);
                if (recovered != null && (robotIp != recovered.ipAddress || port != recovered.port))
                    SwitchRobot(recovered.ipAddress, recovered.port);
                return;
            }

            if (Application.isPlaying && connectOnStart && !operatorSelectedEndpoint && string.IsNullOrEmpty(robotIp))
            {
                DiscoveredRobot best = fleet.Find(n => n != null && !string.IsNullOrEmpty(n.role) &&
                    (n.role.IndexOf("dashboard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.role.IndexOf("leader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.robotId == 1));
                if (best == null) best = fleet.Find(n => n != null && !string.IsNullOrEmpty(n.ipAddress));
                if (best != null)
                {
                    var reg = !string.IsNullOrEmpty(best.nodeUid) ? VResqNodeRegistry.Shared.GetNode(best.nodeUid) : null;
                    if (reg == null || (!reg.hasDuplicateUidConflict && reg.state != VResqNodeState.IdentityMismatch))
                    {
                        SwitchRobot(best.ipAddress, best.port > 0 ? best.port : 8000);
                        operatorSelectedEndpoint = false;
                    }
                }
            }
        }
        /// <summary>
        /// Explicitly requests backend motion control lease on the currently viewed node (with cooperative idle takeover).
        /// Blocked if canonical registry detects duplicate_uid_conflict or identity_mismatch.
        /// </summary>
        public bool RequestControlLease(bool takeover = true)
        {
            var regEntry = ActiveRegistryEntry;
            if (regEntry != null && (regEntry.hasDuplicateUidConflict || regEntry.state == VResqNodeState.IdentityMismatch))
            {
                ControlLeaseRequested = false;
                LastCommandStatus = "Control lease blocked: " + (regEntry.hasDuplicateUidConflict ? "duplicate_uid_conflict" : "identity_mismatch");
                return false;
            }
            ControlLeaseRequested = true;
            if (_authenticated && _webSocket != null && _webSocket.State == WebSocketState.Open)
            {
                string tk = takeover ? "true" : "false";
                _ = SendRawJsonAsync($"{{\"type\":\"lease\",\"ttl_s\":1.2,\"takeover\":{tk}}}");
                LastCommandStatus = "Control lease requested on " + robotIp + ":" + port;
                return true;
            }
            LastCommandStatus = "Control lease queued (awaiting authenticated WebSocket)";
            return false;
        }

        public void ReleaseControlLeaseOnDisarm()
        {
            if (!ControlLeaseRequested) return;
            ControlLeaseRequested = false;
            VResqNodeRegistry.Shared.RevokeControlLease("operator_disarmed");
            if (_authenticated && _webSocket != null && _webSocket.State == WebSocketState.Open)
            {
                _ = SendRawJsonAsync("{\"type\":\"release\"}");
            }
        }

        /// <summary>
        /// Explicitly releases backend control lease and returns the active connection to read-only View mode.
        /// </summary>
        public void ReleaseControlLease()
        {
            ControlLeaseRequested = false;
            GetComponent<VResQ.Control.VResqTeleopController>()?.SetDriveArmed(false);
            VResqNodeRegistry.Shared.RevokeControlLease("operator_released");
            if (_authenticated && _webSocket != null && _webSocket.State == WebSocketState.Open)
            {
                _ = SendRawJsonAsync("{\"type\":\"release\"}");
            }
            LastCommandStatus = "Control lease released (read-only view)";
        }

        /// <summary>
        /// P2 Manual Endpoint Connection: parses host:port or http(s)://host:port without hardcoding IPs.
        /// Always opens in read-only View mode and revokes any prior control lease.
        /// </summary>
        public bool ConnectManualEndpoint(string rawHostOrUrl, out string message)
        {
            if (string.IsNullOrWhiteSpace(rawHostOrUrl))
            {
                message = "Endpoint cannot be empty (example: 192.168.1.138:8000)";
                LastCommandStatus = message;
                return false;
            }

            string normalized = rawHostOrUrl.Trim();
            if (!normalized.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "http://" + normalized;
            }

            if (!Uri.TryCreate(normalized, UriKind.Absolute, out Uri uri) || string.IsNullOrWhiteSpace(uri.Host))
            {
                message = "Invalid endpoint format: " + rawHostOrUrl;
                LastCommandStatus = message;
                return false;
            }

            int targetPort = uri.IsDefaultPort ? (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? 443 : 8000) : uri.Port;
            if (targetPort < 1 || targetPort > 65535)
            {
                message = "Invalid port: " + targetPort;
                LastCommandStatus = message;
                return false;
            }

            var existing = VResqNodeRegistry.Shared.FindByEndpoint(uri.Host, targetPort);
            if (existing != null && existing.hasDuplicateUidConflict)
            {
                message = "Blocked by duplicate_uid_conflict on " + existing.nodeUid;
                LastCommandStatus = message;
                return false;
            }

            ReleaseControlLease();
            SwitchRobot(uri.Host, targetPort);
            message = "Connecting read-only to " + uri.Host + ":" + targetPort;
            LastCommandStatus = message;
            return true;
        }

        public void SwitchRobot(string newIp, int newPort = 8000)
        {
            if (string.IsNullOrEmpty(newIp)) return;
            operatorSelectedEndpoint = true;

            var cfg = VResqFrameworkConfig.Instance;
            if (cfg != null && cfg.Profile.fleetNodes != null)
            {
                for (int i = 0; i < cfg.Profile.fleetNodes.Length; i++)
                {
                    if (cfg.Profile.fleetNodes[i].ipAddress == newIp)
                    {
                        activeNodeIndex = i;
                        cfg.Profile.defaultNodeIndex = i;
                        break;
                    }
                }
            }
            selectedNodeUid = cfg?.Profile.fleetNodes == null ? "" :
                Array.Find(cfg.Profile.fleetNodes, n => n != null && n.ipAddress == newIp && n.port == newPort)?.nodeUid ?? "";
            if (string.IsNullOrEmpty(selectedNodeUid))
            {
                selectedNodeUid = VResqNodeRegistry.Shared.FindByEndpoint(newIp, newPort)?.nodeUid ?? "";
            }

            bool changed = (robotIp != newIp || port != newPort);
            if (changed)
            {
                ControlLeaseRequested = false;
                GetComponent<VResQ.Control.VResqTeleopController>()?.SetDriveArmed(false);
                _latestState = new RobotStateSnapshot();
                LastRawState = null;
                VResqNodeRegistry.Shared.RevokeControlLease("switch_robot:" + newIp + ":" + newPort);
            }
            if (!string.IsNullOrEmpty(selectedNodeUid))
            {
                if (VResqNodeRegistry.Shared.GetNode(selectedNodeUid) == null)
                {
                    VResqNodeRegistry.Shared.ReportDiscovery(
                        selectedNodeUid, selectedNodeUid, -1, 0, "", newIp, newPort,
                        "switch_robot", VResqNodeRegistry.NowRealtime());
                }
                VResqNodeRegistry.Shared.SelectViewNode(selectedNodeUid, out _, out _);
            }
            robotIp = newIp;
            port = newPort;

            if (!changed && isConnected) return;

            Debug.Log($"<color=cyan>[VResQ]</color> Switching active robot to {robotIp}:{port}...");
            Disconnect();
            EnqueueMainThread(() =>
            {
                OnRobotSwitched?.Invoke(robotIp);
                Connect();
                _ = PollStateFallbackAsync();
                _ = PollSwarmPeersAsync();
            });
        }

        private int _controlSequence = 0;

        public void SendDriveCommand(float linear, float angular, int servo = 90, float speed = 0.7f, bool estop = false, bool buzzer = false)
        {
            if (float.IsNaN(linear) || float.IsNaN(angular) || float.IsNaN(speed) || float.IsInfinity(linear) || float.IsInfinity(angular) || float.IsInfinity(speed))
            { LastCommandStatus = "Rejected locally: non-finite command"; return; }
            if (!_authenticated || _webSocket == null || _webSocket.State != WebSocketState.Open)
            { LastCommandStatus = "Rejected locally: authenticated WebSocket unavailable"; return; }
            if (!estop && (Mathf.Abs(linear) > .001f || Mathf.Abs(angular) > .001f))
            {
                var regEntry = ActiveRegistryEntry;
                if (regEntry != null && (regEntry.hasDuplicateUidConflict || regEntry.state == VResqNodeState.IdentityMismatch))
                {
                    GetComponent<VResQ.Control.VResqTeleopController>()?.SetDriveArmed(false);
                    LastCommandStatus = "Rejected locally: " + (regEntry.hasDuplicateUidConflict ? "duplicate_uid_conflict" : "identity_mismatch");
                    return;
                }
                var controller = GetComponent<VResQ.Control.VResqTeleopController>();
                if (controller == null || !controller.DriveArmed || controller.NeutralRequired || StateAgeSeconds > 1.2f || !IsMotionAuthorizedForMe)
                { LastCommandStatus = "Rejected locally: disarmed / neutral / stale / lease"; return; }
            }

            _controlSequence++;
            // Serialize on Unity Main Thread
            var payload = new ControlPayload
            {
                sequence = _controlSequence,
                linear = Mathf.Clamp(linear, -1f, 1f),
                angular = Mathf.Clamp(angular, -1f, 1f),
                servo = Mathf.Clamp(servo, 0, 180),
                speed = Mathf.Clamp01(speed),
                estop = estop,
                buzzer = buzzer
            };

            string json = payload.ToJson();
            _ = SendOperatorJsonAsync(json, "drive #" + _controlSequence);
        }

        public void ResetEstop()
        {
            if (_authenticated && _webSocket != null && _webSocket.State == WebSocketState.Open)
            {
                _ = SendOperatorJsonAsync("{\"type\":\"estop_reset\"}", "E-stop reset request");
                _ = SendRawJsonAsync(ControlLeaseRequested ? "{\"type\":\"lease\",\"ttl_s\":1.0}" : "{\"type\":\"ping\"}");
            }
            else if (!string.IsNullOrWhiteSpace(robotIp))
            {
                _ = PostJsonEndpointAsync("/api/estop/reset", "{}", "E-stop reset (HTTP)");
            }
            else
            {
                LastCommandStatus = "Reset requires connected robot";
            }
        }

        public void StopOperatorMotion()
        {
            if (_authenticated) _ = SendOperatorJsonAsync("{\"type\":\"stop\"}", "cancel motion/action");
        }

        public void SendActionCommand(string action)
        {
            if (string.IsNullOrEmpty(action)) return;
            if (action == "back_out") action = "backout";
            if (!_authenticated) { LastCommandStatus = "Action requires operator authentication"; return; }
            if (action == "cancel")
            {
                StopOperatorMotion();
                return;
            }
            if (action == "approach" || action == "backout" || action == "return_home" || action == "auto_survey" || action == "patrol" || action == "turn_left" || action == "turn_right" || action == "wiggle" || action == "clear_path")
            {
                var regEntry = ActiveRegistryEntry;
                if (regEntry != null && (regEntry.hasDuplicateUidConflict || regEntry.state == VResqNodeState.IdentityMismatch))
                {
                    GetComponent<VResQ.Control.VResqTeleopController>()?.SetDriveArmed(false);
                    LastCommandStatus = "Motion action blocked: " + (regEntry.hasDuplicateUidConflict ? "duplicate_uid_conflict" : "identity_mismatch");
                    return;
                }
                var controller = GetComponent<VResQ.Control.VResqTeleopController>();
                if (controller == null || !controller.DriveArmed || StateAgeSeconds > 1.2f || !IsMotionAuthorizedForMe)
                { LastCommandStatus = "Motion action requires armed, fresh, authorized control"; return; }
            }
            Debug.Log($"<color=yellow>[VResQ Action]</color> Sending action: {action}");

            if (_webSocket != null && _webSocket.State == WebSocketState.Open)
            {
                // Serialize on Unity Main Thread
                var payload = new ActionPayload { action = action };
                string json = payload.ToJson();
                _ = SendOperatorJsonAsync(json, "action " + action);
            }
            else
            {
                LastCommandStatus = "Action rejected: WebSocket unavailable";
            }
        }

        public void SendOledPageCommand(int page) => SendOledCommand(page, -1, null);

        public void SendOledCommand(int page, int fx = -1, bool? auto = null)
        {
            if (!_authenticated && string.IsNullOrWhiteSpace(robotIp))
            {
                LastCommandStatus = "OLED command requires connected robot";
                return;
            }
            int safePage = Mathf.Clamp(page, 0, 3);
            int safeFx = fx >= 0 ? Mathf.Clamp(fx, 0, 3) : (_latestState != null ? Mathf.Clamp(_latestState.oled_fx, 0, 3) : 0);
            bool safeAuto = auto.HasValue ? auto.Value : (_latestState != null && _latestState.oled_auto);
            string autoLiteral = safeAuto ? "true" : "false";
            string json = $"{{\"type\":\"oled\",\"page\":{safePage},\"fx\":{safeFx},\"auto\":{autoLiteral}}}";
            if (_authenticated && _webSocket != null && _webSocket.State == WebSocketState.Open)
            {
                _ = SendOperatorJsonAsync(json, $"OLED page {safePage} fx {safeFx} auto={autoLiteral}");
            }
            else if (!string.IsNullOrWhiteSpace(robotIp))
            {
                string path = $"/api/oled/{safePage}?fx={safeFx}&auto={autoLiteral}";
                _ = PostJsonEndpointAsync(path, "{}", $"OLED page {safePage}");
            }
            else
            {
                LastCommandStatus = "OLED command requires operator authentication";
            }
        }

        public void SendBuzzerPulse(float durationSec = 0.45f)
        {
            if (!_authenticated || _webSocket == null || _webSocket.State != WebSocketState.Open)
            {
                LastCommandStatus = "Horn pulse requires active WebSocket";
                return;
            }
            var controller = GetComponent<VResQ.Control.VResqTeleopController>();
            int servo = controller != null ? controller.currentServoDeg : 90;
            float spd = controller != null ? controller.speedScale : 0.75f;
            SendDriveCommand(0f, 0f, servo, spd, estop: false, buzzer: true);
            int ms = Mathf.Clamp(Mathf.RoundToInt(durationSec * 1000f), 120, 1500);
            int gen = _connectionGeneration;
            Task.Run(async () =>
            {
                await Task.Delay(ms);
                EnqueueMainThread(() =>
                {
                    if (gen != _connectionGeneration) return;
                    SendDriveCommand(0f, 0f, servo, spd, estop: false, buzzer: false);
                });
            });
        }

        public void SendSwarmMissionCommand(string action, string formation = null, string scenario = null)
        {
            if (string.IsNullOrEmpty(action)) return;
            var body = new Newtonsoft.Json.Linq.JObject { ["action"] = action };
            if (!string.IsNullOrEmpty(formation)) body["formation"] = formation;
            if (!string.IsNullOrEmpty(scenario)) body["scenario"] = scenario;
            _ = PostJsonEndpointAsync("/api/swarm/mission", body.ToString(Newtonsoft.Json.Formatting.None), "swarm " + action);
        }

        public static string BuildMotorTestPath(string pattern, int pwm, float seconds)
        {
            string p = (pattern ?? "both").Trim().ToLowerInvariant();
            if (p != "left" && p != "right" && p != "both") p = "both";
            int safePwm = Mathf.Clamp(pwm, 60, 220);
            float safeSec = Mathf.Clamp(seconds, 0.15f, 1.0f);
            return $"/api/motor_test/{p}?pwm={safePwm}&seconds={safeSec.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}";
        }

        public void SendMotorTestCommand(string pattern = "both", int pwm = 150, float seconds = 0.30f)
        {
            var regEntry = ActiveRegistryEntry;
            if (regEntry != null && (regEntry.hasDuplicateUidConflict || regEntry.state == VResqNodeState.IdentityMismatch))
            {
                GetComponent<VResQ.Control.VResqTeleopController>()?.SetDriveArmed(false);
                LastCommandStatus = "Motor test blocked: " + (regEntry.hasDuplicateUidConflict ? "duplicate_uid_conflict" : "identity_mismatch");
                return;
            }
            var controller = GetComponent<VResQ.Control.VResqTeleopController>();
            if (!_authenticated || controller == null || !controller.DriveArmed || StateAgeSeconds > 1.2f || LatestState == null || !IsMotionAuthorizedForMe)
            {
                LastCommandStatus = "Motor test blocked: requires armed, fresh, authorized control";
                return;
            }
            string p = (pattern ?? "both").Trim().ToLowerInvariant();
            if (p != "left" && p != "right" && p != "both") p = "both";
            int safePwm = Mathf.Clamp(pwm, 60, 220);
            float safeSec = Mathf.Clamp(seconds, 0.15f, 1.0f);
            if (_webSocket != null && _webSocket.State == WebSocketState.Open)
            {
                string wsJson = $"{{\"type\":\"motor_test\",\"pattern\":\"{p}\",\"pwm\":{safePwm},\"seconds\":{safeSec.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}}}";
                _ = SendOperatorJsonAsync(wsJson, "motor_test " + p);
                return;
            }
            string path = BuildMotorTestPath(p, safePwm, safeSec);
            _ = PostJsonEndpointAsync(path, "{}", "motor_test " + p);
        }

        public void SendAiConfigCommand(bool enabled) => SendAiConfigCommand(enabled, enabled ? "jetson" : "off", -1f);

        public void SendAiConfigCommand(bool enabled, string mode, float confidence)
        {
            var body = new Newtonsoft.Json.Linq.JObject { ["enabled"] = enabled };
            if (!string.IsNullOrEmpty(mode)) body["mode"] = mode;
            if (confidence >= 0.1f && confidence <= 0.99f) body["confidence"] = confidence;
            _ = PostJsonEndpointAsync("/api/ai/config", body.ToString(Newtonsoft.Json.Formatting.None), enabled ? "AI ON" : "AI OFF");
        }

        public void SendAiSnapshotCommand()
        {
            _ = PostJsonEndpointAsync("/api/ai/snapshot", "{}", "AI Forensic Snapshot");
        }

        public static string BuildGimbalJogPayload(float panVel, float tiltVel, bool stop, float dtSec = 0.08f)
        {
            float pv = stop || float.IsNaN(panVel) || float.IsInfinity(panVel) ? 0f : Mathf.Clamp(panVel, -1f, 1f);
            float tv = stop || float.IsNaN(tiltVel) || float.IsInfinity(tiltVel) ? 0f : Mathf.Clamp(tiltVel, -1f, 1f);
            float dt = Mathf.Clamp(float.IsNaN(dtSec) || float.IsInfinity(dtSec) ? 0.08f : dtSec, 0.02f, 0.25f);
            var body = new Newtonsoft.Json.Linq.JObject
            {
                ["servo_type"] = "continuous_360",
                ["pan_vel"] = Math.Round(pv, 3),
                ["tilt_vel"] = Math.Round(tv, 3),
                ["dt_s"] = Math.Round(dt, 3),
                ["stop_gimbal"] = stop
            };
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }

        public static string BuildIrNightVisionPayload(string irLightMode, bool? irNightEnhance = null, bool resetTravel = false)
        {
            var body = new Newtonsoft.Json.Linq.JObject();
            if (!string.IsNullOrEmpty(irLightMode))
            {
                string m = irLightMode.Trim().ToLowerInvariant();
                if (m != "off" && m != "auto" && m != "on") m = "off";
                body["ir_light"] = m;
            }
            if (irNightEnhance.HasValue) body["ir_night_enhance"] = irNightEnhance.Value;
            if (resetTravel) body["reset_gimbal_travel"] = true;
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }

        public void SendGimbalJogCommand(float panVel, float tiltVel, bool stop = false, float dtSec = 0.08f)
        {
            if (string.IsNullOrWhiteSpace(robotIp))
            {
                LastCommandStatus = "Gimbal command requires connected robot";
                return;
            }
            string payload = BuildGimbalJogPayload(panVel, tiltVel, stop, dtSec);
            _ = PostJsonEndpointAsync("/api/vision/command", payload, stop ? "Gimbal STOP" : $"Gimbal JOG ({panVel:F1},{tiltVel:F1})");
        }

        private string _lastIrSystemMode = "off";
        private string _lastIrVisionMode = "off";

        public static string BuildIrSystemControlPayload(string mode, string irVisionMode = null, bool autoCoupleEnhance = true, bool includeWsType = false)
        {
            var body = new Newtonsoft.Json.Linq.JObject();
            if (includeWsType) body["type"] = "ir_control";
            if (!string.IsNullOrEmpty(mode))
            {
                string m = mode.Trim().ToLowerInvariant();
                if (m != "off" && m != "on" && m != "auto") m = "off";
                body["mode"] = m;
            }
            if (!string.IsNullOrEmpty(irVisionMode))
            {
                string vm = irVisionMode.Trim().ToLowerInvariant();
                if (vm != "off" && vm != "mono_clahe" && vm != "green_nvg") vm = "off";
                body["ir_vision_mode"] = vm;
            }
            body["auto_couple_enhance"] = autoCoupleEnhance;
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }

        public void SendIrSystemCommand(string mode, string irVisionMode = null, bool autoCoupleEnhance = true)
        {
            if (string.IsNullOrWhiteSpace(robotIp))
            {
                LastCommandStatus = "IR system command requires connected robot";
                return;
            }
            if (!string.IsNullOrEmpty(mode)) _lastIrSystemMode = mode.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(irVisionMode)) _lastIrVisionMode = irVisionMode.Trim().ToLowerInvariant();

            if (_webSocket != null && _webSocket.State == WebSocketState.Open && _authenticated)
            {
                string wsJson = BuildIrSystemControlPayload(mode, irVisionMode, autoCoupleEnhance, includeWsType: true);
                _ = SendRawJsonAsync(wsJson);
            }
            string httpPayload = BuildIrSystemControlPayload(mode, irVisionMode, autoCoupleEnhance, includeWsType: false);
            string label = !string.IsNullOrEmpty(mode) ? $"IR System ({mode.ToUpperInvariant()})" : $"IR Vision ({irVisionMode})";
            _ = PostJsonEndpointAsync("/api/ir/control", httpPayload, label);
        }

        public string CycleIrSystemMode()
        {
            string cur = LatestState != null && LatestState.ir != null && !string.IsNullOrEmpty(LatestState.ir.ir_system_mode)
                ? LatestState.ir.ir_system_mode.Trim().ToLowerInvariant()
                : _lastIrSystemMode;
            string next = cur == "off" ? "on" : (cur == "on" ? "auto" : "off");
            SendIrSystemCommand(next, null, autoCoupleEnhance: true);
            return next;
        }

        public string CycleIrVisionEnhanceMode()
        {
            string cur = LatestState != null && LatestState.ir != null && !string.IsNullOrEmpty(LatestState.ir.ir_vision_mode)
                ? LatestState.ir.ir_vision_mode.Trim().ToLowerInvariant()
                : _lastIrVisionMode;
            string next = cur == "off" ? "mono_clahe" : (cur == "mono_clahe" ? "green_nvg" : "off");
            SendIrSystemCommand(null, next, autoCoupleEnhance: false);
            return next;
        }

        public void SendIrNightVisionCommand(string irLightMode, bool? irNightEnhance = null, bool resetTravel = false)
        {
            if (string.IsNullOrWhiteSpace(robotIp))
            {
                LastCommandStatus = "IR command requires connected robot";
                return;
            }
            string payload = BuildIrNightVisionPayload(irLightMode, irNightEnhance, resetTravel);
            _ = PostJsonEndpointAsync("/api/vision/command", payload, "IR Night Vision");
        }

        private async Task PostJsonEndpointAsync(string path, string jsonBody, string label)
        {
            string url = $"http://{robotIp}:{port}{path}";
            int gen = _connectionGeneration;
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                    if (!string.IsNullOrEmpty(_operatorToken))
                        req.Headers.Add("X-VResQ-Token", _operatorToken);
                    using (var res = await _httpClient.SendAsync(req))
                    {
                        bool ok = res.IsSuccessStatusCode;
                        int code = (int)res.StatusCode;
                        EnqueueMainThread(() =>
                        {
                            if (gen != _connectionGeneration) return;
                            if (ok) OperatorCommandsSent++;
                            LastCommandStatus = ok ? $"{label} accepted (HTTP {code})" : $"{label} rejected (HTTP {code})";
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                EnqueueMainThread(() =>
                {
                    if (gen != _connectionGeneration) return;
                    LastCommandStatus = $"{label} failed: {ex.Message}";
                });
            }
        }

        private async Task<bool> SendRawJsonAsync(string json)
        {
            ClientWebSocket socket = _webSocket;
            CancellationToken token = _cts != null ? _cts.Token : CancellationToken.None;
            if (socket == null || socket.State != WebSocketState.Open) return false;

            bool locked = false;
            try
            {
                locked = await _wsSendLock.WaitAsync(150, token);
                if (!locked) return false;
                if (!token.IsCancellationRequested && ReferenceEquals(_webSocket, socket) && socket.State == WebSocketState.Open)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(json);
                    using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        deadline.CancelAfter(500);
                        await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, deadline.Token);
                        return true;
                    }
                }
            }
            catch { return false; }
            finally
            {
                if (locked) _wsSendLock.Release();
            }
            return false;
        }

        private async Task SendOperatorJsonAsync(string json, string description)
        {
            int generation = _connectionGeneration;
            bool sent = await SendRawJsonAsync(json);
            EnqueueMainThread(() =>
            {
                if (generation != _connectionGeneration) return;
                if (sent) OperatorCommandsSent++;
                LastCommandStatus = description + (sent ? " sent; awaiting telemetry evidence" : " failed to send");
            });
        }

        public static ClientWebSocket CreateDirectLanWebSocket(string operatorToken = null)
        {
            var ws = new ClientWebSocket();
            ws.Options.Proxy = null; // Bypass Windows/env HTTP_PROXY so LAN robots connect directly
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(5);
            if (!string.IsNullOrEmpty(operatorToken))
                ws.Options.SetRequestHeader("X-VResQ-Token", operatorToken);
            return ws;
        }

        private async Task WebSocketLoopAsync(string targetIp, int targetPort, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                ClientWebSocket ws = null;
                try
                {
                    string wsUrl = $"ws://{targetIp}:{targetPort}/ws";
                    int wsRegistryGen = VResqNodeRegistry.Shared.ActiveEndpointGeneration;
                    int loopConnGen = _connectionGeneration;
                    _boundWsRegistryGen = wsRegistryGen;

                    ws = CreateDirectLanWebSocket(_operatorToken);
                    token.ThrowIfCancellationRequested();
                    _webSocket = ws;

                    using (var connectTimeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(2.5f)))
                    using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, connectTimeoutCts.Token))
                    {
                        await ws.ConnectAsync(new Uri(wsUrl), linkedCts.Token);
                    }

                    EnqueueMainThread(() =>
                    {
                        LastWebSocketError = "";
                        Debug.Log($"<color=green>[VResQ]</color> WebSocket CONNECTED to {targetIp}:{targetPort}!");
                    });

                    await SendRawJsonAsync("{\"type\":\"ping\"}");

                    byte[] buffer = new byte[32768];
                    var ms = new MemoryStream();

                    while (ws != null && ws.State == WebSocketState.Open && !token.IsCancellationRequested)
                    {
                        WebSocketReceiveResult result;
                        ms.SetLength(0);

                        do
                        {
                            result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                            if (result.MessageType == WebSocketMessageType.Close)
                            {
                                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                                break;
                            }
                            ms.Write(buffer, 0, result.Count);
                            if (ms.Length > 2 * 1024 * 1024)
                                throw new InvalidDataException("Robot state message exceeds 2 MB");
                        } while (!result.EndOfMessage);

                        if (result.MessageType == WebSocketMessageType.Text && ms.Length > 0)
                        {
                            string rawJson = Encoding.UTF8.GetString(ms.ToArray());
                            // IMPORTANT: Always parse JsonUtility on the Unity Main Thread!
                            EnqueueMainThread(() =>
                            {
                                if (token.IsCancellationRequested || !ReferenceEquals(_webSocket, ws) || loopConnGen != _connectionGeneration) return;
                                int effectiveGen = _boundWsRegistryGen > 0 ? _boundWsRegistryGen : wsRegistryGen;
                                if (rawJson.Contains("\"type\":\"auth_ok\"") || rawJson.Contains("\"type\": \"auth_ok\""))
                                {
                                    _authenticated = true;
                                    AssignedWsOwner = ExtractJsonStringField(rawJson, "owner");
                                    if (ControlLeaseRequested)
                                        _ = SendRawJsonAsync("{\"type\":\"lease\",\"ttl_s\":1.2,\"takeover\":true}");
                                }
                                else if (rawJson.Contains("\"command_ack\"") && HandleCommandAckFromSource(rawJson, targetIp, targetPort, effectiveGen))
                                {
                                    // Handled command ACK (source-fenced)
                                }
                                else
                                {
                                    ProcessIncomingJsonWithSource(rawJson, updateRttFromDelta: false, targetIp, targetPort, effectiveGen);
                                }
                            });
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    string err = ex.GetBaseException()?.Message ?? ex.Message;
                    EnqueueMainThread(() => { LastWebSocketError = err; });
                }
                finally
                {
                    if (ws != null)
                    {
                        try { ws.Dispose(); } catch { }
                        if (ReferenceEquals(_webSocket, ws))
                        {
                            _webSocket = null;
                            _authenticated = false;
                            AssignedWsOwner = "";
                            SetConnected(false);
                        }
                    }
                }

                if (!autoReconnect || token.IsCancellationRequested) break;
                try { await Task.Delay(1200, token); }
                catch (OperationCanceledException) { break; }
                targetIp = robotIp;
                targetPort = port;
            }
        }

        private void ProcessIncomingJsonOnMainThread(string rawJson, bool updateRttFromDelta)
        {
            ProcessIncomingJsonWithSource(rawJson, updateRttFromDelta, null, -1, -1);
        }

        public bool ProcessIncomingJsonWithSource(string rawJson, bool updateRttFromDelta, string sourceIp, int sourcePort, int expectedRegistryGen)
        {
            if (string.IsNullOrEmpty(rawJson)) return false;

            try
            {
                RobotStateSnapshot state = null;

                // 1. Check if wrapped in {"type": "state", "data": { ... }}
                if (rawJson.Contains("\"data\""))
                {
                    WsStateEnvelope env = JsonUtility.FromJson<WsStateEnvelope>(rawJson);
                    if (env != null && env.data != null)
                    {
                        state = env.data;
                    }
                }

                // 2. Direct /api/state snapshot fallback
                if (state == null && (rawJson.Contains("\"telemetry\"") || rawJson.Contains("\"identity\"")))
                {
                    state = JsonUtility.FromJson<RobotStateSnapshot>(rawJson);
                }

                if (state != null)
                {
                    LastTelemetryError = VResqTelemetryQuality.Validate(state.telemetry);
                    if (!string.IsNullOrEmpty(LastTelemetryError)) return false;

                    // Phase P1: Read-only identity verification & source fencing before accepting state
                    string srcHost = !string.IsNullOrEmpty(sourceIp) ? sourceIp : robotIp;
                    int srcPort = sourcePort > 0 ? sourcePort : port;
                    if (!string.IsNullOrEmpty(srcHost))
                    {
                        var id = (state.identity != null && (!string.IsNullOrEmpty(state.identity.node_uid) || !string.IsNullOrEmpty(state.identity.uid)))
                            ? state.identity
                            : state.node_info;
                        string reportedUid = id != null ? (!string.IsNullOrEmpty(id.node_uid) ? id.node_uid : id.uid) : "";
                        double regNow = VResqNodeRegistry.NowRealtime();
                        int regGen = expectedRegistryGen > 0 ? expectedRegistryGen : VResqNodeRegistry.Shared.ActiveEndpointGeneration;

                        var tCaps = state.telemetry != null ? state.telemetry.capabilities : null;
                        var tGas = state.telemetry != null ? state.telemetry.gas_raw : null;
                        int capBits = state.telemetry != null ? state.telemetry.cap_flags : 0;
                        var reportedCaps = new VResqNodeCapabilities
                        {
                            known = true,
                            hasCamera = state.camera_ready,
                            hasEncoders = (state.telemetry != null && state.telemetry.encoder_enabled) || (tCaps != null && tCaps.encoders) || ((capBits & 0x0020) != 0),
                            hasEsp32 = state.esp32_online || (state.sensor_status != null && state.sensor_status.esp32_online),
                            hasBme280 = (state.telemetry != null && state.telemetry.sensors != null && state.telemetry.sensors.bme280) ||
                                        (state.sensor_status != null && state.sensor_status.bme280),
                            hasMpu6050 = (state.telemetry != null && state.telemetry.sensors != null && state.telemetry.sensors.mpu6050) ||
                                         (state.sensor_status != null && state.sensor_status.mpu6050),
                            hasMq2 = (tCaps != null && tCaps.mq2) || (tGas != null && tGas.mq2_present) || ((capBits & 0x0004) != 0),
                            hasMq135 = (tCaps != null && tCaps.mq135) || (tGas != null && tGas.mq135_present) || ((capBits & 0x0008) != 0),
                            hasGps = (tCaps != null && tCaps.gps_neo_m8n) || ((capBits & 0x0002) != 0),
                            hasBatteryAdc = (tCaps != null && tCaps.battery_adc) || ((capBits & 0x0010) != 0),
                            hasPanTilt = (tCaps != null && tCaps.pan_tilt) || ((capBits & 0x0001) != 0),
                            hasPanTilt360 = (tCaps != null && tCaps.pan_tilt_360) || ((capBits & 0x0080) != 0),
                            hasIrNightVision = (tCaps != null && tCaps.ir_night_vision) || ((capBits & 0x0100) != 0),
                            imuBiasCalibratedFw = (tCaps != null && tCaps.imu_bias_calibrated_fw) || ((capBits & 0x0040) != 0),
                            protocolVersion = state.telemetry != null ? state.telemetry.protocol_version : 0,
                            hasLevel5 = rawJson.Contains("\"level5\"") || rawJson.Contains("\"swarm_summary\"")
                        };

                        if (string.IsNullOrEmpty(selectedNodeUid) && !string.IsNullOrEmpty(reportedUid))
                        {
                            if (expectedRegistryGen > 0 && expectedRegistryGen < VResqNodeRegistry.Shared.ActiveEndpointGeneration)
                            {
                                LastTelemetryError = "Fenced (stale_generation)";
                                return false;
                            }
                            if (VResqNodeRegistry.Shared.GetNode(reportedUid) == null)
                            {
                                VResqNodeRegistry.Shared.ReportDiscovery(
                                    reportedUid,
                                    id != null ? (!string.IsNullOrEmpty(id.node_name) ? id.node_name : id.name) : reportedUid,
                                    id != null ? id.robot_id : -1,
                                    id != null ? id.cluster_id : 0,
                                    id != null ? id.role : "",
                                    srcHost,
                                    srcPort,
                                    "state_identity",
                                    regNow);
                            }
                            selectedNodeUid = reportedUid;
                            VResqNodeRegistry.Shared.SelectViewNode(selectedNodeUid, out regGen, out _);
                            if (string.Equals(srcHost, robotIp, StringComparison.OrdinalIgnoreCase) && srcPort == port)
                                _boundWsRegistryGen = regGen;
                        }

                        if (!string.IsNullOrEmpty(selectedNodeUid))
                        {
                            var regNode = VResqNodeRegistry.Shared.GetNode(selectedNodeUid);
                            if (regNode == null)
                            {
                                VResqNodeRegistry.Shared.ReportDiscovery(
                                    selectedNodeUid, selectedNodeUid, -1, 0, "", srcHost, srcPort, "state_bind", regNow);
                                regNode = VResqNodeRegistry.Shared.GetNode(selectedNodeUid);
                            }
                            if (string.IsNullOrEmpty(VResqNodeRegistry.Shared.ViewNodeUid))
                            {
                                VResqNodeRegistry.Shared.SelectViewNode(selectedNodeUid, out regGen, out _);
                                if (string.Equals(srcHost, robotIp, StringComparison.OrdinalIgnoreCase) && srcPort == port)
                                    _boundWsRegistryGen = regGen;
                            }

                            bool accepted;
                            string fenceReason;
                            if (regNode != null && !regNode.IsIdentityVerified && !string.IsNullOrEmpty(reportedUid))
                            {
                                accepted = VResqNodeRegistry.Shared.VerifyReadOnlyIdentity(
                                    selectedNodeUid, srcHost, srcPort, reportedUid, regGen, regNow, reportedCaps, out fenceReason);
                            }
                            else
                            {
                                accepted = VResqNodeRegistry.Shared.AcceptIncomingSource(
                                    srcHost, srcPort, reportedUid, regGen, regNow, out fenceReason);
                                if (accepted && regNode != null)
                                    regNode.capabilities = reportedCaps;
                            }

                            if (!accepted)
                            {
                                GetComponent<VResQ.Control.VResqTeleopController>()?.SetDriveArmed(false);
                                LastTelemetryError = "Fenced (" + fenceReason + ")";
                                return false;
                            }

                            if (_authenticated && IsMotionAuthorizedForMe)
                                VResqNodeRegistry.Shared.GrantBackendControlLease(selectedNodeUid, out _);
                            else if ((!state.motion_authorized || ControlHeldByOtherOperator) && VResqNodeRegistry.Shared.ControlNodeUid == selectedNodeUid)
                                VResqNodeRegistry.Shared.RevokeControlLease(ControlHeldByOtherOperator ? "lease_taken_by_other_operator" : "backend_motion_unauthorized");
                        }
                    }

                    LastRawState = rawJson;
                    state.ParseRadarPoints(rawJson);
                    _latestState = state;
                    LastReportedCommandRx = (state.telemetry != null && rawJson.Contains("\"esp32_cmd_rx_ok\""))
                        ? state.telemetry.esp32_cmd_rx_ok.ToString()
                        : "unreported";

                    float now = Time.realtimeSinceStartup;
                    _lastStateReceivedRealtime = now;

                    if (!isConnected) SetConnected(true);
                    OnStateReceived?.Invoke(_latestState);
                    return true;
                }
            }
            catch (Exception ex)
            {
                LastTelemetryError = "Malformed telemetry payload";
                Debug.LogWarning($"[VResQ] JSON parse error: {ex.Message}");
            }
            return false;
        }

        public bool HandleCommandAckFromSource(string json, string sourceIp, int sourcePort, int expectedRegistryGen)
        {
            if (expectedRegistryGen > 0 && !string.IsNullOrEmpty(sourceIp) && !string.IsNullOrEmpty(VResqNodeRegistry.Shared.ViewNodeUid))
            {
                if (!VResqNodeRegistry.Shared.AcceptIncomingSource(sourceIp, sourcePort, null, expectedRegistryGen, VResqNodeRegistry.NowRealtime(), out string fenceReason))
                {
                    LastCommandAck = "Fenced ACK (" + fenceReason + ")";
                    return true;
                }
            }
            return HandleCommandAck(json);
        }

        public bool HandleCommandAck(string json)
        {
            try
            {
                var message = Newtonsoft.Json.Linq.JObject.Parse(json);
                if ((string)message["type"] != "command_ack") return false;
                if ((string)message["scope"] != "jetson" || message["accepted"]?.Type != Newtonsoft.Json.Linq.JTokenType.Boolean)
                { LastCommandAck = "Malformed command ACK"; return true; }
                LastCommandAck = "Jetson " + ((bool?)message["accepted"] == true ? "ACCEPTED" : "REJECTED") +
                    " #" + message["sequence"] + " " + message["action"] + " " + message["reason"];
                return true;
            }
            catch (Newtonsoft.Json.JsonException) { return false; }
        }

        private void SetConnected(bool connected)
        {
            EnqueueMainThread(() =>
            {
                if (isConnected != connected)
                {
                    isConnected = connected;
                    if (isConnected) OnConnected?.Invoke();
                    else OnDisconnected?.Invoke();
                }
            });
        }

        private async Task PollStateFallbackAsync()
        {
            if (string.IsNullOrWhiteSpace(robotIp)) return;
            _pollingStateHttp = true;
            try
            {
                string targetIp = robotIp;
                int targetPort = port;
                int generation = _connectionGeneration;
                int pollRegistryGen = VResqNodeRegistry.Shared.ActiveEndpointGeneration;
                string url = $"http://{targetIp}:{targetPort}/api/state";
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string json = await _httpClient.GetStringAsync(url);
                sw.Stop();
                long rtt = sw.ElapsedMilliseconds;

                if (!string.IsNullOrEmpty(json))
                {
                    EnqueueMainThread(() =>
                    {
                        if (generation != _connectionGeneration || targetIp != robotIp || targetPort != port) return;
                        latencyMs = rtt;
                        ProcessIncomingJsonWithSource(json, updateRttFromDelta: false, targetIp, targetPort, pollRegistryGen);
                    });
                }
            }
            catch { }
            finally
            {
                _pollingStateHttp = false;
            }
        }

        private async Task ProbeFleetNodesAsync(bool initialStartup)
        {
            var cfg = VResqFrameworkConfig.Instance;
            if (cfg == null || cfg.Profile.fleetNodes == null) return;

            _probingFleet = true;
            var nodes = cfg.Profile.fleetNodes;
            int count = nodes.Length;

            bool[] onlineResults = new bool[count];
            float[] rttResults = new float[count];
            string[] jsonResults = new string[count];

            Task[] tasks = new Task[count];
            for (int i = 0; i < count; i++)
            {
                int idx = i;
                string ip = nodes[idx].ipAddress;
                int p = nodes[idx].port;

                tasks[i] = Task.Run(async () =>
                {
                    if (string.IsNullOrEmpty(ip)) return;
                    string url = $"http://{ip}:{p}/api/state";
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        string txt = await _httpClient.GetStringAsync(url);
                        sw.Stop();
                        if (!string.IsNullOrEmpty(txt))
                        {
                            onlineResults[idx] = true;
                            rttResults[idx] = sw.ElapsedMilliseconds;
                            jsonResults[idx] = txt;
                        }
                    }
                    catch
                    {
                        onlineResults[idx] = false;
                        rttResults[idx] = 0f;
                        jsonResults[idx] = null;
                    }
                });
            }

            await Task.WhenAll(tasks);

            // Parse all JSON responses on the Unity Main Thread!
            EnqueueMainThread(() =>
            {
                for (int i = 0; i < count && i < nodes.Length; i++)
                {
                    var node = nodes[i];
                    node.isOnline = onlineResults[i];
                    node.lastRttMs = rttResults[i];

                    if (onlineResults[i] && !string.IsNullOrEmpty(jsonResults[i]))
                    {
                        try
                        {
                            var snap = JsonUtility.FromJson<RobotStateSnapshot>(jsonResults[i]);
                            if (snap != null)
                            {
                                var id = (snap.identity != null && !string.IsNullOrEmpty(snap.identity.node_name)) ? snap.identity : snap.node_info;
                                if (id != null)
                                {
                                    if (!string.IsNullOrEmpty(node.nodeUid) && !string.IsNullOrEmpty(id.node_uid) && node.nodeUid != id.node_uid)
                                    {
                                        node.isOnline = false;
                                        VResqNodeRegistry.Shared.VerifyReadOnlyIdentity(
                                            node.nodeUid,
                                            node.ipAddress,
                                            node.port,
                                            id.node_uid,
                                            VResqNodeRegistry.Shared.ActiveEndpointGeneration,
                                            VResqNodeRegistry.NowRealtime(),
                                            null,
                                            out _);
                                        continue;
                                    }
                                    if (!string.IsNullOrEmpty(id.node_uid)) node.nodeUid = id.node_uid;
                                    node.remoteNodeName = !string.IsNullOrEmpty(id.node_name) ? id.node_name : id.name;
                                    node.remoteRole = id.role;
                                }
                                if (snap.ai_config != null)
                                {
                                    node.detectorFps = snap.ai_config.detector_fps;
                                }
                            }
                        }
                        catch { }
                    }
                }

                // Check if current target robot is online
                bool currentOnline = false;
                for (int i = 0; i < nodes.Length; i++)
                {
                    if (nodes[i].ipAddress == robotIp && nodes[i].isOnline)
                    {
                        currentOnline = true;
                        break;
                    }
                }

                // Only auto-failover if not currently connected over WebSocket (prevents switching robots mid-drive)
                if (!currentOnline && !isConnected && !operatorSelectedEndpoint && string.IsNullOrEmpty(robotIp) &&
                    (connectOnStart || initialStartup))
                {
                    int bestIdx = -1;
                    for (int i = 0; i < nodes.Length; i++)
                    {
                        if (nodes[i].isOnline && nodes[i].detectorFps > 0.1f)
                        {
                            bestIdx = i;
                            break;
                        }
                    }
                    if (bestIdx < 0)
                    {
                        for (int i = 0; i < nodes.Length; i++)
                        {
                            if (nodes[i].isOnline)
                            {
                                bestIdx = i;
                                break;
                            }
                        }
                    }

                    if (bestIdx >= 0)
                    {
                        Debug.Log($"<color=cyan>[VResQ Seamless Auto-Failover]</color> Target {robotIp} offline -> switching to online {nodes[bestIdx].displayName} ({nodes[bestIdx].ipAddress})!");
                        SwitchToNodeIndex(bestIdx);
                        operatorSelectedEndpoint = false;
                    }
                }

                OnFleetUpdated?.Invoke();
                _probingFleet = false;
            });
        }

        private async Task PollSwarmPeersAsync()
        {
            if (string.IsNullOrWhiteSpace(robotIp)) return;
            try
            {
                string url = $"http://{robotIp}:{port}/api/swarm";
                string json = await _httpClient.GetStringAsync(url);
                if (!string.IsNullOrEmpty(json))
                {
                    EnqueueMainThread(() =>
                    {
                        try
                        {
                            SwarmApiResponse resp = JsonUtility.FromJson<SwarmApiResponse>(json);
                            if (resp != null && resp.local_node != null &&
                                !string.IsNullOrEmpty(resp.local_node.node_uid) &&
                                !string.IsNullOrEmpty(resp.local_node.role) &&
                                (resp.local_node.role.IndexOf("dashboard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 resp.local_node.role.IndexOf("leader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 resp.local_node.role.IndexOf("coordinator", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                VResqNodeRegistry.Shared.SetVerifiedCoordinator(resp.local_node.node_uid);
                            }
                            if (resp != null && resp.discovered != null)
                            {
                                DiscoveredSwarmPeers = new List<DiscoveredPeerData>(resp.discovered);
                                OnSwarmUpdated?.Invoke(DiscoveredSwarmPeers);

                                // Feed verified swarm peers with canonical node_uid into VResqNodeRegistry
                                double swarmNow = VResqNodeRegistry.NowRealtime();
                                foreach (var peer in resp.discovered)
                                {
                                    string peerUid = !string.IsNullOrEmpty(peer.node_uid) ? peer.node_uid
                                        : (peer.properties != null ? (!string.IsNullOrEmpty(peer.properties.node_uid) ? peer.properties.node_uid : peer.properties.uid) : "");
                                    string pIp = (peer.ips != null && peer.ips.Length > 0) ? peer.ips[0] : peer.ip;
                                    if (string.IsNullOrEmpty(pIp) && !string.IsNullOrEmpty(peer.server))
                                        pIp = peer.server.Split(':')[0];
                                    if (!string.IsNullOrEmpty(peerUid) && !string.IsNullOrEmpty(pIp))
                                    {
                                        VResqNodeRegistry.Shared.ReportDiscovery(
                                            peerUid,
                                            !string.IsNullOrEmpty(peer.node_name) ? peer.node_name : peer.name,
                                            peer.robot_id,
                                            0,
                                            peer.properties != null ? peer.properties.role : peer.role,
                                            pIp,
                                            peer.port > 0 ? peer.port : 8000,
                                            "swarm_gossip",
                                            swarmNow);
                                    }
                                }

                                // Dynamically ingest discovered peers into fleetNodes if not present
                                var cfg = VResqFrameworkConfig.Instance;
                                if (cfg != null && cfg.Profile.fleetNodes != null)
                                {
                                    bool fleetChanged = false;
                                    var currentFleet = new List<RobotNodeEndpoint>(cfg.Profile.fleetNodes);
                                    foreach (var peer in resp.discovered)
                                    {
                                        string peerIp = (peer.ips != null && peer.ips.Length > 0) ? peer.ips[0] : "";
                                        if (string.IsNullOrEmpty(peerIp) && !string.IsNullOrEmpty(peer.server))
                                        {
                                            peerIp = peer.server.Split(':')[0];
                                        }
                                        if (string.IsNullOrEmpty(peerIp)) continue;

                                        bool exists = false;
                                        foreach (var f in currentFleet)
                                        {
                                            if (f.ipAddress == peerIp)
                                            {
                                                exists = true;
                                                f.isOnline = true;
                                                f.remoteNodeName = peer.name;
                                                if (peer.properties != null)
                                                {
                                                    f.remoteRole = peer.properties.role;
                                                }
                                                break;
                                            }
                                        }
                                        if (!exists)
                                        {
                                            var newEndpoint = new RobotNodeEndpoint
                                            {
                                                displayName = !string.IsNullOrEmpty(peer.name) ? peer.name.ToUpper() : "SWARM NODE",
                                                roleLabel = (peer.properties != null && !string.IsNullOrEmpty(peer.properties.role)) ? peer.properties.role.ToUpper() : "FOLLOWER",
                                                ipAddress = peerIp,
                                                port = peer.port > 0 ? peer.port : 8000,
                                                isOnline = true,
                                                remoteNodeName = peer.name,
                                                remoteRole = (peer.properties != null) ? peer.properties.role : ""
                                            };
                                            currentFleet.Add(newEndpoint);
                                            fleetChanged = true;
                                            Debug.Log($"<color=cyan>[VResQ Swarm Discovery]</color> Auto-registered discovered node {newEndpoint.displayName} ({peerIp}) into Fleet!");
                                        }
                                    }
                                    if (fleetChanged)
                                    {
                                        cfg.Profile.fleetNodes = currentFleet.ToArray();
                                        OnFleetUpdated?.Invoke();
                                    }
                                }
                            }
                        }
                        catch { }
                    });
                }
            }
            catch { }
        }

        public static string ExtractJsonStringField(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key)) return "";
            string token = "\"" + key + "\"";
            int idx = json.IndexOf(token, StringComparison.Ordinal);
            if (idx < 0) return "";
            int colon = json.IndexOf(':', idx + token.Length);
            if (colon < 0) return "";
            int q1 = json.IndexOf('"', colon + 1);
            if (q1 < 0) return "";
            int q2 = json.IndexOf('"', q1 + 1);
            if (q2 < 0) return "";
            return json.Substring(q1 + 1, q2 - q1 - 1);
        }

        private void EnqueueMainThread(Action action)
        {
            lock (_queueLock)
            {
                _mainThreadQueue.Enqueue(action);
            }
        }
    }
}
