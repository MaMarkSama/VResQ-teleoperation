using System;
using System.Collections.Generic;
using UnityEngine;
using VResQ.Core;
using VResQ.Video;

namespace VResQ.SwarmCommandCenter.Networking
{
    public enum ConnectionMode
    {
        AUTO_LOCAL = 0,
        SELECTED_INTERFACE = 1,
        MANUAL_ENDPOINT = 2,
        REMOTE_VPN = 3,
        OFFLINE_SIMULATION = 4,
        READ_ONLY_REPLAY = 5
    }

    public enum ConnectionState
    {
        DISCONNECTED = 0,
        DISCOVERING = 1,
        PAIRING_REQUIRED = 2,
        AUTHENTICATING = 3,
        CONNECTED = 4,
        DEGRADED = 5,
        STALE = 6,
        RECONNECTING = 7,
        INCOMPATIBLE = 8,
        QUARANTINED = 9
    }

    [Serializable]
    public class ConnectionProfile
    {
        public string profileId = "default";
        public string displayName = "Auto Local Fleet";
        public ConnectionMode mode = ConnectionMode.AUTO_LOCAL;
        public string targetFleetId = "default-local";
        public string manualEndpointUrl = ""; // Hostname or URL, never hardcoded in source
        public string preferredInterfaceId = "";
        public bool requireTls = false;
        public bool remoteReadOnlyDefault = true;
    }

    /// <summary>
    /// Phase N3: Smart Connection Manager.
    /// Supports 6 connection modes, 10 explicit states, bounded exponential backoff with jitter,
    /// RTT/jitter/packet-loss health tracking, endpoint resolution without hardcoded IPs,
    /// and strict control-lease invalidation on endpoint switch or disconnect.
    /// </summary>
    public class VResqConnectionManager : MonoBehaviour
    {
        public static VResqConnectionManager Instance { get; private set; }

        [Header("Dependencies")]
        public NetworkInterfaceManager interfaceManager;
        public DynamicRobotDiscoveryService discoveryService;
        public VResqSwarmApiClient apiClient;
        public OperatorModeManager operatorModeManager;

        [Header("Unified Dependent Clients (Task 3 — Single Endpoint Authority)")]
        public VResqClient legacyTeleopClient;
        public VResqCameraReceiver legacyCameraReceiver;
        public VResqLevel5Adapter level5Adapter;

        [Header("Retry & Backoff Policy")]
        public int maxRetries = 8;
        public float baseBackoffSeconds = 1.0f;
        public float maxBackoffSeconds = 15.0f;
        public float staleThresholdSeconds = 5.0f;

        [SerializeField] private ConnectionMode currentMode = ConnectionMode.AUTO_LOCAL;
        [SerializeField] private ConnectionState currentState = ConnectionState.DISCONNECTED;
        [SerializeField] private string activeEndpointUrl = "";
        [SerializeField] private string activeFleetId = "default-local";

        public ConnectionMode CurrentMode => currentMode;
        public ConnectionState CurrentState => currentState;
        public string ActiveEndpointUrl => activeEndpointUrl;
        public string ActiveFleetId => activeFleetId;
        public int RetryAttempt { get; private set; }
        public int LeaseInvalidationCount { get; private set; }
        public float LastRttMs { get; private set; } = -1f;
        public float JitterMs { get; private set; } = 0f;
        public float MeasuredPacketLossPct { get; private set; } = 0f;
        public bool ActiveControlLeaseValid { get; private set; } = false;

        private readonly List<ConnectionProfile> _profiles = new List<ConnectionProfile>();
        private readonly System.Random _rng = new System.Random();

        public IReadOnlyList<ConnectionProfile> Profiles => _profiles;

        public event Action<ConnectionState, ConnectionState> OnStateChanged;
        public event Action<string> OnControlLeaseInvalidated;
        public event Action<string, int, string> OnEndpointChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnEnable()
        {
            if (interfaceManager != null)
                interfaceManager.OnNetworkChanged += HandleInterfaceChanged;
        }

        private void OnDisable()
        {
            if (interfaceManager != null)
                interfaceManager.OnNetworkChanged -= HandleInterfaceChanged;
        }

