using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using VResQ.SwarmCommandCenter.Networking;

namespace VResQ.SwarmCommandCenter
{
    public enum CommandAckState
    {
        Idle = 0,
        Pending = 1,
        Accepted = 2,
        Rejected = 3,
        TimedOut = 4
    }

    [Serializable]
    public class CommandAckRecord
    {
        public string endpoint = "";
        public CommandAckState state = CommandAckState.Idle;
        public int httpStatus;
        public string detail = "";
        public float rttMs;
        public double timestampRealtime;
    }

    /// <summary>
    /// Phase U11: Authoritative backend API client audited directly against jetson/app.py:
    ///   GET  /api/state, /api/system, /api/protocol, /api/swarm, /api/swarm/map,
    ///        /api/swarm/timeline, /api/swarm/level5/status, /api/navigation/status, /api/vision/status
    ///   POST /api/estop, /api/stop, /api/swarm/mission, /api/swarm/level5/{task,allocate,ack,fsm},
    ///        /api/navigation/{provider,waypoints,physical_autonomy,step,calibrate_imu},
    ///        /api/vision/{lease,command}
    /// Uses shared throttled polling, retry backoff, and main-thread Unity dispatch.
    /// </summary>
    public class VResqSwarmApiClient : MonoBehaviour
    {
        public static VResqSwarmApiClient Instance { get; private set; }

        [Header("Coordinator Endpoint")]
        public string coordinatorHost = ""; // Resolved dynamically via VResqConnectionManager (no hardcoded IP)
        public int coordinatorPort = 8000;
        [NonSerialized] public string operatorToken = ""; // Never serialized into scene/prefab assets

        [Header("Polling & Retry")]
        [Range(0.25f, 5.0f)] public float pollIntervalSeconds = 1.0f;
        public float requestTimeoutSeconds = 2.5f;
        public bool autoPoll = false; // Disabled on startup until operator connects or enables polling

        [Header("References")]
        public FleetStateStore fleetStore;
        public OperatorModeManager modeManager;

        [Header("Verified Read-Only Polling Endpoints (jetson/app.py)")]
        public bool pollTimelineAndCamera = true;

        public CommandAckRecord LastAck { get; private set; } = new CommandAckRecord();
        public int ConsecutiveErrors { get; private set; }
        public float CurrentBackoffSeconds { get; private set; }
        public int TotalHttpRequests { get; private set; }
        public int FailedHttpRequests { get; private set; }
        public int ReconnectCount { get; private set; }
        public bool IsCoordinatorReachable { get; private set; }
        private string level5Endpoint = "";
        private double level5VerifiedAt = double.NegativeInfinity;
        public bool HasRecentLevel5Status => level5Endpoint == BaseUrl &&
            Time.realtimeSinceStartupAsDouble - level5VerifiedAt < 12;
        public float LastMeasuredRttMs { get; private set; } = -1f;
        public string LastNetworkEvent { get; private set; } = "IDLE (polling disabled by default)";
        public float MeasuredHttpLossPct => TotalHttpRequests > 0 ? (100f * FailedHttpRequests / TotalHttpRequests) : 0f;

        public event Action<CommandAckRecord> OnCommandAckUpdated;
        public event Action<JObject> OnSwarmTimelineReceived;
        public event Action<JObject> OnCameraStatusReceived;
        public event Action<JObject> OnVisionStatusReceived;
        public event Action<JObject> OnAiDetectionsReceived;
        public event Action<JObject> OnLevel5StatusReceived;

        private Coroutine _pollCoroutine;

        public string BaseUrl => "http://" + coordinatorHost.Trim() + ":" + coordinatorPort;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnEnable()
        {
            if (string.IsNullOrEmpty(operatorToken))
                operatorToken = Environment.GetEnvironmentVariable("VRESQ_OPERATOR_TOKEN") ?? "";
            if (fleetStore == null) fleetStore = FleetStateStore.Instance;
            if (modeManager == null) modeManager = OperatorModeManager.Instance;
            if (autoPoll && _pollCoroutine == null)
                _pollCoroutine = StartCoroutine(SharedPollLoop());
        }

        private void OnDisable()
        {
            if (_pollCoroutine != null)
            {
                StopCoroutine(_pollCoroutine);
                _pollCoroutine = null;
            }
        }

        public void SetPollingEnabled(bool enabled)
        {
            autoPoll = enabled;
            if (enabled && _pollCoroutine == null && isActiveAndEnabled)
                _pollCoroutine = StartCoroutine(SharedPollLoop());
            else if (!enabled && _pollCoroutine != null)
            {
                StopCoroutine(_pollCoroutine);
                _pollCoroutine = null;
            }
        }

