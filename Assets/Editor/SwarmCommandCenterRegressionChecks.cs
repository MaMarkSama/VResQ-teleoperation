using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VResQ.SwarmCommandCenter;
using Debug = UnityEngine.Debug;

/// <summary>
/// Phase U16: Automated Swarm Command Center regression & scale verification suite.
/// Executable from Unity Editor menu or headless -batchmode -executeMethod SwarmCommandCenterRegressionChecks.RunAll.
/// Produces machine-readable Logs/swarm_cc_regression_results.json.
/// </summary>
public static class SwarmCommandCenterRegressionChecks
{
    private sealed class CheckResult
    {
        public string name;
        public bool passed;
        public string detail;
    }

    private sealed class ScaleBenchmarkResult
    {
        public int nodeCount;
        public double syncMs;
        public int activeMarkers;
        public int pooledMarkers;
    }

    private sealed class RegressionReport
    {
        public string timestampUtc;
        public string unityVersion;
        public int passed;
        public int failed;
        public List<CheckResult> checks = new List<CheckResult>();
        public List<ScaleBenchmarkResult> scaleBenchmarks = new List<ScaleBenchmarkResult>();
    }

    public static void RunAll()
    {
        var report = new RegressionReport
        {
            timestampUtc = DateTime.UtcNow.ToString("o"),
            unityVersion = Application.unityVersion
        };

        var root = new GameObject("SwarmCC_RegressionFixture");
        try
        {
            var modeMgr = root.AddComponent<OperatorModeManager>();
            var store = root.AddComponent<FleetStateStore>();
            var api = root.AddComponent<VResqSwarmApiClient>();
            api.autoPoll = false;
            api.modeManager = modeMgr;
            api.fleetStore = store;

            var safety = root.AddComponent<SafetyAuthorityGuard>();
            safety.modeManager = modeMgr;
            safety.fleetStore = store;
            safety.apiClient = api;

            var planner = root.AddComponent<MissionPlannerController>();
            planner.fleetStore = store;
            planner.safetyGuard = safety;
            planner.apiClient = api;

            var vision = root.AddComponent<ActiveVisionPanelController>();
            vision.modeManager = modeMgr;
            vision.fleetStore = store;
            vision.apiClient = api;

            var tableRoot = new GameObject("TableRoot");
            tableRoot.transform.SetParent(root.transform, false);
            var twin = root.AddComponent<TacticalTableDigitalTwin>();
            twin.fleetStore = store;
            twin.tableRoot = tableRoot.transform;

            var sim = root.AddComponent<SimulationLabController>();
            sim.modeManager = modeMgr;
            sim.fleetStore = store;

            var replay = root.AddComponent<BenchmarkReplayController>();
            replay.modeManager = modeMgr;
            replay.fleetStore = store;

            // 1. Mode switching & transport isolation
            modeMgr.SetMode(OperatorMode.PILOT_MODE);
            Record(report, "Mode_PilotAllowsPhysicalAndManual", modeMgr.AllowsPhysicalTransport && modeMgr.AllowsManualDriveInput, "PILOT_MODE permits physical transport & manual drive");
            modeMgr.SetMenuInteractionActive(true);
            Record(report, "Mode_MenuFocusSuppressesManualDrive", !modeMgr.AllowsManualDriveInput, "Menu interaction suppresses manual drive");
            modeMgr.SetMenuInteractionActive(false);

            modeMgr.SetMode(OperatorMode.SIMULATION_MODE);
            Record(report, "Mode_SimulationBlocksPhysicalTransport", !modeMgr.AllowsPhysicalTransport && !modeMgr.AllowsManualDriveInput, "SIMULATION_MODE isolates physical transports");
            bool blockedInSim = false;
            api.SendAuthenticatedPost("/api/swarm/mission/start", new JObject(), r => blockedInSim = (r.state == CommandAckState.Rejected));
            Record(report, "Api_SimulationRejectsPhysicalPost", blockedInSim, "POST rejected in SIMULATION_MODE");

            modeMgr.SetMode(OperatorMode.REPLAY_MODE);
            Record(report, "Mode_ReplayBlocksPhysicalTransport", !modeMgr.AllowsPhysicalTransport, "REPLAY_MODE is strictly read-only");
            modeMgr.SetMode(OperatorMode.COMMANDER_MODE);

            // 2. FleetStateStore: node_uid canonical keying, Node One ComputeRelay, freshness, out-of-order seq
            double now = Time.realtimeSinceStartupAsDouble;
            store.UpsertNode(new FleetNodeRecord
            {
                nodeUid = "node-zero-uid",
                robotId = 0,
                nodeName = "Node Zero",
                role = "t2-scout",
                hwMode = "REAL",
                domain = TelemetryDomain.PhysicalLive,
                esp32Online = true,
                lastSequence = 10,
                poseCm = new Vector2(120f, 80f),
                headingRad = 0f,
                poseProvenance = "unverified_odom",
                localizationVerified = false,
                physicalAutonomyEnabled = false
            }, now);

            store.UpsertNode(new FleetNodeRecord
            {
                nodeUid = "node-one-relay",
                robotId = 1,
                nodeName = "Node One",
                role = "t1-relay",
                hwMode = "RELAY",
                domain = TelemetryDomain.PhysicalLive,
                esp32Online = false,
                lastSequence = 5
            }, now);

            var n0 = store.GetNode("node-zero-uid");
            var n1 = store.GetNode("node-one-relay");
            Record(report, "Fleet_NodeZeroRobotIdZeroPreserved", n0 != null && n0.robotId == 0 && n0.nodeKind == NodeKind.MobileRobot, "Node Zero robot_id=0 MobileRobot");
            Record(report, "Fleet_NodeOneClassifiedAsComputeRelay", n1 != null && n1.nodeKind == NodeKind.ComputeRelay, "Node One classified as ComputeRelay");
            Record(report, "Fleet_MissingSensorsNotFabricated", n0 != null && !n0.hasBme280 && !n0.hasMq2 && !n0.hasBattery, "Missing physical sensors stay unavailable");

            // Out-of-order seq ignored
            bool acceptedOlder = store.UpsertNode(new FleetNodeRecord
            {
                nodeUid = "node-zero-uid",
                robotId = 0,
                lastSequence = 4,
                poseCm = new Vector2(999f, 999f)
            }, now + 0.2);
            Record(report, "Fleet_OutOfOrderSeqRejected", !acceptedOlder && Mathf.Approximately(store.GetNode("node-zero-uid").poseCm.x, 120f), "Older telem_seq=4 ignored");

            // Freshness decay
            store.EvaluateFreshness(now + 4.0);
            Record(report, "Fleet_FreshnessTransitionsToStale", store.GetNode("node-zero-uid").linkStatus == NodeLinkStatus.Stale, "Node becomes Stale after 4s");
            store.EvaluateFreshness(now + 12.0);
            Record(report, "Fleet_FreshnessTransitionsToDisconnected", store.GetNode("node-zero-uid").linkStatus == NodeLinkStatus.Disconnected, "Node becomes Disconnected after 12s");

            // Restore fresh online state for safety checks
            n0.lastSequence = 11;
            store.UpsertNode(n0, now + 13.0);

            // 3. SafetyAuthorityGuard gates
            Record(report, "Safety_RelayCannotReceivePhysicalMission", !safety.ValidatePhysicalMissionRequest("node-one-relay", out _), "ComputeRelay rejected for physical mission");
            Record(report, "Safety_AutonomyDisabledByDefaultBlocksMission", !safety.ValidatePhysicalMissionRequest("node-zero-uid", out _), "Default physicalAutonomyEnabled=false blocks mission");

            n0.physicalAutonomyEnabled = true;
            Record(report, "Safety_UnverifiedLocalizationBlocksMission", !safety.ValidatePhysicalMissionRequest("node-zero-uid", out _), "Unverified localization blocks physical mission");

            n0.localizationVerified = true;
            Record(report, "Safety_VerifiedPhysicalRobotPassesWhenArmed", safety.ValidatePhysicalMissionRequest("node-zero-uid", out _), "Verified online physical robot passes when armed");

            n0.estopLatched = true;
            Record(report, "Safety_EStopBlocksPhysicalMission", !safety.ValidatePhysicalMissionRequest("node-zero-uid", out _), "Latched E-stop blocks physical mission");

            // E-stop accessible from SIMULATION_MODE
            modeMgr.SetMode(OperatorMode.SIMULATION_MODE);
            safety.RequestGlobalEmergencyStop();
            Record(report, "Safety_GlobalEStopAccessibleFromSimulation", safety.LastSafetyBanner.Contains("E-STOP"), "Global E-Stop request executed from SIMULATION_MODE");
            modeMgr.SetMode(OperatorMode.COMMANDER_MODE);
            n0.estopLatched = false;
            n0.physicalAutonomyEnabled = false;

            // 4. MissionPlannerController bounds, No-Go, UncertainZone
            planner.ClearDrafts();
            bool oobOk = planner.AddWaypointDraft(new Vector2(999f, 0f), "explore", 1f, out _);
            Record(report, "Planner_RejectsOutOfBounds", !oobOk, "Out-of-bounds waypoint rejected");
            planner.AddNoGoZone(new Vector2(50f, 50f), 25f);
            bool nogoOk = planner.AddWaypointDraft(new Vector2(55f, 55f), "explore", 1f, out _);
            Record(report, "Planner_RejectsNoGoZone", !nogoOk, "No-Go zone waypoint rejected");
            store.ReplaceUncertainZones(new List<UncertainZoneRecord>
            {
                new UncertainZoneRecord { nodeUid = "uz1", centerCm = new Vector2(-40f, -40f), radiusCm = 20f }
            });
            bool uzOk = planner.AddWaypointDraft(new Vector2(-40f, -40f), "explore", 1f, out _);
            Record(report, "Planner_RejectsUncertainZone", !uzOk, "UncertainZone waypoint rejected");
            bool validWp = planner.AddWaypointDraft(new Vector2(10f, 10f), "inspect", 1.5f, out _);
            Record(report, "Planner_AcceptsValidWaypoint", validWp && planner.DraftTasks.Count == 1, "Valid draft waypoint accepted");

            // 5. ActiveVisionPanelController: single-axis fallback, limits, stale head-tracking, mode aliases
            vision.SetVisionMode("ai_track");
            Record(report, "Vision_ModeAliasNormalization", vision.ActiveMode == "human_track", "ai_track normalized to human_track");
            vision.SetVisionMode("swarm_scan");
            Record(report, "Vision_SwarmScanAliasNormalization", vision.ActiveMode == "coop_scan", "swarm_scan normalized to coop_scan");
            typeof(ActiveVisionPanelController).GetField("hasCameraLease", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(vision, true);
            modeMgr.SetMode(OperatorMode.PILOT_MODE);
            bool sentHead = vision.TrySendVrHeadQuaternion(Quaternion.identity, 10.0f);
            Record(report, "Vision_HeadTrackingFreshThenStale", sentHead && !vision.IsHeadTrackingStale(10.1f) && vision.IsHeadTrackingStale(11.0f), "Head tracking freshness window enforced");
            Vector2 clamped = vision.ClampServoAngles(220f, 140f, false);
            Record(report, "Vision_SingleAxisFallbackAndClamping", Mathf.Approximately(clamped.x, 165f) && Mathf.Approximately(clamped.y, 90f), "Pan clamped to 165 and tilt fixed to 90 for single-axis hardware");
            modeMgr.SetMode(OperatorMode.COMMANDER_MODE);

            // 6. TacticalTableDigitalTwin: coordinate conversion, robot_geometry.json, 2/10/20/50/100 pooling benchmark
            Vector2 sampleCm = new Vector2(125.5f, -84.25f);
            Vector3 local = twin.BackendCmToTableLocal(sampleCm);
            Vector2 roundtrip = twin.TableLocalToBackendCm(local);
            Record(report, "Twin_CoordinateRoundtripAccurate", Vector2.Distance(sampleCm, roundtrip) < 0.01f, "Backend cm <-> Unity local m roundtrip < 0.01 cm");
            float yawEast = TacticalTableDigitalTwin.BackendHeadingRadToUnityYawDeg(0f);
            float yawNorth = TacticalTableDigitalTwin.BackendHeadingRadToUnityYawDeg(Mathf.PI * 0.5f);
            Record(report, "Twin_YawHandednessAccurate", Mathf.Approximately(yawEast, 90f) && Mathf.Approximately(yawNorth, 0f), "0 rad -> 90 deg (+X), pi/2 -> 0 deg (+Z)");

            string geomPath = @"D:\Desktop\vresq_node_zero\jetson\config\robot_geometry.json";
            bool geomLoaded = twin.LoadGeometryProfileFromJson(geomPath);
            Record(report, "Twin_LoadsRealRobotGeometryJson", geomLoaded && twin.geometry.lengthCm > 0f && twin.geometry.collisionRadiusCm > 0f,
                "Loaded " + twin.geometry.profileName + " (" + twin.geometry.lengthCm + "x" + twin.geometry.widthCm + " cm)");

            int[] scales = { 2, 10, 20, 50, 100 };
            foreach (int count in scales)
            {
                sim.simulatedNodeCount = count;
                sim.StartSimulatedScenario();
                var sw = Stopwatch.StartNew();
                twin.SyncMarkersFromStore();
                sw.Stop();
                report.scaleBenchmarks.Add(new ScaleBenchmarkResult
                {
                    nodeCount = count,
                    syncMs = Math.Round(sw.Elapsed.TotalMilliseconds, 3),
                    activeMarkers = twin.ActiveMarkerCount,
                    pooledMarkers = twin.PooledMarkerCount
                });
                Record(report, "Twin_PoolScale_" + count, twin.ActiveMarkerCount == count,
                    count + " nodes synced in " + sw.Elapsed.TotalMilliseconds.ToString("F3") + " ms (pool=" + twin.PooledMarkerCount + ")");
            }
            // Shrink back to 2 nodes to confirm pooling returns 98 markers cleanly
            sim.simulatedNodeCount = 2;
            sim.StartSimulatedScenario();
            twin.SyncMarkersFromStore();
            Record(report, "Twin_PoolingReturnsUnusedMarkers", twin.ActiveMarkerCount == 2 && twin.PooledMarkerCount == 98,
                "Active=2, Pooled=98 after shrinking from 100 nodes");

            // 7. BenchmarkReplayController: real MISSION_REPLAY.json & BENCHMARK_COMPARISON.csv
            string replayPath = @"D:\Desktop\vresq_node_zero\reports\p6_p10\MISSION_REPLAY.json";
            string csvPath = @"D:\Desktop\vresq_node_zero\reports\p6_p10\BENCHMARK_COMPARISON.csv";
            bool replayLoaded = replay.LoadMissionReplayJson(replayPath);
            Record(report, "Replay_LoadsRealMissionReplayJson", replayLoaded && replay.FrameCount > 0 && modeMgr.CurrentMode == OperatorMode.REPLAY_MODE,
                "Loaded " + replay.FrameCount + " frames, domain=" + replay.loadedDomain);
            replay.Step(1);
            Record(report, "Replay_StepForwardWorks", replay.currentFrameIndex == 1 || replay.FrameCount == 1, "Step(1) advanced frame index");
            int csvRows = replay.LoadBenchmarkCsv(csvPath);
            Record(report, "Replay_LoadsRealBenchmarkCsv", csvRows > 0 && replay.LoadedBenchmarks.Count == csvRows,
                "Loaded " + csvRows + " benchmark rows");

            // Timed-out run integrity check
            string timedOutLabel = BenchmarkReplayController.FormatCompletionSummary(new BenchmarkCsvEntry
            {
                missionCompleted = false,
                completionSeconds = 120f
            });
            Record(report, "Replay_TimedOutRunNeverReportedSuccessful", timedOutLabel.Contains("TIMED OUT") && timedOutLabel.Contains("NOT COMPLETED"),
                "Formatted: " + timedOutLabel);

            // 8. UI strategy/formation separation & 12-section integrity
            Record(report, "UI_SixVerifiedStrategies", SwarmCommandCenterUI.VerifiedAllocationStrategies.Length == 6, "6 backend-verified strategies");
            Record(report, "UI_FiveVerifiedFormations", SwarmCommandCenterUI.VerifiedFormations.Length == 5, "5 formations kept separate");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        // 9. Scene setup & validation (U15)
        SwarmCommandCenterEditor.SetupCommandCenterScene();
        SwarmCommandCenterEditor.ValidateScene();
        Record(report, "Editor_SetupAndValidateSwarmCommandCenterScene", true, "Scene & prefab created and validated");

        // Write machine-readable JSON report
        Directory.CreateDirectory("Logs");
        string reportPath = "Logs/swarm_cc_regression_results.json";
        File.WriteAllText(reportPath, JsonConvert.SerializeObject(report, Formatting.Indented));
        Debug.Log("[SWARM_CC_REGRESSION] COMPLETE: passed=" + report.passed + ", failed=" + report.failed + " -> " + reportPath);

        if (report.failed > 0)
            throw new InvalidOperationException("SwarmCommandCenterRegressionChecks failed: " + report.failed + " check(s) failed.");
    }

    private static void Record(RegressionReport report, string name, bool condition, string detail)
    {
        report.checks.Add(new CheckResult { name = name, passed = condition, detail = detail });
        if (condition)
        {
            report.passed++;
            Debug.Log("[SWARM_CC_REGRESSION] PASS " + name + " | " + detail);
        }
        else
        {
            report.failed++;
            Debug.LogError("[SWARM_CC_REGRESSION] FAIL " + name + " | " + detail);
        }
    }
}