        private void HandleInterfaceChanged(string sig)
        {
            if (currentMode == ConnectionMode.OFFLINE_SIMULATION || currentMode == ConnectionMode.READ_ONLY_REPLAY)
                return;
            VResqNodeRegistry.Shared.MarkAllOffline("interface_changed:" + sig);
            InvalidateActiveControlLease("Network interface changed (" + sig + ")");
            SetState(ConnectionState.RECONNECTING);
        }

        public void SetConnectionMode(ConnectionMode mode)
        {
            if (currentMode == mode) return;
            currentMode = mode;
            InvalidateActiveControlLease("Connection mode switched to " + mode);

            if (mode == ConnectionMode.OFFLINE_SIMULATION)
            {
                operatorModeManager?.SetMode(OperatorMode.SIMULATION_MODE);
                SetState(ConnectionState.DISCONNECTED);
            }
            else if (mode == ConnectionMode.READ_ONLY_REPLAY)
            {
                operatorModeManager?.SetMode(OperatorMode.REPLAY_MODE);
                SetState(ConnectionState.DISCONNECTED);
            }
            else if (mode == ConnectionMode.AUTO_LOCAL || mode == ConnectionMode.SELECTED_INTERFACE)
            {
                SetState(ConnectionState.DISCOVERING);
            }
        }

        /// <summary>
        /// Resolves a manual hostname/URL (e.g. "http://vresq-node-zero.local:8000" or "172.20.10.4:8000")
        /// without requiring code edits or rebuilds. Always invalidates any prior active control lease.
        /// </summary>
        public bool ConnectManualEndpoint(string rawHostOrUrl, string expectedNodeUid, bool isRemoteVpn, out string error)
        {
            if (string.IsNullOrWhiteSpace(rawHostOrUrl))
            {
                error = "Endpoint hostname or URL cannot be empty.";
                return false;
            }

            string normalized = rawHostOrUrl.Trim();
            if (!normalized.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                normalized = (isRemoteVpn ? "https://" : "http://") + normalized;
            }

            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
            {
                error = "Invalid endpoint URL: " + rawHostOrUrl;
                return false;
            }

            // Refuse transmitting credentials to untrusted discovered devices
            if (!string.IsNullOrEmpty(expectedNodeUid) && discoveryService != null)
            {
                if (discoveryService.Devices.TryGetValue(expectedNodeUid, out var dev))
                {
                    if (dev.trustState == NodeTrustState.Revoked || dev.trustState == NodeTrustState.Quarantined)
                    {
                        SetState(ConnectionState.QUARANTINED);
                        error = "Device " + expectedNodeUid + " is " + dev.trustState + " and cannot be connected.";
                        return false;
                    }
                    if (dev.trustState == NodeTrustState.UntrustedDiscovered)
                    {
                        SetState(ConnectionState.PAIRING_REQUIRED);
                        error = "Device " + expectedNodeUid + " requires explicit pairing before connection.";
                        return false;
                    }
                }
            }

            // Phase P1: Block connection if canonical registry flagged a duplicate-UID conflict
            if (!string.IsNullOrEmpty(expectedNodeUid))
            {
                var regNode = VResqNodeRegistry.Shared.GetNode(expectedNodeUid);
                if (regNode != null && regNode.hasDuplicateUidConflict)
                {
                    SetState(ConnectionState.QUARANTINED);
                    error = "Duplicate UID conflict on " + expectedNodeUid + " (" + regNode.conflictReason + "); resolve conflict before connecting.";
                    return false;
                }
            }

            // Changing endpoints ALWAYS invalidates active control leases
            InvalidateActiveControlLease("Endpoint changed to " + uri.Host + ":" + uri.Port);
            activeEndpointUrl = uri.GetLeftPart(UriPartial.Authority);
            currentMode = isRemoteVpn ? ConnectionMode.REMOTE_VPN : ConnectionMode.MANUAL_ENDPOINT;

            int resolvedPort = uri.IsDefaultPort ? (uri.Scheme == "https" ? 443 : 8000) : uri.Port;
            if (!string.IsNullOrEmpty(expectedNodeUid))
            {
                if (VResqNodeRegistry.Shared.GetNode(expectedNodeUid) == null)
                {
                    VResqNodeRegistry.Shared.ReportDiscovery(
                        expectedNodeUid, expectedNodeUid, -1, 0, "", uri.Host, resolvedPort,
                        isRemoteVpn ? "remote_vpn" : "manual_endpoint", VResqNodeRegistry.NowRealtime(), uri.Scheme);
                }
                VResqNodeRegistry.Shared.SelectViewNode(expectedNodeUid, out _, out _);
            }
            PropagateEndpointToAllClients(uri.Host, resolvedPort, activeEndpointUrl);

            SetState(ConnectionState.AUTHENTICATING);
            error = "";
            return true;
        }