        private IEnumerator SharedPollLoop()
        {
            while (autoPoll)
            {
                // Do not poll physical hardware when isolated in SIMULATION_MODE or REPLAY_MODE
                if (modeManager == null || modeManager.AllowsPhysicalTransport)
                {
                    yield return PollCoordinatorOnce();
                    fleetStore?.EvaluateFreshness(Time.realtimeSinceStartupAsDouble);
                }

                float wait = Math.Max(pollIntervalSeconds, CurrentBackoffSeconds);
                yield return new WaitForSecondsRealtime(wait);
            }
        }

        public IEnumerator PollCoordinatorOnce()
        {
            bool anyOk = false;
            string polledEndpoint = BaseUrl;
            yield return GetJson("/api/state", (ok, rtt, obj) =>
            {
                if (ok && obj != null)
                {
                    anyOk = true;
                    ApplyNodeStateJson(obj, rtt);
                }
            });

            yield return GetJson("/api/swarm", (ok, rtt, obj) =>
            {
                if (ok && obj != null)
                {
                    anyOk = true;
                    ApplySwarmJson(obj);
                }
            });

            yield return GetJson("/api/swarm/level5/status", (ok, rtt, obj) =>
            {
                if (ok && obj != null)
                {
                    anyOk = true;
                    if (polledEndpoint == BaseUrl && obj["level5"] is JObject)
                    {
                        level5Endpoint = polledEndpoint;
                        level5VerifiedAt = Time.realtimeSinceStartupAsDouble;
                    }
                    ApplyLevel5StatusJson(obj);
                    OnLevel5StatusReceived?.Invoke(obj);
                }
                else if (level5Endpoint == polledEndpoint) level5VerifiedAt = double.NegativeInfinity;
            });

            if (pollTimelineAndCamera)
            {
                yield return GetJson("/api/swarm/timeline", (ok, rtt, obj) =>
                {
                    if (ok && obj != null) OnSwarmTimelineReceived?.Invoke(obj);
                });
                yield return GetJson("/api/camera", (ok, rtt, obj) =>
                {
                    if (ok && obj != null) OnCameraStatusReceived?.Invoke(obj);
                });
                yield return GetJson("/api/vision/status", (ok, rtt, obj) =>
                {
                    if (ok && obj != null) OnVisionStatusReceived?.Invoke(obj);
                });
                yield return GetJson("/api/ai/detections", (ok, rtt, obj) =>
                {
                    if (ok && obj != null) OnAiDetectionsReceived?.Invoke(obj);
                });
            }

            if (anyOk)
            {
                if (!IsCoordinatorReachable && ConsecutiveErrors > 0)
                {
                    ReconnectCount++;
                    LastNetworkEvent = "RECONNECTED to " + BaseUrl + " (count=" + ReconnectCount + ")";
                }
                else
                {
                    LastNetworkEvent = "ONLINE (" + BaseUrl + ", RTT=" + LastMeasuredRttMs.ToString("F1") + " ms)";
                }
                IsCoordinatorReachable = true;
                ConsecutiveErrors = 0;
                CurrentBackoffSeconds = 0f;
            }
            else
            {
                IsCoordinatorReachable = false;
                ConsecutiveErrors++;
                CurrentBackoffSeconds = Mathf.Min(10.0f, pollIntervalSeconds * Mathf.Pow(1.5f, Mathf.Min(ConsecutiveErrors, 6)));
                LastNetworkEvent = "DISCONNECTED (" + BaseUrl + ", errors=" + ConsecutiveErrors + ", backoff=" + CurrentBackoffSeconds.ToString("F1") + "s)";
            }
        }

