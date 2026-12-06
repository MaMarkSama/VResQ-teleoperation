using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VResQ.SwarmCommandCenter.Networking;

namespace VResQ.SwarmCommandCenter
{
    public enum OperationalEventDomain
    {
        LIVE = 0,
        SIMULATED = 1,
        REPLAY = 2
    }

    public enum OperationalEventCategory
    {
        Connection = 0,
        TaskAssignment = 1,
        TaskAck = 2,
        MissionState = 3,
        FaultRecovery = 4,
        SensorAnomaly = 5,
        AiDetection = 6,
        CameraAvailability = 7,
        ControlOwnership = 8,
        EmergencyStop = 9,
        NetworkChange = 10
    }

    [Serializable]
    public class OperationalTimelineEvent
    {
        public string timestampUtc = "";
        public double recordedRealtime = 0.0;
        public string fleetId = "default-local";
        public string nodeUid = "";
        public OperationalEventDomain domain = OperationalEventDomain.LIVE;
        public OperationalEventCategory category = OperationalEventCategory.MissionState;
        public string summary = "";
    }

    /// <summary>
    /// V3.1 Task 4: Unified Operational Event Timeline.
    /// Aggregates actual backend, network, camera, AI, safety, and mission events into a bounded
    /// history with filtering by fleet, node, category, domain (LIVE/SIMULATED/REPLAY), and time window.
    /// NEVER fabricates event data.
    /// </summary>
    public class OperationalTimelineController : MonoBehaviour
    {
        public VResqSwarmApiClient apiClient;
        public VResqConnectionManager connectionManager;
        public SafetyAuthorityGuard safetyGuard;
        public int maxEvents = 200;

        private readonly List<OperationalTimelineEvent> _events = new List<OperationalTimelineEvent>();
        public IReadOnlyList<OperationalTimelineEvent> AllEvents => _events;

        private void OnEnable()
        {
            if (apiClient != null)
            {
                apiClient.OnSwarmTimelineReceived += IngestBackendTimeline;
                apiClient.OnCommandAckUpdated += HandleCommandAck;
                apiClient.OnAiDetectionsReceived += HandleAiDetections;
                apiClient.OnCameraStatusReceived += HandleCameraStatus;
            }
            if (connectionManager != null)
            {
                connectionManager.OnStateChanged += HandleConnectionState;
                connectionManager.OnControlLeaseInvalidated += HandleLeaseInvalidated;
            }
            if (safetyGuard != null)
                safetyGuard.OnSafetyBannerChanged += HandleSafetyBanner;
        }

        private void OnDisable()
        {
            if (apiClient != null)
            {
                apiClient.OnSwarmTimelineReceived -= IngestBackendTimeline;
                apiClient.OnCommandAckUpdated -= HandleCommandAck;
                apiClient.OnAiDetectionsReceived -= HandleAiDetections;
                apiClient.OnCameraStatusReceived -= HandleCameraStatus;
            }
            if (connectionManager != null)
            {
                connectionManager.OnStateChanged -= HandleConnectionState;
                connectionManager.OnControlLeaseInvalidated -= HandleLeaseInvalidated;
            }
            if (safetyGuard != null)
                safetyGuard.OnSafetyBannerChanged -= HandleSafetyBanner;
        }

        public void RecordEvent(
            OperationalEventDomain domain,
            OperationalEventCategory category,
            string fleetId,
            string nodeUid,
            string summary,
            double nowRealtime = -1.0)
        {
            if (string.IsNullOrWhiteSpace(summary)) return;
            _events.Add(new OperationalTimelineEvent
            {
                timestampUtc = DateTime.UtcNow.ToString("HH:mm:ss"),
                recordedRealtime = nowRealtime >= 0.0 ? nowRealtime : Time.realtimeSinceStartupAsDouble,
                fleetId = string.IsNullOrEmpty(fleetId) ? "default-local" : fleetId,
                nodeUid = nodeUid ?? "",
                domain = domain,
                category = category,
                summary = summary
            });
            int cap = Mathf.Max(20, maxEvents);
            while (_events.Count > cap) _events.RemoveAt(0);
        }

