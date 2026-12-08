using System;
using System.Collections.Generic;
using UnityEngine;

namespace VResQ.Core
{
    /// <summary>
    /// Explicit per-node lifecycle state (Plan Section 3).
    /// Separated from HTTP/WS transport state, telemetry age, and motion authority.
    /// </summary>
    public enum VResqNodeState
    {
        Discovered = 0,
        Verifying = 1,
        Connected = 2,
        Stale = 3,
        Offline = 4,
        IdentityMismatch = 5
    }

    [Serializable]
    public class VResqNodeCapabilities
    {
        public bool known = false;
        public bool hasCamera = false;
        public bool hasEncoders = false;
        public bool hasLevel5 = false;
        public bool hasEsp32 = false;
        public bool hasBme280 = false;
        public bool hasMpu6050 = false;
        public bool hasMq2 = false;
        public bool hasMq135 = false;
        public bool hasGps = false;
        public bool hasBatteryAdc = false;
        public bool hasPanTilt = false;
        public bool hasPanTilt360 = false;
        public bool hasIrNightVision = false;
        public bool imuBiasCalibratedFw = false;
        public int protocolVersion = 0;
    }

    [Serializable]
    public class VResqNodeEntry
    {
        // Canonical identity (never changes with DHCP)
        public string nodeUid = "";
        public string displayName = "";
        public int robotId = -1;
        public int clusterId = 0;
        public string role = "";

        // Mutable endpoint metadata
        public string scheme = "http";
        public string host = "";
        public int port = 8000;
        public string discoverySource = "";
        public double lastSeenRealtime = -1.0;
        public double identityVerifiedRealtime = -1.0;
        public double lastTelemetryRealtime = -1.0;

        // Explicit state & conflict/mismatch diagnostics
        public VResqNodeState state = VResqNodeState.Discovered;
        public bool hasDuplicateUidConflict = false;
        public string conflictingEndpoint = "";
        public string conflictReason = "";
        public string mismatchedReportedUid = "";
        public int dhcpChangeCount = 0;

        // Explicitly reported capabilities (never guessed from node name)
        public VResqNodeCapabilities capabilities = new VResqNodeCapabilities();

        public string EndpointAuthority => string.IsNullOrEmpty(host) ? "" : (host + ":" + port);
        public string BaseUrl => string.IsNullOrEmpty(host) ? "" : (scheme + "://" + host + ":" + port);
        public bool IsIdentityVerified => identityVerifiedRealtime >= 0.0 && state != VResqNodeState.IdentityMismatch && !hasDuplicateUidConflict;

        public float TelemetryAgeSeconds(double nowRealtime)
        {
            if (lastTelemetryRealtime < 0.0) return float.PositiveInfinity;
            return (float)Math.Max(0.0, nowRealtime - lastTelemetryRealtime);
        }
    }

    /// <summary>
    /// Phase P1: Canonical UID-keyed Node Registry, Source Fencing, Duplicate-UID Conflict Lockout,
    /// and Strict Role Separation (view_node_uid vs control_node_uid vs coordinator_uid).
    /// Shared across VResqAutoDiscovery, VResqClient, VResqCameraReceiver, and VResqConnectionManager.
    /// </summary>
    public class VResqNodeRegistry
    {
        public static VResqNodeRegistry Shared { get; } = new VResqNodeRegistry();

        private static readonly System.Diagnostics.Stopwatch _monotonicClock = System.Diagnostics.Stopwatch.StartNew();
        public static double NowRealtime() => _monotonicClock.Elapsed.TotalSeconds;

        public double DuplicateConflictWindowSeconds { get; set; } = 15.0;
        public double StaleTelemetrySeconds { get; set; } = 3.5;
        public double OfflineTimeoutSeconds { get; set; } = 10.0;

        private readonly Dictionary<string, VResqNodeEntry> _nodes = new Dictionary<string, VResqNodeEntry>(StringComparer.Ordinal);

        // Strictly separated operational roles (Plan Section 3)
        public string ViewNodeUid { get; private set; } = "";
        public string ControlNodeUid { get; private set; } = "";
        public string CoordinatorUid { get; private set; } = "";

        // Monotonic fencing generation incremented on every view change, DHCP IP change, conflict, or disconnect
        public int ActiveEndpointGeneration { get; private set; } = 1;
        public int FencedDropCount { get; private set; }
        public string LastFenceReason { get; private set; } = "";

        public IReadOnlyDictionary<string, VResqNodeEntry> Nodes => _nodes;
        public int Count => _nodes.Count;