        /// <summary>Parses a real /api/state JSON payload into FleetStateStore without fabricating missing values.</summary>
        public void ApplyNodeStateJson(JObject root, float rttMs)
        {
            if (fleetStore == null || root == null) return;
            var ident = root["identity"] as JObject;
            string uid = ident?.Value<string>("node_uid") ?? "";
            if (string.IsNullOrWhiteSpace(uid)) return;

            var rec = fleetStore.GetNode(uid) ?? new FleetNodeRecord { nodeUid = uid };
            rec.robotId = ident?.Value<int?>("robot_id") ?? rec.robotId;
            rec.nodeName = ident?.Value<string>("node_name") ?? uid;
            rec.role = ident?.Value<string>("role") ?? "";
            rec.buildVersion = root.Value<string>("build_version") ?? "";
            rec.hwMode = root.Value<string>("hw_mode") ?? "UNKNOWN";
            rec.domain = rec.hwMode == "LIVE-HW" ? TelemetryDomain.PhysicalLive :
                         (rec.hwMode == "SIM" || rec.hwMode == "UNITY-SIM") ? TelemetryDomain.Simulated :
                         TelemetryDomain.Unavailable;
            rec.serialConnected = root.Value<bool?>("serial_connected") ?? false;
            rec.esp32Online = root.Value<bool?>("esp32_online") ?? false;
            rec.cameraReady = root.Value<bool?>("camera_ready") ?? false;
            rec.networkRttMs = rttMs;

            var pose = root["pose"] as JObject;
            if (pose != null)
            {
                rec.poseCm = new Vector2(pose.Value<float?>("x") ?? 0f, pose.Value<float?>("y") ?? 0f);
                rec.headingRad = pose.Value<float?>("theta") ?? 0f;
                rec.poseProvenance = pose.Value<string>("provenance") ?? pose.Value<string>("pose_source") ?? "unavailable";
                rec.localizationVerified = pose.Value<bool?>("verified") ?? false;
            }

            var telem = root["telemetry"] as JObject;
            if (telem != null)
            {
                rec.protocolVersion = telem.Value<int?>("protocol_version") ?? 0;
                rec.capFlags = telem.Value<int?>("cap_flags") ?? 0;
                var caps = telem["capabilities"] as JObject;
                if (caps != null)
                {
                    rec.capPanTilt = caps.Value<bool?>("pan_tilt") ?? false;
                    rec.capGps = caps.Value<bool?>("gps_neo_m8n") ?? false;
                    rec.capMq2 = caps.Value<bool?>("mq2") ?? false;
                    rec.capMq135 = caps.Value<bool?>("mq135") ?? false;
                    rec.capBatteryAdc = caps.Value<bool?>("battery_adc") ?? false;
                    rec.capEncoders = caps.Value<bool?>("encoders") ?? false;
                    rec.capImuBiasCalibratedFw = caps.Value<bool?>("imu_bias_calibrated_fw") ?? false;
                }

                var sensors = telem["sensors"] as JObject;
                rec.hasUltrasonic = sensors?.Value<bool?>("ultrasonic") ?? false;
                rec.hasBme280 = sensors?.Value<bool?>("bme280") ?? false;
                rec.hasMpu6050 = sensors?.Value<bool?>("mpu6050") ?? false;
                rec.hasOled = sensors?.Value<bool?>("oled") ?? false;

                if (rec.hasUltrasonic) rec.ultrasonicCm = telem.Value<float?>("ultrasonic_cm") ?? 0f;
                if (rec.hasBme280)
                {
                    rec.tempC = telem.Value<float?>("temp_c") ?? 0f;
                    rec.humidityPct = telem.Value<float?>("humidity") ?? 0f;
                    rec.pressureHpa = telem.Value<float?>("pressure_hpa") ?? 0f;
                }
                if (rec.hasMpu6050)
                {
                    rec.pitchDeg = telem.Value<float?>("pitch_deg") ?? 0f;
                    rec.rollDeg = telem.Value<float?>("roll_deg") ?? 0f;
                    rec.yawDeg = telem.Value<float?>("yaw_deg") ?? 0f;
                }
                rec.hasMeasuredServo = rec.esp32Online;
                if (rec.hasMeasuredServo)
                {
                    rec.measuredPanDeg = telem.Value<float?>("servo_deg") ?? 90f;
                    rec.measuredTiltDeg = telem.Value<float?>("tilt_deg") ?? 90f;
                }
            }

            bool battMeasured = root.Value<bool?>("battery_measured") ?? false;
            float? battV = root.Value<float?>("battery_v");
            rec.hasBattery = battMeasured && battV.HasValue;
            if (rec.hasBattery) rec.batteryV = battV.Value;

            var safety = root["safety"] as JObject;
            if (safety != null)
            {
                rec.estopLatched = safety.Value<bool?>("estop_latched") ?? false;
                rec.motionEnabled = safety.Value<bool?>("motion_enabled") ?? false;
                rec.missionEnabled = safety.Value<bool?>("mission_enabled") ?? false;
                rec.physicalAutonomyEnabled = safety.Value<bool?>("physical_autonomy_enabled") ?? false;
                rec.missionEpoch = safety.Value<int?>("mission_epoch") ?? 1;
                rec.controlOwner = safety.Value<string>("owner") ?? "";
                rec.localizationVerified = safety.Value<bool?>("localization_verified") ?? rec.localizationVerified;
                rec.localizationProvider = safety.Value<string>("localization_source") ?? rec.localizationProvider;
            }

            var host = root["host"] as JObject;
            if (host != null)
            {
                rec.hasHostMetrics = true;
                rec.cpuTempC = host.Value<float?>("cpu_temp_c") ?? -1f;
                rec.gpuTempC = host.Value<float?>("gpu_temp_c") ?? -1f;
                rec.ramPct = host.Value<float?>("ram_pct") ?? -1f;
                rec.diskPct = host.Value<float?>("disk_pct") ?? -1f;
                rec.load1m = host.Value<float?>("load_1m") ?? -1f;
            }

            fleetStore.UpsertNode(rec, Time.realtimeSinceStartupAsDouble);
        }

