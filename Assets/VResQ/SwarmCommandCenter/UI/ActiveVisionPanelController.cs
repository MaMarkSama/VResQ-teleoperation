using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    /// <summary>
    /// Phase U7: Active Vision & VR Camera Controller.
    /// - Separates camera viewing from acquiring independent camera control lease (/api/vision/lease).
    /// - Supports single-axis pan fallback & 2-axis pan-tilt when capPanTilt is advertised.
    /// - Supports VR_DIRECT, VR_STABILIZED (compensation applied once on Jetson), AI_TRACK (human_track),
    ///   AUTO_SCAN / SWARM_SCAN (coop_scan), and RECENTER.
    /// - Enforces rate limiting, mechanical angle limits, and stale head-tracking rejection.
    /// </summary>
    public class ActiveVisionPanelController : MonoBehaviour
    {
        public static readonly string[] SupportedVisionModes =
        {
            "manual", "vr_direct", "vr_stabilized", "human_track", "coop_scan"
        };

        [Header("Dependencies")]
        public FleetStateStore fleetStore;
        public VResqSwarmApiClient apiClient;
        public OperatorModeManager modeManager;
        public Transform vrHeadTransform;

        [Header("Camera Control Settings")]
        public string cameraOwnerId = "unity-vr-operator";
        [Range(1f, 20f)] public float maxCommandRateHz = 12f;
        public float staleHeadTrackingSeconds = 0.5f;
        public Vector2 panLimitsDeg = new Vector2(15f, 165f);
        public Vector2 tiltLimitsDeg = new Vector2(45f, 135f);

        [SerializeField] private string activeMode = "vr_stabilized";
        [SerializeField] private bool hasCameraLease = false;
        [SerializeField] private float commandedPanDeg = 90f;
        [SerializeField] private float commandedTiltDeg = 90f;

        public string ActiveMode => activeMode;
        public bool HasCameraLease => hasCameraLease;
        public float CommandedPanDeg => commandedPanDeg;
        public float CommandedTiltDeg => commandedTiltDeg;

        private float _lastSendTime;
        private float _lastValidHeadTime = -1f;
        private Quaternion _lastHeadQuat = Quaternion.identity;

        public void AcquireCameraLease(float ttlSeconds = 5f)
        {
            if (apiClient == null) return;
            apiClient.SendAuthenticatedPost("/api/vision/lease", new JObject
            {
                ["action"] = "acquire",
                ["owner"] = cameraOwnerId,
                ["ttl_s"] = ttlSeconds
            }, ack =>
            {
                if (ack.state == CommandAckState.Accepted) hasCameraLease = true;
            });
        }

        public void ReleaseCameraLease()
        {
            hasCameraLease = false;
            if (apiClient == null) return;
            apiClient.SendAuthenticatedPost("/api/vision/lease", new JObject
            {
                ["action"] = "release",
                ["owner"] = cameraOwnerId
            });
        }

        public bool SetVisionMode(string mode)
        {
            string norm = NormalizeModeAlias(mode);
            foreach (var m in SupportedVisionModes)
            {
                if (m == norm)
                {
                    activeMode = norm;
                    if (hasCameraLease && apiClient != null)
                    {
                        apiClient.SendAuthenticatedPost("/api/vision/command", new JObject
                        {
                            ["owner"] = cameraOwnerId,
                            ["mode"] = activeMode
                        });
                    }
                    return true;
                }
            }
            return false;
        }

        public static string NormalizeModeAlias(string mode)
        {
            string m = (mode ?? "").Trim().ToLowerInvariant();
            if (m == "ai_track") return "human_track";
            if (m == "auto_scan" || m == "swarm_scan") return "coop_scan";
            return m;
        }

        public void RecenterGimbal()
        {
            commandedPanDeg = 90f;
            commandedTiltDeg = 90f;
            if (!hasCameraLease || apiClient == null) return;
            apiClient.SendAuthenticatedPost("/api/vision/command", new JObject
            {
                ["owner"] = cameraOwnerId,
                ["mode"] = "manual",
                ["pan_deg"] = 90f,
                ["tilt_deg"] = 90f
            });
        }

        public bool TrySendVrHeadQuaternion(Quaternion q, float nowTime)
        {
            if (!hasCameraLease) return false;
            if (modeManager != null && !modeManager.AllowsPhysicalTransport) return false;
            if (nowTime - _lastSendTime < (1f / Mathf.Max(1f, maxCommandRateHz))) return false;
            if (float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w)) return false;

            _lastHeadQuat = q;
            _lastValidHeadTime = nowTime;
            _lastSendTime = nowTime;

            if (apiClient != null)
            {
                apiClient.SendAuthenticatedPost("/api/vision/command", new JObject
                {
                    ["owner"] = cameraOwnerId,
                    ["mode"] = activeMode,
                    ["vr_quat"] = new JArray(q.x, q.y, q.z, q.w)
                });
            }
            return true;
        }

        public bool IsHeadTrackingStale(float nowTime)
        {
            return _lastValidHeadTime < 0f || (nowTime - _lastValidHeadTime) > staleHeadTrackingSeconds;
        }

        public Vector2 ClampServoAngles(float panDeg, float tiltDeg, bool panTiltSupported)
        {
            float p = Mathf.Clamp(panDeg, panLimitsDeg.x, panLimitsDeg.y);
            float t = panTiltSupported ? Mathf.Clamp(tiltDeg, tiltLimitsDeg.x, tiltLimitsDeg.y) : 90f;
            commandedPanDeg = p;
            commandedTiltDeg = t;
            return new Vector2(p, t);
        }
    }
}
