using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace VResQ.Core
{
    /// <summary>
    /// Phase F Level 5+ Integration Adapter for Unity VR.
    /// Non-intrusively connects Unity VR to:
    ///   - Independent camera lease (/api/vision/lease)
    ///   - VR_DIRECT and VR_STABILIZED 4D quaternion head tracking (/api/vision/command)
    ///   - Level 5+ mission FSM & balanced_spatial task allocation (/api/swarm/level5/*)
    ///   - Live hardware readiness & telemetry provenance (/api/navigation/status)
    /// Preserves VResqClient and VResqVRTeleoperation unchanged.
    /// </summary>
    public class VResqLevel5Adapter : MonoBehaviour
    {
        [Header("Target Node Endpoint")]
        public string baseUrl = ""; // Resolved dynamically via VResqConnectionManager (no hardcoded IP)
        public string operatorToken = "";
        public string cameraOwnerId = "unity-vr-hmd";

        [Header("VR Active Vision")]
        public Transform hmdTransform;
        public bool streamQuaternionVision = true;
        [Tooltip("Use 'vr_direct' (no base IMU compensation) or 'vr_stabilized' (base MPU6050 compensation applied once on Jetson)")]
        public string visionMode = "vr_stabilized";
        public float visionSendHz = 15f;

        [Header("Live Status (Read-Only)")]
        public bool esp32Online;
        public bool cameraReady;
        public bool panTiltSupported;
        public bool physicalAutonomyEnabled;
        public bool localizationVerified;
        public string hwMode = "UNKNOWN";
        public string poseProvenance = "unverified";
        public string missionFsmState = "IDLE";

        private float _lastVisionSend;
        private float _lastPoll;

        private void Start()
        {
            if (hmdTransform == null && Camera.main != null)
            {
                hmdTransform = Camera.main.transform;
            }
            StartCoroutine(AcquireCameraLeaseRoutine(5.0f));
        }

        private void Update()
        {
            if (streamQuaternionVision && hmdTransform != null && Time.time - _lastVisionSend >= (1f / Mathf.Max(1f, visionSendHz)))
            {
                _lastVisionSend = Time.time;
                Quaternion q = hmdTransform.rotation;
                StartCoroutine(SendVisionQuaternionRoutine(q));
            }

            if (Time.time - _lastPoll >= 1.5f)
            {
                _lastPoll = Time.time;
                StartCoroutine(PollStatusRoutine());
            }
        }

        public void AcquireCameraLease(float ttlSeconds = 5.0f)
        {
            StartCoroutine(AcquireCameraLeaseRoutine(ttlSeconds));
        }

        public void TriggerMissionFsm(string action)
        {
            string body = "{\"action\":\"" + action + "\"}";
            StartCoroutine(PostJsonRoutine("/api/swarm/level5/fsm", body));
        }

        public void AllocateBalancedSpatial()
        {
            StartCoroutine(PostJsonRoutine("/api/swarm/level5/allocate", "{\"algorithm\":\"balanced_spatial\"}"));
        }

        private IEnumerator AcquireCameraLeaseRoutine(float ttlSeconds)
        {
            string body = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{{\"action\":\"acquire\",\"owner\":\"{0}\",\"ttl_s\":{1:F2}}}",
                cameraOwnerId, ttlSeconds
            );
            yield return PostJsonRoutine("/api/vision/lease", body);
        }

        private IEnumerator SendVisionQuaternionRoutine(Quaternion q)
        {
            string body = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{{\"owner\":\"{0}\",\"mode\":\"{1}\",\"vr_quat\":[{2:F4},{3:F4},{4:F4},{5:F4}]}}",
                cameraOwnerId, visionMode, q.x, q.y, q.z, q.w
            );
            yield return PostJsonRoutine("/api/vision/command", body);
        }

        private IEnumerator PollStatusRoutine()
        {
            using (UnityWebRequest req = UnityWebRequest.Get(baseUrl.TrimEnd('/') + "/api/state"))
            {
                req.timeout = 2;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    string txt = req.downloadHandler.text;
                    esp32Online = txt.Contains("\"esp32_online\":true");
                    cameraReady = txt.Contains("\"camera_ready\":true");
                    physicalAutonomyEnabled = txt.Contains("\"physical_autonomy_enabled\":true");
                    hwMode = txt.Contains("\"hw_mode\":\"LIVE-HW\"") ? "LIVE-HW" : "SIM";
                    poseProvenance = txt.Contains("unverified_pwm_dead_reckoning") ? "unverified_pwm_dead_reckoning" : "verified";
                }
            }
        }

        private IEnumerator PostJsonRoutine(string path, string jsonBody)
        {
            byte[] payload = Encoding.UTF8.GetBytes(jsonBody);
            using (UnityWebRequest req = new UnityWebRequest(baseUrl.TrimEnd('/') + path, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(payload);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                if (!string.IsNullOrEmpty(operatorToken))
                {
                    req.SetRequestHeader("X-VResQ-Token", operatorToken);
                }
                req.timeout = 2;
                yield return req.SendWebRequest();
            }
        }
    }
}
