using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    [Serializable]
    public class CameraStreamSlot
    {
        public string nodeUid = "";
        public string nodeName = "";
        public bool isPrimary = false;
        public bool cameraReady = false;
        public string streamEndpoint = "";
        public string lastError = "CAMERA UNAVAILABLE";
        public float measuredLatencyMs = -1f;
        public double lastFrameRealtime = -1.0;
        public int aiDetectionCount = 0;
        public string aiTopLabel = "";
        public string cameraOwner = "";

        public bool IsStale(double nowRealtime, float staleSeconds)
        {
            if (!cameraReady || lastFrameRealtime < 0.0) return true;
            return (nowRealtime - lastFrameRealtime) > staleSeconds;
        }
    }

    public enum VideoQualityProfile
    {
        High = 0,
        Balanced = 1,
        DegradedBandwidth = 2,
        SafetyOnly = 3
    }

    /// <summary>
    /// Task 5 & Phase N13: Adaptive Multi-Robot Camera Wall controller.
    /// - Strictly ONE primary high-rate stream at a time.
    /// - Optional low-rate secondary previews automatically throttled under degraded network conditions
    ///   so safety & command communication always take priority over video previews.
    /// - Independent camera ownership via ActiveVisionPanelController.
    /// - Missing cameras explicitly display CAMERA UNAVAILABLE; stale frames are flagged.
    /// </summary>
    public class MultiRobotCameraWallController : MonoBehaviour
    {
        public FleetStateStore fleetStore;
        public ActiveVisionPanelController activeVision;
        public VResqSwarmApiClient apiClient;

        [Header("Bandwidth & Decode Budget (N13)")]
        public VideoQualityProfile qualityProfile = VideoQualityProfile.Balanced;
        [Range(0f, 5f)] public float secondaryPreviewMaxHz = 2.0f;
        [Range(0, 4)] public int maxSecondaryPreviews = 3;
        public float staleFrameThresholdSeconds = 2.5f;

        /// <summary>Adapts optional preview bandwidth to network health while prioritizing safety & command traffic.</summary>
        public void AdaptBandwidthToNetwork(float rttMs, float packetLossPct)
        {
            if (packetLossPct >= 10f || rttMs >= 600f)
            {
                qualityProfile = VideoQualityProfile.SafetyOnly;
                maxSecondaryPreviews = 0;
                secondaryPreviewMaxHz = 0f;
            }
            else if (packetLossPct >= 3f || rttMs >= 250f)
            {
                qualityProfile = VideoQualityProfile.DegradedBandwidth;
                maxSecondaryPreviews = 1;
                secondaryPreviewMaxHz = 0.5f;
            }
            else
            {
                qualityProfile = VideoQualityProfile.Balanced;
                maxSecondaryPreviews = 3;
                secondaryPreviewMaxHz = 2.0f;
            }
        }

        private readonly Dictionary<string, CameraStreamSlot> _slots = new Dictionary<string, CameraStreamSlot>(StringComparer.Ordinal);
        public string PrimaryCameraNodeUid { get; private set; } = "";
        public int ActiveFullResStreamCount => string.IsNullOrEmpty(PrimaryCameraNodeUid) || !_slots.TryGetValue(PrimaryCameraNodeUid, out var s) || !s.cameraReady ? 0 : 1;

        public IReadOnlyDictionary<string, CameraStreamSlot> Slots => _slots;

        private void OnEnable()
        {
            if (apiClient == null) apiClient = VResqSwarmApiClient.Instance;
            if (apiClient != null)
            {
                apiClient.OnCameraStatusReceived += IngestCameraStatus;
                apiClient.OnAiDetectionsReceived += IngestAiDetections;
            }
        }

        private void OnDisable()
        {
            if (apiClient != null)
            {
                apiClient.OnCameraStatusReceived -= IngestCameraStatus;
                apiClient.OnAiDetectionsReceived -= IngestAiDetections;
            }
        }

        public void SyncSlotsFromFleet()
        {
            if (fleetStore == null) return;
            foreach (var n in fleetStore.GetMobileRobots())
            {
                if (!_slots.TryGetValue(n.nodeUid, out var slot))
                {
                    slot = new CameraStreamSlot { nodeUid = n.nodeUid };
                    _slots[n.nodeUid] = slot;
                }
                slot.nodeName = n.nodeName;
                slot.cameraReady = n.cameraReady;
                slot.cameraOwner = n.cameraOwner;
                if (!n.cameraReady && string.IsNullOrEmpty(slot.lastError))
                    slot.lastError = "CAMERA UNAVAILABLE";
            }
            if (string.IsNullOrEmpty(PrimaryCameraNodeUid) && _slots.Count > 0)
            {
                foreach (var kv in _slots)
                {
                    SelectPrimaryCamera(kv.Key);
                    break;
                }
            }
        }

        public bool SelectPrimaryCamera(string nodeUid)
        {
            if (string.IsNullOrEmpty(nodeUid) || !_slots.ContainsKey(nodeUid))
                return false;

            PrimaryCameraNodeUid = nodeUid;
            foreach (var kv in _slots)
                kv.Value.isPrimary = (kv.Key == nodeUid);
            return true;
        }

        public void IngestCameraStatus(JObject root)
        {
            if (root == null) return;
            string uid = root.Value<string>("node_uid") ?? PrimaryCameraNodeUid;
            if (string.IsNullOrEmpty(uid)) uid = "coordinator-cam";
            if (!_slots.TryGetValue(uid, out var slot))
            {
                slot = new CameraStreamSlot { nodeUid = uid, nodeName = uid };
                _slots[uid] = slot;
            }
            string err = root.Value<string>("error") ?? root.Value<string>("producer_error") ?? "";
            slot.streamEndpoint = root.Value<string>("observation_stream") ?? "/api/v1/observation/stream";
            slot.lastError = string.IsNullOrEmpty(err) ? "" : err;
            slot.cameraReady = string.IsNullOrEmpty(err);
        }

        public void RecordDecodedFrame(string nodeUid, float latencyMs, double nowRealtime)
        {
            if (string.IsNullOrEmpty(nodeUid) || !_slots.TryGetValue(nodeUid, out var slot)) return;
            slot.cameraReady = true;
            slot.lastError = "";
            slot.measuredLatencyMs = latencyMs;
            slot.lastFrameRealtime = nowRealtime;
        }

        public void IngestAiDetections(JObject root)
        {
            if (root == null) return;
            string uid = root.Value<string>("node_uid") ?? PrimaryCameraNodeUid;
            if (string.IsNullOrEmpty(uid) || !_slots.TryGetValue(uid, out var slot)) return;
            var arr = root["detections"] as JArray;
            slot.aiDetectionCount = arr != null ? arr.Count : 0;
            slot.aiTopLabel = (arr != null && arr.Count > 0 && arr[0] is JObject d) ? (d.Value<string>("label") ?? "") : "";
        }

        public string BuildCameraWallSummary(double nowRealtime)
        {
            SyncSlotsFromFleet();
            var sb = new StringBuilder(512);
            sb.AppendLine("=== MULTI-ROBOT CAMERA WALL (1 PRIMARY + LOW-RATE PREVIEWS <= " + secondaryPreviewMaxHz.ToString("F1") + " Hz) ===");
            if (_slots.Count == 0)
            {
                sb.AppendLine("No mobile robot camera slots available.");
                return sb.ToString();
            }
            int secondaryCount = 0;
            foreach (var kv in _slots)
            {
                var s = kv.Value;
                string tier = s.isPrimary ? "PRIMARY" : (secondaryCount++ < maxSecondaryPreviews ? "PREVIEW(" + secondaryPreviewMaxHz.ToString("F0") + "Hz)" : "STANDBY");
                string state = !s.cameraReady ? ("CAMERA UNAVAILABLE (" + (string.IsNullOrEmpty(s.lastError) ? "offline" : s.lastError) + ")")
                    : (s.IsStale(nowRealtime, staleFrameThresholdSeconds) ? "STALE FRAME" : ("LIVE " + s.measuredLatencyMs.ToString("F0") + "ms"));
                string ai = s.aiDetectionCount > 0 ? (" | AI=" + s.aiDetectionCount + "(" + s.aiTopLabel + ")") : " | AI=0";
                string owner = string.IsNullOrEmpty(s.cameraOwner) ? "none" : s.cameraOwner;
                sb.AppendLine(string.Format(" [{0}] {1}: {2} | Owner={3}{4}", tier, s.nodeName, state, owner, ai));
            }
            return sb.ToString();
        }
    }
}