        public event Action<VResqNodeEntry> OnNodeUpdated;
        public event Action<VResqNodeEntry, string> OnConflictDetected;
        public event Action<VResqNodeEntry, string> OnIdentityMismatch;
        public event Action<string, string> OnControlRevoked;
        public event Action<string, int> OnViewChanged;

        public void Clear()
        {
            _nodes.Clear();
            ViewNodeUid = "";
            ControlNodeUid = "";
            CoordinatorUid = "";
            ActiveEndpointGeneration = 1;
            FencedDropCount = 0;
            LastFenceReason = "";
        }

        public VResqNodeEntry GetNode(string nodeUid) =>
            !string.IsNullOrWhiteSpace(nodeUid) && _nodes.TryGetValue(nodeUid, out var e) ? e : null;

        public VResqNodeEntry FindByEndpoint(string host, int port)
        {
            if (string.IsNullOrWhiteSpace(host)) return null;
            foreach (var e in _nodes.Values)
            {
                if (string.Equals(e.host, host, StringComparison.OrdinalIgnoreCase) && e.port == port)
                    return e;
            }
            return null;
        }

        /// <summary>
        /// Registers or updates a discovered node by canonical node_uid.
        /// - If TWO active endpoints concurrently advertise the SAME node_uid: flags duplicate_uid_conflict,
        ///   blocks ARM, revokes control lease, and DOES NOT merge silently.
        /// - If the previous endpoint was Offline/Stale/expired (legitimate DHCP IP change): updates endpoint
        ///   under the SAME node_uid entry, bumps generation (source fencing), revokes control lease,
        ///   and requires read-only re-verification before Connected state.
        /// </summary>
        public bool ReportDiscovery(
            string nodeUid,
            string displayName,
            int robotId,
            int clusterId,
            string role,
            string host,
            int port,
            string discoverySource,
            double nowRealtime,
            string scheme = "http")
        {
            if (string.IsNullOrWhiteSpace(nodeUid) || string.IsNullOrWhiteSpace(host))
                return false;

            int normalizedPort = port > 0 ? port : 8000;
            string incomingAuthority = host.Trim() + ":" + normalizedPort;

            if (_nodes.TryGetValue(nodeUid, out var existing))
            {
                bool sameEndpoint = string.Equals(existing.host, host.Trim(), StringComparison.OrdinalIgnoreCase) &&
                                    existing.port == normalizedPort;

                if (!sameEndpoint && !string.IsNullOrEmpty(existing.host))
                {
                    bool oldEndpointStillActive =
                        existing.state != VResqNodeState.Offline &&
                        existing.state != VResqNodeState.Stale &&
                        existing.lastSeenRealtime >= 0.0 &&
                        (nowRealtime - existing.lastSeenRealtime) <= DuplicateConflictWindowSeconds;

                    if (oldEndpointStillActive)
                    {
                        // Duplicate UID conflict — NEVER merge silently!
                        existing.hasDuplicateUidConflict = true;
                        existing.conflictingEndpoint = incomingAuthority;
                        existing.conflictReason = "duplicate_uid_conflict: " + existing.EndpointAuthority + " vs " + incomingAuthority;
                        if (ControlNodeUid == nodeUid)
                            RevokeControlLease("duplicate_uid_conflict on " + nodeUid);
                        ActiveEndpointGeneration++;
                        LastFenceReason = existing.conflictReason;
                        OnConflictDetected?.Invoke(existing, existing.conflictReason);
                        OnNodeUpdated?.Invoke(existing);
                        return false;
                    }

                    // Legitimate DHCP IP change (old endpoint is Stale/Offline/expired)
                    existing.host = host.Trim();
                    existing.port = normalizedPort;
                    existing.scheme = string.IsNullOrEmpty(scheme) ? "http" : scheme;
                    existing.dhcpChangeCount++;
                    existing.identityVerifiedRealtime = -1.0; // Must re-verify read-only at new IP
                    existing.state = VResqNodeState.Verifying;
                    existing.hasDuplicateUidConflict = false;
                    existing.conflictingEndpoint = "";
                    existing.conflictReason = "";
                    existing.mismatchedReportedUid = "";

                    if (ViewNodeUid == nodeUid || ControlNodeUid == nodeUid)
                    {
                        ActiveEndpointGeneration++;
                        LastFenceReason = "dhcp_ip_changed:" + nodeUid + "->" + incomingAuthority;
                    }
                    if (ControlNodeUid == nodeUid)
                        RevokeControlLease("dhcp_ip_changed to " + incomingAuthority);
                }

                if (!string.IsNullOrWhiteSpace(displayName)) existing.displayName = displayName;
                if (robotId >= 0) existing.robotId = robotId;
                existing.clusterId = clusterId;
                if (!string.IsNullOrWhiteSpace(role)) existing.role = role;
                existing.discoverySource = discoverySource ?? existing.discoverySource;
                existing.lastSeenRealtime = nowRealtime;
                OnNodeUpdated?.Invoke(existing);
                return true;
            }

            var created = new VResqNodeEntry
            {
                nodeUid = nodeUid.Trim(),
                displayName = string.IsNullOrWhiteSpace(displayName) ? nodeUid.Trim() : displayName,
                robotId = robotId,
                clusterId = clusterId,
                role = role ?? "",
                scheme = string.IsNullOrEmpty(scheme) ? "http" : scheme,
                host = host.Trim(),
                port = normalizedPort,
                discoverySource = discoverySource ?? "unknown",
                lastSeenRealtime = nowRealtime,
                state = VResqNodeState.Discovered
            };
            _nodes[created.nodeUid] = created;
            OnNodeUpdated?.Invoke(created);
            return true;
        }