        public void ApplySwarmJson(JObject root)
        {
            if (fleetStore == null || root == null) return;
            var nodes = root["nodes"] as JArray ?? root["peers"] as JArray;
            if (nodes == null) return;

            double now = Time.realtimeSinceStartupAsDouble;
            foreach (JToken tok in nodes)
            {
                var nObj = tok as JObject;
                if (nObj == null) continue;
                string uid = nObj.Value<string>("node_uid") ?? "";
                if (string.IsNullOrWhiteSpace(uid)) continue;

                var rec = fleetStore.GetNode(uid) ?? new FleetNodeRecord { nodeUid = uid };
                rec.robotId = nObj.Value<int?>("robot_id") ?? rec.robotId;
                rec.nodeName = nObj.Value<string>("node_name") ?? rec.nodeName;
                rec.role = nObj.Value<string>("role") ?? rec.role;
                rec.roleCategory = nObj.Value<string>("role_category") ?? rec.roleCategory;
                rec.ip = nObj.Value<string>("ip") ?? rec.ip;
                rec.port = nObj.Value<int?>("port") ?? 8000;
                rec.buildVersion = nObj.Value<string>("build_version") ?? rec.buildVersion;
                rec.hwMode = nObj.Value<string>("hw_mode") ?? rec.hwMode;
                rec.domain = rec.hwMode == "LIVE-HW" ? TelemetryDomain.PhysicalLive :
                             (rec.hwMode == "SIM" || rec.hwMode == "UNITY-SIM") ? TelemetryDomain.Simulated :
                             TelemetryDomain.Unavailable;
                fleetStore.UpsertNode(rec, now);
            }
        }

        public void ApplyLevel5StatusJson(JObject root)
        {
            if (fleetStore == null || root == null) return;
            var l5 = (root["level5"] as JObject) ?? root;
            var grid = l5["grid_metrics"] as JObject;
            fleetStore.UpdateSwarmMissionSummary(
                formation: null,
                algorithm: l5.Value<string>("allocation_algorithm"),
                fsmState: l5.Value<string>("mission_fsm_state"),
                epoch: l5.Value<int?>("mission_epoch") ?? 1,
                total: l5.Value<int?>("tasks_total") ?? 0,
                pending: l5.Value<int?>("tasks_pending") ?? 0,
                active: l5.Value<int?>("tasks_active") ?? 0,
                completed: l5.Value<int?>("tasks_completed") ?? 0,
                coveragePct: grid?.Value<float?>("coverage_pct") ?? 0f,
                overlapPct: grid?.Value<float?>("overlap_pct") ?? 0f
            );
        }

        public void SendAuthenticatedPost(string endpoint, JObject body, Action<CommandAckRecord> callback = null, bool isEmergencyStop = false)
        {
            if (!isEmergencyStop && modeManager != null && !modeManager.AllowsPhysicalTransport)
            {
                var blocked = new CommandAckRecord
                {
                    endpoint = endpoint,
                    state = CommandAckState.Rejected,
                    httpStatus = 0,
                    detail = "Blocked by OperatorModeManager (" + modeManager.CurrentMode + ")",
                    timestampRealtime = Time.realtimeSinceStartupAsDouble
                };
                LastAck = blocked;
                OnCommandAckUpdated?.Invoke(blocked);
                callback?.Invoke(blocked);
                return;
            }
            StartCoroutine(PostJsonRoutine(endpoint, body ?? new JObject(), callback));
        }

        private static readonly HttpClient _directLanHttp = new HttpClient(new HttpClientHandler { UseProxy = false });

