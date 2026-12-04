using System;
using System.Collections.Generic;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    public enum NodeKind
    {
        MobileRobot = 0,
        ComputeRelay = 1
    }

    public enum NodeLinkStatus
    {
        Unavailable = 0,
        Online = 1,
        Stale = 2,
        Disconnected = 3
    }

    public enum TelemetryDomain
    {
        Unavailable = 0,
        PhysicalLive = 1,
        Simulated = 2,
        ReplayReadOnly = 3
    }

    [Serializable]
    public class FleetNodeRecord
    {
        public string nodeUid = "";
        public int robotId = -1;
        public string nodeName = "";
        public string role = "";
        public string roleCategory = "";
        public NodeKind nodeKind = NodeKind.MobileRobot;
        public string ip = "";
        public int port = 8000;
        public string buildVersion = "";
        public string hwMode = "UNKNOWN";
        public TelemetryDomain domain = TelemetryDomain.Unavailable;
        public NodeLinkStatus linkStatus = NodeLinkStatus.Unavailable;
        public double lastUpdateRealtime = -1.0;
        public long lastSequence = -1;

        // Hardware & Firmware
        public bool serialConnected;
        public bool esp32Online;
        public bool cameraReady;
        public int protocolVersion;
        public int capFlags;
        public bool capPanTilt;
        public bool capGps;
        public bool capMq2;
        public bool capMq135;
        public bool capBatteryAdc;
        public bool capEncoders;
        public bool capImuBiasCalibratedFw;

        // Sensors (nullable semantics via has* flags — NEVER fabricate missing physical data)
        public bool hasUltrasonic;
        public float ultrasonicCm;
        public bool hasBme280;
        public float tempC;
        public float humidityPct;
        public float pressureHpa;
        public bool hasMpu6050;
        public float pitchDeg;
        public float rollDeg;
        public float yawDeg;
        public bool hasOled;
        public bool hasBattery;
        public float batteryV;
        public bool hasGpsFix;
        public double gpsLat;
        public double gpsLon;
        public int gpsSats;
        public bool hasMq2;
        public int mq2Raw;
        public bool hasMq135;
        public int mq135Raw;

        // Pose & Localization (Backend units: cm for SwarmFrame, m for Navigation)
        public Vector2 poseCm;
        public float headingRad;
        public string poseProvenance = "unavailable";
        public bool localizationVerified;
        public string localizationProvider = "unverified";
        public float localizationUncertaintyM = 999f;

        // Vision
        public string visionMode = "manual";
        public float commandedPanDeg = 90f;
        public float commandedTiltDeg = 90f;
        public bool hasMeasuredServo;
        public float measuredPanDeg = 90f;
        public float measuredTiltDeg = 90f;
        public string cameraOwner = "";

        // Safety & Mission
        public bool estopLatched;
        public bool motionEnabled;
        public bool missionEnabled;
        public bool physicalAutonomyEnabled;
        public int missionEpoch = 1;
        public string controlOwner = "";
        public string missionFsmState = "IDLE";
        public string activeTaskId = "";

        // Host & Network
        public bool hasHostMetrics;
        public float cpuTempC;
        public float gpuTempC;
        public float ramPct;
        public float diskPct;
        public float load1m;
        public float networkRttMs = -1f;
        public float aiFps = -1f;

        public float AgeSeconds(double nowRealtime)
        {
            if (lastUpdateRealtime < 0.0) return float.PositiveInfinity;
            return (float)Math.Max(0.0, nowRealtime - lastUpdateRealtime);
        }
    }

    [Serializable]
    public class SwarmTaskSummary
    {
        public string taskId = "";
        public string taskType = "explore";
        public string status = "PENDING";
        public string ownerUid = "";
        public Vector2 targetCm;
        public float priority = 1f;
        public int missionEpoch = 1;
    }

    [Serializable]
    public class UncertainZoneRecord
    {
        public string nodeUid = "";
        public Vector2 centerCm;
        public float radiusCm = 55f;
        public string reason = "disconnected_robot_uncertain_occupancy";
    }

    /// <summary>
    /// Phase U3: Centralized event-driven FleetStateStore keyed by canonical node_uid.
    /// Classifies Node One (Raspberry Pi relay) as ComputeRelay, never as a mobile robot.
    /// Never substitutes simulated or default values for missing physical telemetry.
    /// </summary>
    public class FleetStateStore : MonoBehaviour
    {
        public static FleetStateStore Instance { get; private set; }

        [Header("Freshness Thresholds (seconds)")]
        public float staleAfterSeconds = 3.5f;
        public float disconnectAfterSeconds = 10.0f;

        private readonly Dictionary<string, FleetNodeRecord> _nodes = new Dictionary<string, FleetNodeRecord>(StringComparer.Ordinal);
        private readonly List<string> _selectedNodeUids = new List<string>();
        private readonly List<SwarmTaskSummary> _tasks = new List<SwarmTaskSummary>();
        private readonly List<UncertainZoneRecord> _uncertainZones = new List<UncertainZoneRecord>();
        private string _primarySelectedUid = "";

        // Authoritative backend swarm metadata
        public string ActiveFormation { get; private set; } = "relay_chain";
        public string ActiveAllocationAlgorithm { get; private set; } = "balanced_spatial";
        public string MissionFsmState { get; private set; } = "IDLE";
        public int MissionEpoch { get; private set; } = 1;
        public int TasksTotal { get; private set; }
        public int TasksPending { get; private set; }
        public int TasksActive { get; private set; }
        public int TasksCompleted { get; private set; }
        public float CoveragePct { get; private set; }
        public float OverlapPct { get; private set; }

        public string PrimarySelectedUid => _primarySelectedUid;
        public IReadOnlyList<string> SelectedNodeUids => _selectedNodeUids;
        public IReadOnlyList<SwarmTaskSummary> Tasks => _tasks;
        public IReadOnlyList<UncertainZoneRecord> UncertainZones => _uncertainZones;
        public int NodeCount => _nodes.Count;

        public event Action OnFleetChanged;
        public event Action<string> OnPrimarySelectionChanged;
        public event Action<IReadOnlyList<string>> OnMultiSelectionChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        public static NodeKind ClassifyNodeKind(string nodeUid, string role, string nodeName)
        {
            string u = (nodeUid ?? "").ToLowerInvariant();
            string r = (role ?? "").ToLowerInvariant();
            string n = (nodeName ?? "").ToLowerInvariant();
            // Node One (Raspberry Pi compute/relay) must NEVER be classified as a mobile robot
            if (u.Contains("node-one") || n.Contains("node one") || r.Contains("relay") || r.Contains("repeater") || r == "t2-follower")
                return NodeKind.ComputeRelay;
            return NodeKind.MobileRobot;
        }

        public FleetNodeRecord GetOrCreateNode(string nodeUid)
        {
            if (string.IsNullOrWhiteSpace(nodeUid))
                return null;
            if (!_nodes.TryGetValue(nodeUid, out var rec))
            {
                rec = new FleetNodeRecord { nodeUid = nodeUid };
                _nodes[nodeUid] = rec;
            }
            return rec;
        }

        public FleetNodeRecord GetNode(string nodeUid)
        {
            if (string.IsNullOrWhiteSpace(nodeUid)) return null;
            return _nodes.TryGetValue(nodeUid, out var rec) ? rec : null;
        }

        public List<FleetNodeRecord> GetAllNodesSorted()
        {
            var list = new List<FleetNodeRecord>(_nodes.Values);
            list.Sort((a, b) =>
            {
                int cmp = a.robotId.CompareTo(b.robotId);
                return cmp != 0 ? cmp : string.Compare(a.nodeUid, b.nodeUid, StringComparison.Ordinal);
            });
            return list;
        }

        public List<FleetNodeRecord> GetMobileRobots()
        {
            var res = new List<FleetNodeRecord>();
            foreach (var n in _nodes.Values)
            {
                if (n.nodeKind == NodeKind.MobileRobot)
                    res.Add(n);
            }
            res.Sort((a, b) => a.robotId.CompareTo(b.robotId));
            return res;
        }

        /// <summary>
        /// Upserts a node record with out-of-order sequence rejection.
        /// </summary>
        public bool UpsertNode(FleetNodeRecord incoming, double nowRealtime)
        {
            if (incoming == null || string.IsNullOrWhiteSpace(incoming.nodeUid))
                return false;

            if (_nodes.TryGetValue(incoming.nodeUid, out var existing))
            {
                if (incoming.lastSequence > 0 && existing.lastSequence > 0 && incoming.lastSequence < existing.lastSequence)
                    return false; // Reject out-of-order stale packet
            }

            incoming.nodeKind = ClassifyNodeKind(incoming.nodeUid, incoming.role, incoming.nodeName);
            incoming.lastUpdateRealtime = nowRealtime;
            incoming.linkStatus = NodeLinkStatus.Online;
            _nodes[incoming.nodeUid] = incoming;

            if (string.IsNullOrEmpty(_primarySelectedUid) && incoming.nodeKind == NodeKind.MobileRobot)
            {
                _primarySelectedUid = incoming.nodeUid;
                if (!_selectedNodeUids.Contains(incoming.nodeUid))
                    _selectedNodeUids.Add(incoming.nodeUid);
            }

            OnFleetChanged?.Invoke();
            return true;
        }

        public void UpdateSwarmMissionSummary(
            string formation,
            string algorithm,
            string fsmState,
            int epoch,
            int total,
            int pending,
            int active,
            int completed,
            float coveragePct,
            float overlapPct)
        {
            if (!string.IsNullOrEmpty(formation)) ActiveFormation = formation;
            if (!string.IsNullOrEmpty(algorithm)) ActiveAllocationAlgorithm = algorithm;
            if (!string.IsNullOrEmpty(fsmState)) MissionFsmState = fsmState;
            MissionEpoch = epoch;
            TasksTotal = total;
            TasksPending = pending;
            TasksActive = active;
            TasksCompleted = completed;
            CoveragePct = coveragePct;
            OverlapPct = overlapPct;
            OnFleetChanged?.Invoke();
        }

        public void ReplaceTasks(List<SwarmTaskSummary> nextTasks)
        {
            _tasks.Clear();
            if (nextTasks != null) _tasks.AddRange(nextTasks);
            OnFleetChanged?.Invoke();
        }

        public void ReplaceUncertainZones(List<UncertainZoneRecord> zones)
        {
            _uncertainZones.Clear();
            if (zones != null) _uncertainZones.AddRange(zones);
            OnFleetChanged?.Invoke();
        }

        /// <summary>Refreshes Online/Stale/Disconnected states using wall-clock age.</summary>
        public void EvaluateFreshness(double nowRealtime)
        {
            bool changed = false;
            foreach (var rec in _nodes.Values)
            {
                float age = rec.AgeSeconds(nowRealtime);
                NodeLinkStatus next = rec.linkStatus;
                if (float.IsInfinity(age))
                    next = NodeLinkStatus.Unavailable;
                else if (age > disconnectAfterSeconds)
                    next = NodeLinkStatus.Disconnected;
                else if (age > staleAfterSeconds)
                    next = NodeLinkStatus.Stale;
                else
                    next = NodeLinkStatus.Online;

                if (next != rec.linkStatus)
                {
                    rec.linkStatus = next;
                    changed = true;
                }
            }
            if (changed) OnFleetChanged?.Invoke();
        }

        /// <summary>Selects primary node without acquiring drive authority or sending motion commands.</summary>
        public void SelectPrimaryNode(string nodeUid, bool clearMulti = true)
        {
            if (string.IsNullOrWhiteSpace(nodeUid) || !_nodes.ContainsKey(nodeUid))
                return;
            _primarySelectedUid = nodeUid;
            if (clearMulti)
            {
                _selectedNodeUids.Clear();
                _selectedNodeUids.Add(nodeUid);
            }
            else if (!_selectedNodeUids.Contains(nodeUid))
            {
                _selectedNodeUids.Add(nodeUid);
            }
            OnPrimarySelectionChanged?.Invoke(_primarySelectedUid);
            OnMultiSelectionChanged?.Invoke(_selectedNodeUids);
        }

        public void ToggleMultiSelectNode(string nodeUid)
        {
            if (string.IsNullOrWhiteSpace(nodeUid) || !_nodes.ContainsKey(nodeUid))
                return;
            if (_selectedNodeUids.Contains(nodeUid))
            {
                _selectedNodeUids.Remove(nodeUid);
                if (_primarySelectedUid == nodeUid)
                    _primarySelectedUid = _selectedNodeUids.Count > 0 ? _selectedNodeUids[0] : "";
            }
            else
            {
                _selectedNodeUids.Add(nodeUid);
                if (string.IsNullOrEmpty(_primarySelectedUid))
                    _primarySelectedUid = nodeUid;
            }
            OnPrimarySelectionChanged?.Invoke(_primarySelectedUid);
            OnMultiSelectionChanged?.Invoke(_selectedNodeUids);
        }

        public void ClearAll()
        {
            _nodes.Clear();
            _selectedNodeUids.Clear();
            _tasks.Clear();
            _uncertainZones.Clear();
            _primarySelectedUid = "";
            OnFleetChanged?.Invoke();
        }
    }
}