        /// <summary>
        /// Explicitly opens a node for read-only viewing (view_node_uid).
        /// NEVER acquires control_node_uid and NEVER mutates coordinator_uid.
        /// Increments ActiveEndpointGeneration so late packets/frames from the prior node are fenced out.
        /// </summary>
        public bool SelectViewNode(string nodeUid, out int newGeneration, out string reason)
        {
            newGeneration = ActiveEndpointGeneration;
            var node = GetNode(nodeUid);
            if (node == null)
            {
                reason = "unknown_node_uid";
                return false;
            }
            if (ViewNodeUid != node.nodeUid)
            {
                if (!string.IsNullOrEmpty(ControlNodeUid))
                    RevokeControlLease("view_switched_to_" + node.nodeUid);
                ViewNodeUid = node.nodeUid;
                ActiveEndpointGeneration++;
                LastFenceReason = "view_switched:" + node.nodeUid;
                if (node.state == VResqNodeState.Discovered || node.state == VResqNodeState.Offline)
                    node.state = VResqNodeState.Verifying;
                OnViewChanged?.Invoke(ViewNodeUid, ActiveEndpointGeneration);
                OnNodeUpdated?.Invoke(node);
            }
            newGeneration = ActiveEndpointGeneration;
            reason = "ok_view_only";
            return true;
        }

        /// <summary>
        /// Read-only identity verification step: Discovered/Verifying -> Connected (view-only) OR IdentityMismatch.
        /// Detects when an old IP has been reassigned to a different physical robot.
        /// </summary>
        public bool VerifyReadOnlyIdentity(
            string expectedNodeUid,
            string sourceHost,
            int sourcePort,
            string reportedNodeUid,
            int generation,
            double nowRealtime,
            VResqNodeCapabilities reportedCapabilities,
            out string reason)
        {
            if (generation < ActiveEndpointGeneration)
            {
                FencedDropCount++;
                LastFenceReason = "stale_generation_verify";
                reason = "stale_generation";
                return false;
            }

            var node = GetNode(expectedNodeUid);
            if (node == null)
            {
                reason = "unknown_expected_uid";
                return false;
            }

            if (!string.Equals(node.host, sourceHost, StringComparison.OrdinalIgnoreCase) || node.port != sourcePort)
            {
                FencedDropCount++;
                LastFenceReason = "stale_endpoint_verify";
                reason = "stale_endpoint";
                return false;
            }

            if (string.IsNullOrWhiteSpace(reportedNodeUid) || !string.Equals(reportedNodeUid.Trim(), node.nodeUid, StringComparison.Ordinal))
            {
                // Old IP now responds as a different robot! Fence immediately and block ARM.
                node.state = VResqNodeState.IdentityMismatch;
                node.mismatchedReportedUid = reportedNodeUid ?? "";
                node.identityVerifiedRealtime = -1.0;
                ActiveEndpointGeneration++;
                if (ControlNodeUid == node.nodeUid)
                    RevokeControlLease("identity_mismatch: expected " + node.nodeUid + " got " + reportedNodeUid);
                FencedDropCount++;
                LastFenceReason = "identity_mismatch:" + node.nodeUid + "!=" + reportedNodeUid;
                OnIdentityMismatch?.Invoke(node, LastFenceReason);
                OnNodeUpdated?.Invoke(node);
                reason = "identity_mismatch";
                return false;
            }

            if (node.hasDuplicateUidConflict)
            {
                reason = "duplicate_uid_conflict";
                return false;
            }

            node.identityVerifiedRealtime = nowRealtime;
            node.lastSeenRealtime = nowRealtime;
            node.lastTelemetryRealtime = nowRealtime;
            node.mismatchedReportedUid = "";
            node.state = VResqNodeState.Connected;
            if (reportedCapabilities != null)
            {
                node.capabilities = reportedCapabilities;
                node.capabilities.known = true;
            }
            OnNodeUpdated?.Invoke(node);
            reason = "verified_view_only";
            return true;
        }