        private IEnumerator GetJson(string endpoint, Action<bool, float, JObject> onDone)
        {
            TotalHttpRequests++;
            float t0 = Time.realtimeSinceStartup;

            if (DynamicRobotDiscoveryService.IsPrivateOrLocalIpv4(coordinatorHost))
            {
                var cts = new CancellationTokenSource(TimeSpan.FromSeconds(Mathf.Max(0.5f, requestTimeoutSeconds)));
                var task = _directLanHttp.GetAsync(BaseUrl + endpoint, cts.Token);
                while (!task.IsCompleted) yield return null;
                float rttMs = (Time.realtimeSinceStartup - t0) * 1000f;

                string bodyText = null;
                if (!task.IsFaulted && !task.IsCanceled && task.Result.IsSuccessStatusCode)
                {
                    var readTask = task.Result.Content.ReadAsStringAsync();
                    while (!readTask.IsCompleted) yield return null;
                    if (!readTask.IsFaulted && !readTask.IsCanceled)
                        bodyText = readTask.Result;
                }
                cts.Dispose();

                if (bodyText != null)
                {
                    try
                    {
                        LastMeasuredRttMs = rttMs;
                        var token = JToken.Parse(bodyText);
                        var obj = token as JObject ?? new JObject { ["items"] = token };
                        onDone?.Invoke(true, rttMs, obj);
                        yield break;
                    }
                    catch { }
                }
                FailedHttpRequests++;
                onDone?.Invoke(false, rttMs, null);
                yield break;
            }

            using (var req = UnityWebRequest.Get(BaseUrl + endpoint))
            {
                req.timeout = Mathf.CeilToInt(requestTimeoutSeconds);
                yield return req.SendWebRequest();
                float rttMs = (Time.realtimeSinceStartup - t0) * 1000f;
                if (req.result == UnityWebRequest.Result.Success)
                {
                    LastMeasuredRttMs = rttMs;
                    try
                    {
                        var token = JToken.Parse(req.downloadHandler.text);
                        var obj = token as JObject ?? new JObject { ["items"] = token };
                        onDone?.Invoke(true, rttMs, obj);
                        yield break;
                    }
                    catch { }
                }
                FailedHttpRequests++;
                onDone?.Invoke(false, rttMs, null);
            }
        }

        private IEnumerator PostJsonRoutine(string endpoint, JObject body, Action<CommandAckRecord> callback)
        {
            var pending = new CommandAckRecord
            {
                endpoint = endpoint,
                state = CommandAckState.Pending,
                detail = "Sending request...",
                timestampRealtime = Time.realtimeSinceStartupAsDouble
            };
            LastAck = pending;
            OnCommandAckUpdated?.Invoke(pending);

            float t0 = Time.realtimeSinceStartup;
            byte[] raw = Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None));
            using (var req = new UnityWebRequest(BaseUrl + endpoint, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(raw);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                if (!string.IsNullOrEmpty(operatorToken))
                    req.SetRequestHeader("X-VResQ-Token", operatorToken);
                req.timeout = Mathf.CeilToInt(requestTimeoutSeconds);

                yield return req.SendWebRequest();
                float rttMs = (Time.realtimeSinceStartup - t0) * 1000f;

                var ack = new CommandAckRecord
                {
                    endpoint = endpoint,
                    httpStatus = (int)req.responseCode,
                    rttMs = rttMs,
                    timestampRealtime = Time.realtimeSinceStartupAsDouble
                };

                if (req.result == UnityWebRequest.Result.Success)
                {
                    ApplyCommandResponse(ack, req.downloadHandler.text);
                }
                else if (req.error != null && req.error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ack.state = CommandAckState.TimedOut;
                    ack.detail = req.error;
                }
                else
                {
                    ack.state = CommandAckState.Rejected;
                    ack.detail = !string.IsNullOrEmpty(req.downloadHandler?.text) ? req.downloadHandler.text : (req.error ?? "HTTP error");
                }

                LastAck = ack;
                OnCommandAckUpdated?.Invoke(ack);
                callback?.Invoke(ack);
            }
        }

        public static void ApplyCommandResponse(CommandAckRecord ack, string json)
        {
            try
            {
                var payload = JObject.Parse(json);
                bool ok = payload["ok"]?.Type == JTokenType.Boolean && payload.Value<bool>("ok");
                ack.state = ok ? CommandAckState.Accepted : CommandAckState.Rejected;
                ack.detail = payload.Value<string>("reason") ?? (ok ? "Backend accepted; physical result not verified" : "Backend did not confirm command");
            }
            catch (Newtonsoft.Json.JsonException)
            {
                ack.state = CommandAckState.Rejected;
                ack.detail = "Invalid command response";
            }
        }
    }
}