        public List<OperationalTimelineEvent> QueryEvents(
            string fleetFilter = null,
            string nodeFilter = null,
            OperationalEventCategory? categoryFilter = null,
            OperationalEventDomain? domainFilter = null,
            float maxAgeSeconds = -1f,
            double nowRealtime = -1.0)
        {
            double now = nowRealtime >= 0.0 ? nowRealtime : Time.realtimeSinceStartupAsDouble;
            var res = new List<OperationalTimelineEvent>();
            foreach (var ev in _events)
            {
                if (!string.IsNullOrEmpty(fleetFilter) && !string.Equals(ev.fleetId, fleetFilter, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(nodeFilter) && !string.Equals(ev.nodeUid, nodeFilter, StringComparison.OrdinalIgnoreCase)) continue;
                if (categoryFilter.HasValue && ev.category != categoryFilter.Value) continue;
                if (domainFilter.HasValue && ev.domain != domainFilter.Value) continue;
                if (maxAgeSeconds > 0f && (now - ev.recordedRealtime) > maxAgeSeconds) continue;
                res.Add(ev);
            }
            return res;
        }

        public string BuildTimelineSummary(int maxLines = 8, OperationalEventCategory? categoryFilter = null)
        {
            var list = QueryEvents(categoryFilter: categoryFilter);
            var sb = new StringBuilder(512);
            sb.AppendLine("=== UNIFIED OPERATIONAL TIMELINE (" + list.Count + " / " + _events.Count + " bounded events) ===");
            if (list.Count == 0)
            {
                sb.AppendLine("No actual operational events recorded for this filter (zero fabricated entries).");
                return sb.ToString();
            }
            int start = Math.Max(0, list.Count - Math.Max(1, maxLines));
            for (int i = start; i < list.Count; i++)
            {
                var e = list[i];
                sb.AppendFormat("[{0}][{1}][{2}] {3}{4}\n",
                    e.timestampUtc, e.domain, e.category,
                    string.IsNullOrEmpty(e.nodeUid) ? "" : (e.nodeUid + ": "), e.summary);
            }
            return sb.ToString();
        }

        public void IngestBackendTimeline(JObject root)
        {
            if (root == null) return;
            var arr = root["timeline"] as JArray ?? root["items"] as JArray ?? root["events"] as JArray;
            if (arr == null) return;
            foreach (var tok in arr)
            {
                var o = tok as JObject;
                if (o == null) continue;
                string evType = (o.Value<string>("event") ?? o.Value<string>("type") ?? "").ToLowerInvariant();
                var cat = evType.Contains("fault") || evType.Contains("recover") ? OperationalEventCategory.FaultRecovery :
                          evType.Contains("alloc") || evType.Contains("assign") ? OperationalEventCategory.TaskAssignment :
                          evType.Contains("estop") ? OperationalEventCategory.EmergencyStop :
                          OperationalEventCategory.MissionState;
                RecordEvent(OperationalEventDomain.LIVE, cat, "default-local",
                    o.Value<string>("node_uid") ?? "",
                    o.Value<string>("detail") ?? o.Value<string>("reason") ?? evType);
            }
        }

        private void HandleCommandAck(CommandAckRecord ack)
        {
            if (ack == null || string.IsNullOrEmpty(ack.endpoint)) return;
            var cat = ack.endpoint.Contains("estop") ? OperationalEventCategory.EmergencyStop : OperationalEventCategory.TaskAck;
            RecordEvent(OperationalEventDomain.LIVE, cat, "default-local", "", ack.endpoint + " -> " + ack.state + " (HTTP " + ack.httpStatus + ")");
        }

        private void HandleAiDetections(JObject obj)
        {
            var arr = obj?["detections"] as JArray;
            if (arr != null && arr.Count > 0)
                RecordEvent(OperationalEventDomain.LIVE, OperationalEventCategory.AiDetection, "default-local", "", "AI detections=" + arr.Count);
        }

        private void HandleCameraStatus(JObject obj)
        {
            if (obj == null) return;
            string err = obj.Value<string>("error") ?? "";
            RecordEvent(OperationalEventDomain.LIVE, OperationalEventCategory.CameraAvailability, "default-local", "",
                string.IsNullOrEmpty(err) ? ("Camera ready (" + (obj.Value<string>("device") ?? "auto") + ")") : ("Camera unavailable: " + err));
        }

        private void HandleConnectionState(ConnectionState prev, ConnectionState next) =>
            RecordEvent(OperationalEventDomain.LIVE, OperationalEventCategory.Connection, "default-local", "", prev + " -> " + next);

        private void HandleLeaseInvalidated(string reason) =>
            RecordEvent(OperationalEventDomain.LIVE, OperationalEventCategory.ControlOwnership, "default-local", "", "Lease invalidated: " + reason);

        private void HandleSafetyBanner(string banner)
        {
            if (!string.IsNullOrEmpty(banner) && banner.IndexOf("E-STOP", StringComparison.OrdinalIgnoreCase) >= 0)
                RecordEvent(OperationalEventDomain.LIVE, OperationalEventCategory.EmergencyStop, "default-local", "", banner);
        }
    }
}