        /// <summary>
        /// Source fence for every incoming telemetry snapshot, video frame, or command ACK.
        /// Rejects stale generations, mismatched endpoints, mismatched UIDs, and conflicted nodes.
        /// </summary>
        public bool AcceptIncomingSource(
            string sourceHost,
            int sourcePort,
            string reportedNodeUid,
            int generation,
            double nowRealtime,
            out string rejectReason)
        {
            if (generation < ActiveEndpointGeneration)
            {
                FencedDropCount++;
                rejectReason = "stale_generation";
                return false;
            }

            var view = GetNode(ViewNodeUid);
            if (view == null)
            {
                FencedDropCount++;
                rejectReason = "no_active_view_node";
                return false;
            }

            if (!string.Equals(view.host, sourceHost, StringComparison.OrdinalIgnoreCase) || view.port != sourcePort)
            {
                FencedDropCount++;
                rejectReason = "mismatched_source_endpoint";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(reportedNodeUid) && !string.Equals(reportedNodeUid.Trim(), view.nodeUid, StringComparison.Ordinal))
            {
                // Detect live mid-session IP takeover by a different robot
                VerifyReadOnlyIdentity(view.nodeUid, sourceHost, sourcePort, reportedNodeUid, generation, nowRealtime, null, out _);
                rejectReason = "identity_mismatch";
                return false;
            }

            if (view.state == VResqNodeState.IdentityMismatch)
            {
                FencedDropCount++;
                rejectReason = "identity_mismatch";
                return false;
            }

            if (view.hasDuplicateUidConflict)
            {
                FencedDropCount++;
                rejectReason = "duplicate_uid_conflict";
                return false;
            }

            view.lastSeenRealtime = nowRealtime;
            view.lastTelemetryRealtime = nowRealtime;
            if (view.state == VResqNodeState.Stale) view.state = VResqNodeState.Connected;
            rejectReason = "";
            return true;
        }

        /// <summary>
        /// Updates verified Swarm Coordinator UID strictly from backend swarm authority.
        /// Independent of ViewNodeUid and ControlNodeUid.
        /// </summary>
        public void SetVerifiedCoordinator(string coordinatorUid)
        {
            if (string.IsNullOrWhiteSpace(coordinatorUid)) return;
            CoordinatorUid = coordinatorUid.Trim();
        }

        /// <summary>
        /// Records a backend-granted control lease for control_node_uid.
        /// Fails if the node is unverified, stale/offline, mismatched, conflicted, or not currently viewed.
        /// </summary>
        public bool GrantBackendControlLease(string nodeUid, out string rejectReason)
        {
            var node = GetNode(nodeUid);
            if (node == null) { rejectReason = "unknown_node"; return false; }
            if (node.hasDuplicateUidConflict) { rejectReason = "duplicate_uid_conflict"; return false; }
            if (node.state == VResqNodeState.IdentityMismatch) { rejectReason = "identity_mismatch"; return false; }
            if (node.state != VResqNodeState.Connected || !node.IsIdentityVerified) { rejectReason = "node_not_verified_connected"; return false; }
            if (!string.Equals(ViewNodeUid, node.nodeUid, StringComparison.Ordinal)) { rejectReason = "control_target_not_viewed"; return false; }

            ControlNodeUid = node.nodeUid;
            rejectReason = "";
            return true;
        }

        public void RevokeControlLease(string reason)
        {
            if (string.IsNullOrEmpty(ControlNodeUid)) return;
            string prev = ControlNodeUid;
            ControlNodeUid = "";
            LastFenceReason = reason ?? "lease_revoked";
            OnControlRevoked?.Invoke(prev, LastFenceReason);
        }

