using System;
using System.Collections.Generic;
using System.Net;
using UnityEngine;
using VResQ.Core;

namespace VResQ.SwarmCommandCenter.Networking
{
    public enum DiscoverySource
    {
        Mdns,
        DnsSd,
        UdpBeacon,
        ManualEndpoint,
        PairedRecord,
        RemoteDirectory
    }

    public enum NodeTrustState
    {
        UntrustedDiscovered,
        PairedVerified,
        Revoked,
        Quarantined
    }

    [Serializable]
    public class DiscoveredDeviceRecord
    {
        public string nodeUid = "";
        public int robotId = -1;
        public string fleetId = "default-local";
        public string displayName = "";
        public string nodeType = "MOBILE_ROBOT"; // MOBILE_ROBOT | RELAY | COMPUTE | COORDINATOR | OBSERVER | SIMULATED_ROBOT
        public string hostname = "";
        public string currentEndpoint = ""; // Mutable IP/hostname:port
        public string apiVersion = "";
        public string firmwareVersion = "";
        public int capFlags = 0;
        public DiscoverySource discoverySource = DiscoverySource.UdpBeacon;
        public NodeTrustState trustState = NodeTrustState.UntrustedDiscovered;
        public double lastSeenRealtime = -1.0;
        public bool duplicateRobotIdWarning = false;
        public bool duplicateUidConflict = false;
        public int ipChangeCount = 0;
    }

    /// <summary>
    /// Phase N2: Zero-Configuration Robot Discovery Service.
    /// Reuses existing VResqAutoDiscovery (mDNS / UDP beacon 8005 / subnet sweep),
    /// keys all devices by canonical node_uid (treating IP as mutable), tracks DHCP IP changes,
    /// detects duplicate robot_id / node_uid conflicts, blocks public Internet scanning,
    /// and strictly enforces that discovery NEVER implies command authority.
    /// </summary>
    public class DynamicRobotDiscoveryService : MonoBehaviour
    {
        public static DynamicRobotDiscoveryService Instance { get; private set; }

        [Header("Dependencies")]
        public VResqAutoDiscovery legacyDiscovery;
        public NetworkInterfaceManager interfaceManager;

        [Header("Discovery Policy")]
        public float staleAdvertisementSeconds = 20.0f;

