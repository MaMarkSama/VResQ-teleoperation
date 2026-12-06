using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    public enum VisualPerformanceProfile
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    [Serializable]
    public class ChassisGeometryProfile
    {
        public string profileName = "vresq_a02_3d_printed_v1";
        public float lengthCm = 28.0f;
        public float widthCm = 22.0f;
        public float wheelbaseCm = 19.5f;
        public float collisionRadiusCm = 17.8f;
        public float safetyMarginCm = 5.0f;
        public float EffectiveRadiusCm => collisionRadiusCm + safetyMarginCm;
    }

    [Serializable]
    public class ReservationZoneRecord
    {
        public string nodeUid = "";
        public Vector2 centerCm;
        public float radiusCm = 22.8f;
        public float tStartSec = 0f;
        public float tEndSec = 5f;
    }

    [Serializable]
    public class PlannedPathRecord
    {
        public string nodeUid = "";
        public List<Vector2> waypointsCm = new List<Vector2>();
        public bool isExperimentalObstacleAware = false; // Strictly separated from stable physical execution
    }

    /// <summary>
    /// Phase U6, U14 & Task 6: World-Space 3D Tactical Table & Digital Twin with audited coordinate conversion,
    /// configurable 3D-printed chassis geometry (from jetson/config/robot_geometry.json),
    /// geometry-based footprints + safety margins, camera FOV, planned vs actual trajectories,
    /// space-time reservations, fault exclusion zones, and object pooling for 2..100 nodes.
    /// </summary>
    public class TacticalTableDigitalTwin : MonoBehaviour
    {
        [Header("Dependencies")]
        public FleetStateStore fleetStore;
        public Transform tableRoot;

        [Header("Table Scale & Coordinate Mapping")]
        [Tooltip("Meters on Unity tactical table per 100 cm (1 m) in backend arena. Default 0.35 => 3.6m arena = 1.26m table.")]
        public float metersPerBackendMeter = 0.35f;
        public float tableSurfaceY = 0.02f;

        [Header("Performance Profile (Phase U14)")]
        public VisualPerformanceProfile performanceProfile = VisualPerformanceProfile.Medium;
        public bool enableRenderSmoothing = true;
        public float renderSmoothSpeed = 10f;

        [Header("Chassis Geometry (Synced from jetson/config/robot_geometry.json)")]
        public ChassisGeometryProfile geometry = new ChassisGeometryProfile();

        [Header("Digital Twin Overlays (Task 6)")]
        public bool showSafetyFootprints = true;
        public bool showCameraFov = true;
        public bool showExperimentalObstaclePaths = false; // Separated from stable physical mission paths
        public float cameraFovDeg = 68f;
        public float cameraRangeCm = 90f;

        private readonly Dictionary<string, GameObject> _activeMarkers = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Queue<GameObject> _markerPool = new Queue<GameObject>();
        private readonly Dictionary<string, List<Vector3>> _trajectories = new Dictionary<string, List<Vector3>>(StringComparer.Ordinal);
        private readonly Dictionary<string, PlannedPathRecord> _plannedPaths = new Dictionary<string, PlannedPathRecord>(StringComparer.Ordinal);
        private readonly List<ReservationZoneRecord> _reservations = new List<ReservationZoneRecord>();
        private readonly List<GameObject> _exclusionMarkers = new List<GameObject>();

        public int ActiveMarkerCount => _activeMarkers.Count;
        public int PooledMarkerCount => _markerPool.Count;
        public int ExclusionZoneMarkerCount => _exclusionMarkers.Count;
        public IReadOnlyDictionary<string, PlannedPathRecord> PlannedPaths => _plannedPaths;
        public IReadOnlyList<ReservationZoneRecord> Reservations => _reservations;

        public float GetSafetyFootprintRadiusMeters() => geometry.EffectiveRadiusCm * metersPerBackendMeter * 0.01f;

        public void SetPlannedPath(string nodeUid, List<Vector2> waypointsCm, bool isExperimentalObstacleAware = false)
        {
            if (string.IsNullOrEmpty(nodeUid)) return;
            _plannedPaths[nodeUid] = new PlannedPathRecord
            {
                nodeUid = nodeUid,
                waypointsCm = waypointsCm != null ? new List<Vector2>(waypointsCm) : new List<Vector2>(),
                isExperimentalObstacleAware = isExperimentalObstacleAware
            };
        }

        public void SetReservations(List<ReservationZoneRecord> reservations)
        {
            _reservations.Clear();
            if (reservations != null) _reservations.AddRange(reservations);
        }

        public void ComputeCameraFovRaysLocal(FleetNodeRecord node, out Vector3 origin, out Vector3 leftEnd, out Vector3 rightEnd)
        {
            origin = BackendCmToTableLocal(node.poseCm);
            float baseYawDeg = BackendHeadingRadToUnityYawDeg(node.headingRad) + (node.commandedPanDeg - 90f);
            float halfFov = cameraFovDeg * 0.5f;
            float rangeM = cameraRangeCm * metersPerBackendMeter * 0.01f;
            leftEnd = origin + (Quaternion.Euler(0f, baseYawDeg - halfFov, 0f) * Vector3.forward) * rangeM;
            rightEnd = origin + (Quaternion.Euler(0f, baseYawDeg + halfFov, 0f) * Vector3.forward) * rangeM;
        }

        public int GetActualTrajectoryCount(string nodeUid)
        {
            return !string.IsNullOrEmpty(nodeUid) && _trajectories.TryGetValue(nodeUid, out var t) ? t.Count : 0;
        }

        /// <summary>
        /// V3.1 Task 3: Direct robot selection from a table-local click/XR ray hit.
        /// Strictly updates UI selection in FleetStateStore — NEVER initiates physical robot motion.
        /// </summary>
        public bool SelectRobotAtTableLocal(Vector3 localPos, float pickRadiusMeters, out string selectedUid)
        {
            selectedUid = "";
            float bestDist = Mathf.Max(0.03f, pickRadiusMeters);
            foreach (var kv in _activeMarkers)
            {
                if (kv.Value == null) continue;
                Vector3 mp = kv.Value.transform.localPosition;
                float d = Vector2.Distance(new Vector2(localPos.x, localPos.z), new Vector2(mp.x, mp.z));
                if (d <= bestDist)
                {
                    bestDist = d;
                    selectedUid = kv.Key;
                }
            }
            if (!string.IsNullOrEmpty(selectedUid))
            {
                fleetStore?.SelectPrimaryNode(selectedUid);
                return true;
            }
            return false;
        }

        public string BuildSelectedRobotInspectionSummary()
        {
            if (fleetStore == null || string.IsNullOrEmpty(fleetStore.PrimarySelectedUid))
                return "Map Inspector: No robot selected (click marker on Tactical Table).";
            var n = fleetStore.GetNode(fleetStore.PrimarySelectedUid);
            if (n == null)
                return "Map Inspector: Selected UID not in store.";
            return string.Format(
                "Map Inspector -> {0} ({1}) | Kind={2} | Pose=({3:F0},{4:F0})cm [{5}, Uncert={6:F2}m] | FootprintR={7:F1}cm | TrajPts={8} | E-Stop={9}",
                n.nodeName, n.nodeUid, n.nodeKind, n.poseCm.x, n.poseCm.y,
                n.localizationVerified ? "VERIFIED" : n.poseProvenance,
                n.localizationUncertaintyM, geometry.EffectiveRadiusCm,
                GetActualTrajectoryCount(n.nodeUid), n.estopLatched ? "LATCHED" : "CLEAR");
        }

        public int MaxTrajectoryPoints =>
            performanceProfile == VisualPerformanceProfile.Low ? 25 :
            performanceProfile == VisualPerformanceProfile.Medium ? 80 : 200;

        /// <summary>
        /// Audited coordinate conversion:
        /// Backend: Right-handed 2D XY in centimeters (+X East, +Y North).
        /// Unity:   Left-handed 3D XZ in meters (+X East, +Z North, +Y Up).
        /// </summary>
        public Vector3 BackendCmToTableLocal(Vector2 poseCm)
        {
            float scale = metersPerBackendMeter * 0.01f;
            return new Vector3(poseCm.x * scale, tableSurfaceY, poseCm.y * scale);
        }

        /// <summary>
        /// Inverse conversion for XR ray / mouse table clicks -> Backend XY centimeters.
        /// </summary>
        public Vector2 TableLocalToBackendCm(Vector3 localPos)
        {
            float inv = 100f / Mathf.Max(0.01f, metersPerBackendMeter);
            return new Vector2(localPos.x * inv, localPos.z * inv);
        }

        /// <summary>
        /// Audited yaw handedness conversion:
        /// Backend theta = 0 rad (+X East), CCW positive.
        /// Unity Y-rotation = 0 deg (+Z North), CW positive => unityYawDeg = 90 - thetaDeg.
        /// </summary>
        public static float BackendHeadingRadToUnityYawDeg(float thetaRad)
        {
            float deg = thetaRad * Mathf.Rad2Deg;
            return Mathf.Repeat(90f - deg, 360f);
        }

        public bool LoadGeometryProfileFromJson(string jsonPath, string profileName = null)
        {
            if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath))
                return false;
            try
            {
                var root = JObject.Parse(File.ReadAllText(jsonPath));
                string chosen = string.IsNullOrEmpty(profileName)
                    ? (root.Value<string>("default_profile") ?? "vresq_a02_3d_printed_v1")
                    : profileName;
                var prof = root["profiles"]?[chosen] as JObject;
                if (prof == null) return false;

                geometry = new ChassisGeometryProfile
                {
                    profileName = chosen,
                    lengthCm = prof.Value<float?>("length_cm") ?? 28f,
                    widthCm = prof.Value<float?>("width_cm") ?? 22f,
                    wheelbaseCm = prof.Value<float?>("wheelbase_cm") ?? 19.5f,
                    collisionRadiusCm = prof.Value<float?>("collision_radius_cm") ?? 17.8f,
                    safetyMarginCm = prof.Value<float?>("safety_margin_cm") ?? 5.0f
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void OnEnable()
        {
            if (fleetStore == null) fleetStore = FleetStateStore.Instance;
            if (tableRoot == null) tableRoot = transform;
            if (fleetStore != null) fleetStore.OnFleetChanged += SyncMarkersFromStore;
        }

        private void OnDisable()
        {
            if (fleetStore != null) fleetStore.OnFleetChanged -= SyncMarkersFromStore;
        }

        public void SyncMarkersFromStore()
        {
            if (fleetStore == null || tableRoot == null) return;
            var nodes = fleetStore.GetAllNodesSorted();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var n in nodes)
            {
                seen.Add(n.nodeUid);
                if (!_activeMarkers.TryGetValue(n.nodeUid, out var marker))
                {
                    marker = AcquireMarker(n.nodeUid, n.nodeKind);
                    _activeMarkers[n.nodeUid] = marker;
                }

                // Authoritative target pose (never overwritten by visual smoothing)
                Vector3 authLocal = BackendCmToTableLocal(n.poseCm);
                Quaternion authRot = Quaternion.Euler(0f, BackendHeadingRadToUnityYawDeg(n.headingRad), 0f);

                if (enableRenderSmoothing && Application.isPlaying)
                {
                    marker.transform.localPosition = Vector3.Lerp(marker.transform.localPosition, authLocal, Time.deltaTime * renderSmoothSpeed);
                    marker.transform.localRotation = Quaternion.Slerp(marker.transform.localRotation, authRot, Time.deltaTime * renderSmoothSpeed);
                }
                else
                {
                    marker.transform.localPosition = authLocal;
                    marker.transform.localRotation = authRot;
                }

                // Scale marker to physical chassis dimensions (or static relay tower for ComputeRelay)
                float s = metersPerBackendMeter * 0.01f;
                if (n.nodeKind == NodeKind.ComputeRelay)
                    marker.transform.localScale = new Vector3(0.04f, 0.14f, 0.04f); // Network relay tower
                else
                    marker.transform.localScale = new Vector3(geometry.widthCm * s, 0.04f, geometry.lengthCm * s);

                // Color by pose provenance & safety state
                var rend = marker.GetComponent<Renderer>();
                if (rend != null && rend.sharedMaterial != null)
                {
                    Color c = n.estopLatched ? CommandCenterTheme.SafetyRed :
                              n.nodeKind == NodeKind.ComputeRelay ? CommandCenterTheme.AccentCyan :
                              n.domain == TelemetryDomain.Simulated ? CommandCenterTheme.StatusAmber :
                              n.localizationVerified ? CommandCenterTheme.StatusGreen :
                              CommandCenterTheme.TextMuted;
                    if (Application.isPlaying) rend.material.color = c;
                }

                // Bounded trajectory history (only for mobile robots)
                if (n.nodeKind == NodeKind.MobileRobot)
                {
                    if (!_trajectories.TryGetValue(n.nodeUid, out var traj))
                    {
                        traj = new List<Vector3>(MaxTrajectoryPoints);
                        _trajectories[n.nodeUid] = traj;
                    }
                    if (traj.Count == 0 || Vector3.Distance(traj[traj.Count - 1], authLocal) > 0.005f)
                    {
                        traj.Add(authLocal);
                        while (traj.Count > MaxTrajectoryPoints) traj.RemoveAt(0);
                    }
                }
            }

            // Return removed nodes to pool (zero Destroy GC churn)
            var toRelease = new List<string>();
            foreach (var kv in _activeMarkers)
            {
                if (!seen.Contains(kv.Key)) toRelease.Add(kv.Key);
            }
            foreach (var uid in toRelease)
            {
                ReleaseMarker(_activeMarkers[uid]);
                _activeMarkers.Remove(uid);
                _trajectories.Remove(uid);
            }

            SyncExclusionZonesFromStore();
        }

        public void SyncExclusionZonesFromStore()
        {
            if (fleetStore == null || tableRoot == null) return;
            var zones = fleetStore.UncertainZones;
            while (_exclusionMarkers.Count < zones.Count)
            {
                var zObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                zObj.name = "FaultExclusionZone_" + _exclusionMarkers.Count;
                zObj.transform.SetParent(tableRoot, false);
                _exclusionMarkers.Add(zObj);
            }
            float s = metersPerBackendMeter * 0.01f;
            for (int i = 0; i < _exclusionMarkers.Count; i++)
            {
                bool active = i < zones.Count;
                _exclusionMarkers[i].SetActive(active);
                if (!active) continue;
                var z = zones[i];
                _exclusionMarkers[i].transform.localPosition = BackendCmToTableLocal(z.centerCm);
                float diam = z.radiusCm * 2f * s;
                _exclusionMarkers[i].transform.localScale = new Vector3(diam, 0.005f, diam);
            }
        }

        private GameObject AcquireMarker(string uid, NodeKind kind)
        {
            GameObject go;
            if (_markerPool.Count > 0)
            {
                go = _markerPool.Dequeue();
                go.SetActive(true);
            }
            else
            {
                go = GameObject.CreatePrimitive(kind == NodeKind.ComputeRelay ? PrimitiveType.Cylinder : PrimitiveType.Cube);
                go.transform.SetParent(tableRoot, false);
            }
            go.name = (kind == NodeKind.ComputeRelay ? "Relay_" : "Robot_") + uid;
            return go;
        }

        private void ReleaseMarker(GameObject go)
        {
            if (go == null) return;
            go.SetActive(false);
            _markerPool.Enqueue(go);
        }

        public void ClearPoolAndMarkers()
        {
            foreach (var kv in _activeMarkers)
                if (kv.Value != null) DestroyImmediate(kv.Value);
            _activeMarkers.Clear();
            while (_markerPool.Count > 0)
            {
                var g = _markerPool.Dequeue();
                if (g != null) DestroyImmediate(g);
            }
            _trajectories.Clear();
        }
    }
}