        /// <summary>
        /// Authoritative client-side ARM gate (Plan Section 3).
        /// Blocks ARM on duplicate UID conflict, identity mismatch, stale/offline telemetry, or missing lease.
        /// </summary>
        public bool CanArmControl(string targetUid, double nowRealtime, out string blockReason)
        {
            if (string.IsNullOrWhiteSpace(targetUid)) { blockReason = "no_target_uid"; return false; }
            var node = GetNode(targetUid);
            if (node == null) { blockReason = "unknown_node"; return false; }
            if (node.hasDuplicateUidConflict) { blockReason = "duplicate_uid_conflict"; return false; }
            if (node.state == VResqNodeState.IdentityMismatch) { blockReason = "identity_mismatch"; return false; }
            if (node.state == VResqNodeState.Stale || node.state == VResqNodeState.Offline) { blockReason = "node_" + node.state.ToString().ToLowerInvariant(); return false; }
            if (!node.IsIdentityVerified || node.state != VResqNodeState.Connected) { blockReason = "identity_not_verified"; return false; }
            if (node.TelemetryAgeSeconds(nowRealtime) > StaleTelemetrySeconds) { blockReason = "telemetry_stale"; return false; }
            if (!string.Equals(ControlNodeUid, node.nodeUid, StringComparison.Ordinal)) { blockReason = "no_backend_control_lease"; return false; }

            blockReason = "";
            return true;
        }

        public void MarkNodeDisconnected(string nodeUid, string reason)
        {
            var node = GetNode(nodeUid);
            if (node == null) return;
            node.state = VResqNodeState.Offline;
            if (ViewNodeUid == nodeUid || ControlNodeUid == nodeUid)
                ActiveEndpointGeneration++;
            if (ControlNodeUid == nodeUid)
                RevokeControlLease("disconnected:" + (reason ?? "link_lost"));
            OnNodeUpdated?.Invoke(node);
        }

        /// <summary>
        /// Marks all active nodes Offline on local network switch (e.g. Wi-Fi -> Hotspot)
        /// so the same node_uid reappearing on a new subnet/DHCP lease is treated as a legitimate
        /// DHCP IP change rather than a false concurrent duplicate-UID conflict.
        /// </summary>
        public void MarkAllOffline(string reason)
        {
            if (!string.IsNullOrEmpty(ControlNodeUid))
                RevokeControlLease(reason ?? "network_changed");
            ActiveEndpointGeneration++;
            LastFenceReason = reason ?? "network_changed";
            foreach (var node in _nodes.Values)
            {
                if (node.state != VResqNodeState.Offline)
                {
                    node.state = VResqNodeState.Offline;
                    OnNodeUpdated?.Invoke(node);
                }
            }
        }

        public void EvaluateFreshness(double nowRealtime)
        {
            foreach (var node in _nodes.Values)
            {
                if (node.state == VResqNodeState.IdentityMismatch || node.state == VResqNodeState.Discovered)
                    continue;
                if (node.lastSeenRealtime < 0.0) continue;

                double age = nowRealtime - node.lastSeenRealtime;
                if (age >= OfflineTimeoutSeconds && node.state != VResqNodeState.Offline)
                {
                    node.state = VResqNodeState.Offline;
                    if (ControlNodeUid == node.nodeUid)
                        RevokeControlLease("telemetry_offline_timeout");
                    if (ViewNodeUid == node.nodeUid)
                        ActiveEndpointGeneration++;
                    OnNodeUpdated?.Invoke(node);
                }
                else if (age >= StaleTelemetrySeconds && node.state == VResqNodeState.Connected)
                {
                    node.state = VResqNodeState.Stale;
                    if (ControlNodeUid == node.nodeUid)
                        RevokeControlLease("telemetry_stale");
                    OnNodeUpdated?.Invoke(node);
                }
            }
        }

        /// <summary>Explicit operator conflict resolution after fixing duplicate UID on physical hardware.</summary>
        public bool ResolveDuplicateUidConflict(string nodeUid, string trustedHost, int trustedPort, double nowRealtime)
        {
            var node = GetNode(nodeUid);
            if (node == null || string.IsNullOrWhiteSpace(trustedHost)) return false;
            node.hasDuplicateUidConflict = false;
            node.conflictingEndpoint = "";
            node.conflictReason = "";
            node.host = trustedHost.Trim();
            node.port = trustedPort > 0 ? trustedPort : 8000;
            node.identityVerifiedRealtime = -1.0;
            node.state = VResqNodeState.Verifying;
            node.lastSeenRealtime = nowRealtime;
            ActiveEndpointGeneration++;
            OnNodeUpdated?.Invoke(node);
            return true;
        }
    }
}