        private readonly Dictionary<string, DiscoveredDeviceRecord> _devices = new Dictionary<string, DiscoveredDeviceRecord>(StringComparer.Ordinal);
        private readonly HashSet<string> _pairedUids = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _revokedUids = new HashSet<string>(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, DiscoveredDeviceRecord> Devices => _devices;
        public int DeviceCount => _devices.Count;

        public event Action<DiscoveredDeviceRecord> OnDeviceUpdated;
        public event Action<string> OnDeviceIpChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnEnable()
        {
            if (legacyDiscovery != null)
                legacyDiscovery.OnFleetDiscovered.AddListener(IngestLegacyDiscoveryList);
        }

        private void OnDisable()
        {
            if (legacyDiscovery != null)
                legacyDiscovery.OnFleetDiscovered.RemoveListener(IngestLegacyDiscoveryList);
        }

        public void IngestLegacyDiscoveryList(List<DiscoveredRobot> list)
        {
            if (list == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            foreach (var r in list)
            {
                if (r == null || string.IsNullOrWhiteSpace(r.nodeUid)) continue;
                var src = r.discoveryMethod == "mdns" ? DiscoverySource.Mdns : DiscoverySource.UdpBeacon;
                string endpoint = r.ipAddress + ":" + (r.port > 0 ? r.port : 8000);
                UpsertDiscoveredDevice(new DiscoveredDeviceRecord
                {
                    nodeUid = r.nodeUid,
                    robotId = r.robotId,
                    displayName = r.nodeName,
                    nodeType = InferNodeType(r.role, r.nodeName),
                    hostname = r.ipAddress,
                    currentEndpoint = endpoint,
                    discoverySource = src
                }, now);
            }
        }

        /// <summary>
        /// Upserts a discovered device keyed by node_uid.
        /// Preserves identity & trust across DHCP IP changes; flags duplicate robot_id / UID conflicts.
        /// Discovery NEVER grants trust automatically.
        /// </summary>
        public bool UpsertDiscoveredDevice(DiscoveredDeviceRecord incoming, double nowRealtime)
        {
            if (incoming == null || string.IsNullOrWhiteSpace(incoming.nodeUid))
                return false;

            if (_devices.TryGetValue(incoming.nodeUid, out var existing))
            {
                bool ipChanged = !string.IsNullOrEmpty(existing.currentEndpoint) &&
                                 !string.IsNullOrEmpty(incoming.currentEndpoint) &&
                                 !string.Equals(existing.currentEndpoint, incoming.currentEndpoint, StringComparison.OrdinalIgnoreCase);

                if (ipChanged)
                {
                    existing.ipChangeCount++;
                    existing.currentEndpoint = incoming.currentEndpoint;
                    existing.hostname = incoming.hostname;
                    // If two different endpoints advertise the same UID within 2 seconds, flag potential duplicate UID conflict
                    if (existing.lastSeenRealtime >= 0.0 && (nowRealtime - existing.lastSeenRealtime) < 2.0 &&
                        incoming.discoverySource == existing.discoverySource)
                    {
                        existing.duplicateUidConflict = true;
                    }
                    OnDeviceIpChanged?.Invoke(existing.nodeUid);
                }

                if (!string.IsNullOrEmpty(incoming.displayName)) existing.displayName = incoming.displayName;
                if (incoming.robotId >= 0) existing.robotId = incoming.robotId;
                if (!string.IsNullOrEmpty(incoming.fleetId)) existing.fleetId = incoming.fleetId;
                if (!string.IsNullOrEmpty(incoming.apiVersion)) existing.apiVersion = incoming.apiVersion;
                if (!string.IsNullOrEmpty(incoming.firmwareVersion)) existing.firmwareVersion = incoming.firmwareVersion;
                if (incoming.capFlags != 0) existing.capFlags = incoming.capFlags;
                existing.discoverySource = incoming.discoverySource;
                existing.lastSeenRealtime = nowRealtime;
                existing.trustState = ResolveTrustState(existing.nodeUid);
                RecomputeDuplicateRobotIdWarnings();
                OnDeviceUpdated?.Invoke(existing);
                return true;
            }

            incoming.lastSeenRealtime = nowRealtime;
            incoming.trustState = ResolveTrustState(incoming.nodeUid);
            _devices[incoming.nodeUid] = incoming;
            RecomputeDuplicateRobotIdWarnings();
            OnDeviceUpdated?.Invoke(incoming);
            return true;
        }

        public void PairDevice(string nodeUid)
        {
            if (string.IsNullOrWhiteSpace(nodeUid)) return;
            _revokedUids.Remove(nodeUid);
            _pairedUids.Add(nodeUid);
            if (_devices.TryGetValue(nodeUid, out var d))
            {
                d.trustState = NodeTrustState.PairedVerified;
                OnDeviceUpdated?.Invoke(d);
            }
        }

        public void RevokeDevice(string nodeUid)
        {
            if (string.IsNullOrWhiteSpace(nodeUid)) return;
            _pairedUids.Remove(nodeUid);
            _revokedUids.Add(nodeUid);
            if (_devices.TryGetValue(nodeUid, out var d))
            {
                d.trustState = NodeTrustState.Revoked;
                OnDeviceUpdated?.Invoke(d);
            }
        }

        public bool IsDeviceTrusted(string nodeUid) =>
            !string.IsNullOrWhiteSpace(nodeUid) && _pairedUids.Contains(nodeUid) && !_revokedUids.Contains(nodeUid);

        public int PruneStaleAdvertisements(double nowRealtime)
        {
            var stale = new List<string>();
            foreach (var kv in _devices)
            {
                if (kv.Value.trustState == NodeTrustState.PairedVerified) continue; // Keep paired records
                if (kv.Value.lastSeenRealtime >= 0.0 && (nowRealtime - kv.Value.lastSeenRealtime) > staleAdvertisementSeconds)
                    stale.Add(kv.Key);
            }
            foreach (var uid in stale) _devices.Remove(uid);
            return stale.Count;
        }

        /// <summary>Safety guard: ensures local discovery NEVER scans arbitrary public Internet IPs.</summary>
        public static bool IsPrivateOrLocalIpv4(string ipStr)
        {
            if (!IPAddress.TryParse(ipStr, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                return false;
            byte[] b = ip.GetAddressBytes();
            if (b[0] == 10) return true;                                // 10.0.0.0/8 (LAN / WireGuard)
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;   // 172.16.0.0/12 (Hotspot / LAN)
            if (b[0] == 192 && b[1] == 168) return true;                // 192.168.0.0/16 (LAN)
            if (b[0] == 169 && b[1] == 254) return true;                // Link-local
            if (b[0] == 127) return true;                               // Loopback
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;  // CGNAT / Tailscale WireGuard
            return false;
        }

        private NodeTrustState ResolveTrustState(string uid)
        {
            if (_revokedUids.Contains(uid)) return NodeTrustState.Revoked;
            if (_pairedUids.Contains(uid)) return NodeTrustState.PairedVerified;
            return NodeTrustState.UntrustedDiscovered;
        }

        private void RecomputeDuplicateRobotIdWarnings()
        {
            var counts = new Dictionary<int, int>();
            foreach (var d in _devices.Values)
            {
                if (d.robotId < 0) continue;
                counts[d.robotId] = counts.TryGetValue(d.robotId, out int c) ? c + 1 : 1;
            }
            foreach (var d in _devices.Values)
                d.duplicateRobotIdWarning = d.robotId >= 0 && counts.TryGetValue(d.robotId, out int c) && c > 1;
        }

        public static string InferNodeType(string role, string name)
        {
            string s = ((role ?? "") + " " + (name ?? "")).ToLowerInvariant();
            if (s.Contains("relay") || s.Contains("node one") || s.Contains("node-one")) return "RELAY";
            if (s.Contains("sim")) return "SIMULATED_ROBOT";
            if (s.Contains("coord") || s.Contains("leader")) return "COORDINATOR";
            if (s.Contains("observer")) return "OBSERVER";
            if (s.Contains("compute")) return "COMPUTE";
            return "MOBILE_ROBOT";
        }
    }
}