        /// <summary>
        /// Task 3: Atomically updates every dependent Unity client (API, Teleop, Camera, Level5Adapter)
        /// from this unified ConnectionManager so no subsystem retains a stale hardcoded IP.
        /// </summary>
        public void PropagateEndpointToAllClients(string host, int port, string baseUrl)
        {
            if (apiClient != null)
            {
                apiClient.coordinatorHost = host;
                apiClient.coordinatorPort = port;
            }
            if (legacyTeleopClient != null)
            {
                legacyTeleopClient.robotIp = host;
                legacyTeleopClient.port = port;
            }
            if (legacyCameraReceiver != null)
            {
                legacyCameraReceiver.streamUrl = baseUrl + "/api/v1/observation/stream";
            }
            if (level5Adapter != null)
            {
                level5Adapter.baseUrl = baseUrl;
            }
            OnEndpointChanged?.Invoke(host, port, baseUrl);
        }

        public void RecordTelemetrySample(float rttMs, float packetLossPct, bool protocolCompatible)
        {
            if (!protocolCompatible)
            {
                InvalidateActiveControlLease("Protocol version incompatible");
                SetState(ConnectionState.INCOMPATIBLE);
                return;
            }
            if (LastRttMs >= 0f)
                JitterMs = Mathf.Lerp(JitterMs, Mathf.Abs(rttMs - LastRttMs), 0.3f);
            LastRttMs = rttMs;
            MeasuredPacketLossPct = packetLossPct;
            RetryAttempt = 0;
            SetState(packetLossPct > 5f || rttMs > 400f ? ConnectionState.DEGRADED : ConnectionState.CONNECTED);
        }

        public float ComputeNextBackoffWithJitter()
        {
            RetryAttempt = Math.Min(maxRetries, RetryAttempt + 1);
            float exp = Mathf.Min(maxBackoffSeconds, baseBackoffSeconds * Mathf.Pow(1.7f, RetryAttempt - 1));
            float jitter = (float)(_rng.NextDouble() * 0.25 * exp);
            return exp + jitter;
        }

        public void HandleDisconnect(string reason)
        {
            if (!string.IsNullOrEmpty(VResqNodeRegistry.Shared.ViewNodeUid))
                VResqNodeRegistry.Shared.MarkNodeDisconnected(VResqNodeRegistry.Shared.ViewNodeUid, reason);
            InvalidateActiveControlLease("Disconnected: " + reason);
            SetState(RetryAttempt < maxRetries ? ConnectionState.RECONNECTING : ConnectionState.DISCONNECTED);
        }

        public void MarkControlLeaseAcquired() => ActiveControlLeaseValid = true;

        public void InvalidateActiveControlLease(string reason)
        {
            if (ActiveControlLeaseValid) LeaseInvalidationCount++;
            ActiveControlLeaseValid = false;
            VResqNodeRegistry.Shared.RevokeControlLease(reason);
            OnControlLeaseInvalidated?.Invoke(reason);
        }

        public void SetState(ConnectionState next)
        {
            if (currentState == next) return;
            var prev = currentState;
            currentState = next;
            OnStateChanged?.Invoke(prev, next);
        }

        public void RegisterProfile(ConnectionProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.profileId)) return;
            _profiles.RemoveAll(p => p.profileId == profile.profileId);
            _profiles.Add(profile);
        }
    }
}
