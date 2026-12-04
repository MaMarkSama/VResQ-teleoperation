using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    [Serializable]
    public class TopologyLinkRecord
    {
        public string sourceUid;
        public string targetUid;
        public string linkType = "LOGICAL_PEER_LINK"; // Never misrepresented as verified physical RF
        public bool isVerifiedPhysicalRf = false;
        public string status = "UNKNOWN";
        public float measuredRttMs = -1f;
        public bool hasMeasuredPacketLoss = false;
        public float measuredPacketLossPct = 0f;
        public bool hasMeasuredRssi = false; // Never fabricated
        public float measuredRssiDbm = 0f;
        public string provenance = "unavailable";
    }

    /// <summary>
    /// Task 3: Interactive Swarm Network Topology controller.
    /// Shows Coordinator, Relay nodes (ComputeRelay), Mobile Robots, freshness, measured RTT,
    /// measured packet loss (where available), provenance, network failure events, and task ACK state.
    /// NEVER represents logical peer links as verified physical RF links and NEVER fabricates RSSI.
    /// </summary>
    public class SwarmTopologyController : MonoBehaviour
    {
        public FleetStateStore fleetStore;
        public VResqSwarmApiClient apiClient;

        private readonly List<TopologyLinkRecord> _links = new List<TopologyLinkRecord>();
        private readonly List<string> _networkEvents = new List<string>();
        private const int MaxEvents = 25;

        public IReadOnlyList<TopologyLinkRecord> Links => _links;
        public IReadOnlyList<string> NetworkEvents => _networkEvents;
        public string CoordinatorNodeUid { get; private set; } = "coordinator";

        public void RebuildTopology(double nowRealtime)
        {
            _links.Clear();
            if (fleetStore == null) return;

            var nodes = fleetStore.GetAllNodesSorted();
            // Identify coordinator (robot_id == 0 or explicit leader, fallback to configured host)
            CoordinatorNodeUid = "coordinator";
            foreach (var n in nodes)
            {
                if (n.robotId == 0 || (n.role != null && n.role.IndexOf("coord", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    CoordinatorNodeUid = n.nodeUid;
                    break;
                }
            }

            bool hasApiLoss = apiClient != null && apiClient.TotalHttpRequests > 0;
            float apiLossPct = hasApiLoss ? apiClient.MeasuredHttpLossPct : 0f;

            foreach (var n in nodes)
            {
                if (n.nodeUid == CoordinatorNodeUid) continue;
                _links.Add(new TopologyLinkRecord
                {
                    sourceUid = CoordinatorNodeUid,
                    targetUid = n.nodeUid,
                    linkType = n.nodeKind == NodeKind.ComputeRelay ? "LOGICAL_RELAY_LINK (RF_UNVERIFIED)" : "LOGICAL_PEER_LINK (RF_UNVERIFIED)",
                    isVerifiedPhysicalRf = false,
                    status = n.linkStatus.ToString(),
                    measuredRttMs = n.networkRttMs,
                    hasMeasuredPacketLoss = hasApiLoss,
                    measuredPacketLossPct = apiLossPct,
                    hasMeasuredRssi = false, // Backend does not report RF RSSI -> never fabricate
                    provenance = n.domain.ToString()
                });
            }
        }

        public void RecordNetworkEvent(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            _networkEvents.Add("[" + DateTime.UtcNow.ToString("HH:mm:ss") + "] " + message);
            while (_networkEvents.Count > MaxEvents)
                _networkEvents.RemoveAt(0);
        }

        public string BuildTopologySummary(double nowRealtime)
        {
            RebuildTopology(nowRealtime);
            var sb = new StringBuilder(512);
            sb.AppendLine("=== SWARM NETWORK TOPOLOGY (LOGICAL LINKS — RF UNVERIFIED) ===");
            sb.AppendLine("Coordinator: " + CoordinatorNodeUid +
                          " | API: " + (apiClient != null ? apiClient.LastNetworkEvent : "UNWIRED"));
            if (apiClient != null && apiClient.TotalHttpRequests > 0)
            {
                sb.AppendLine(string.Format("Measured HTTP: req={0}, failed={1} ({2:F1}% loss), reconnects={3}",
                    apiClient.TotalHttpRequests, apiClient.FailedHttpRequests, apiClient.MeasuredHttpLossPct, apiClient.ReconnectCount));
            }
            else
            {
                sb.AppendLine("Measured HTTP Loss: UNAVAILABLE (no requests sent yet) | RSSI: UNAVAILABLE");
            }
            if (apiClient != null && apiClient.LastAck != null && !string.IsNullOrEmpty(apiClient.LastAck.endpoint))
            {
                sb.AppendLine("Last Task/Cmd ACK: " + apiClient.LastAck.endpoint + " -> " + apiClient.LastAck.state +
                              " (HTTP " + apiClient.LastAck.httpStatus + ", " + apiClient.LastAck.rttMs.ToString("F1") + " ms)");
            }

            if (fleetStore != null)
            {
                foreach (var n in fleetStore.GetAllNodesSorted())
                {
                    string kind = n.nodeKind == NodeKind.ComputeRelay ? "RELAY" : "ROBOT";
                    string rtt = n.networkRttMs >= 0f ? n.networkRttMs.ToString("F1") + "ms" : "N/A";
                    float age = n.AgeSeconds(nowRealtime);
                    string ageStr = float.IsInfinity(age) ? "N/A" : age.ToString("F1") + "s";
                    sb.AppendLine(string.Format(" - [{0}] {1} ({2}) | Link={3} | HB={4} | RTT={5} | RSSI=N/A | Prov={6}",
                        kind, n.nodeName, n.nodeUid, n.linkStatus, ageStr, rtt, n.domain));
                }
            }
            return sb.ToString();
        }
    }
}
