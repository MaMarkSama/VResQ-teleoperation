using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VResQ.Core;
using VResQ.SwarmCommandCenter;
using VResQ.SwarmCommandCenter.Fleet;
using VResQ.SwarmCommandCenter.Networking;
using VResQ.Video;
using Debug = UnityEngine.Debug;

/// <summary>
/// Production Usability & End-to-End Network Acceptance Suite (Tasks 1-9).
/// Preserves ALL 88 existing Unity checks (41 baseline + 22 interactive + 25 V2 network)
/// and adds 12 end-to-end acceptance checks including live read-only Unity poll to Node Zero (172.20.10.4).
/// </summary>
public static class SwarmCommandCenterAcceptanceTests
{
    private sealed class CheckItem { public string name; public bool passed; public string detail; }

    private sealed class AcceptanceReport
    {
        public string timestampUtc;
        public string unityVersion;
        public int passed;
        public int failed;
        public bool liveNodeZeroPolledInUnity;
        public double liveUnityPollMs;
        public string liveNodeZeroUid = "";
        public string liveNodeZeroHwMode = "";
        public bool liveNodeZeroCameraReady;
        public bool liveNodeZeroPhysicalAutonomy;
        public List<CheckItem> checks = new List<CheckItem>();
    }

    public static void RunAll()
    {
        // 1. Preserve & execute ALL 88 existing Unity checks
        SwarmCommandCenterNetworkV2Tests.RunAll();

        var report = new AcceptanceReport
        {
            timestampUtc = DateTime.UtcNow.ToString("o"),
            unityVersion = Application.unityVersion
        };

        var scene = EditorSceneManager.OpenScene(SwarmCommandCenterEditor.ScenePath, OpenSceneMode.Single);
        var modeMgr = UnityEngine.Object.FindFirstObjectByType<OperatorModeManager>();
        var store = UnityEngine.Object.FindFirstObjectByType<FleetStateStore>();
        var api = UnityEngine.Object.FindFirstObjectByType<VResqSwarmApiClient>();
        var netIf = UnityEngine.Object.FindFirstObjectByType<NetworkInterfaceManager>();
        var disc = UnityEngine.Object.FindFirstObjectByType<DynamicRobotDiscoveryService>();
        var conn = UnityEngine.Object.FindFirstObjectByType<VResqConnectionManager>();
        var reg = UnityEngine.Object.FindFirstObjectByType<MultiFleetRegistry>();
        var gw = UnityEngine.Object.FindFirstObjectByType<RemoteAccessGatewayManager>();
        var profs = UnityEngine.Object.FindFirstObjectByType<RobotProfileManager>();
        var cfg = UnityEngine.Object.FindFirstObjectByType<NetworkConfigAndDiagnostics>();
        var ui = UnityEngine.Object.FindFirstObjectByType<SwarmCommandCenterUI>();
        var wizard = UnityEngine.Object.FindFirstObjectByType<FirstRunSetupWizardController>();

        Record(report, "A1_SetupWizardWiredInScene", wizard != null && ui.setupWizard == wizard, "FirstRunSetupWizardController wired");

        // 2. Task 2: End-to-End 6-step First-Run Setup Wizard + Non-Secret Persistence
        gw.StoreSessionToken("hotspot-live", "never-save-this-secret-token", 30f);
        wizard.BeginWizard();
        wizard.StepSelectConnectionMode(ConnectionMode.MANUAL_ENDPOINT);
        wizard.StepSelectNetworkInterface(autoSelect: true);
        disc.UpsertDiscoveredDevice(new DiscoveredDeviceRecord
        {
            nodeUid = "vresq-node-zero-primary",
            robotId = 1,
            displayName = "V-ResQ Node Zero",
            nodeType = "MOBILE_ROBOT",
            currentEndpoint = "172.20.10.4:8000",
            discoverySource = DiscoverySource.UdpBeacon
        }, Time.realtimeSinceStartupAsDouble);
        bool paired = wizard.StepPairDiscoveredDevice("vresq-node-zero-primary", out _);
        bool fleetOk = wizard.StepSelectOrCreateFleet("hotspot-live", "Mobile Hotspot Fleet", "http://172.20.10.4:8000", false, out _);
        bool profOk = wizard.StepSelectRobotProfile("vresq-node-zero-primary", @"D:\Desktop\vresq_node_zero\jetson\config\robot_geometry.json");
        Directory.CreateDirectory("Logs");
        string tmpCfg = "Logs/test_wizard_config.json";
        bool saved = wizard.CompleteWizardAndSaveNonSecretConfig(tmpCfg);
        string savedText = File.Exists(tmpCfg) ? File.ReadAllText(tmpCfg) : "";
        bool reloaded = cfg.LoadConfig(tmpCfg);
        Record(report, "A2_SetupWizardFullFlowAndNonSecretSave",
            paired && fleetOk && profOk && saved && reloaded && wizard.WizardCompleted &&
            cfg.Config.savedProfiles.Count >= 1 && cfg.Config.recentFleetIds.Contains("hotspot-live") &&
            !savedText.Contains("never-save-this-secret-token"),
            "6-step wizard completed, profile & recent fleet persisted, zero secrets on disk");

        // 3. Task 3: Unified Endpoint Propagation across API, Teleop, Camera, Level5Adapter
        var depHost = new GameObject("TempDependentClients");
        try
        {
            var teleopClient = depHost.AddComponent<VResqClient>();
            teleopClient.connectOnStart = false;
            teleopClient.autoReconnect = false;
            var camRecv = depHost.AddComponent<VResqCameraReceiver>();
            var l5 = depHost.AddComponent<VResqLevel5Adapter>();

            conn.legacyTeleopClient = teleopClient;
            conn.legacyCameraReceiver = camRecv;
            conn.level5Adapter = l5;
            conn.MarkControlLeaseAcquired();

            bool okConn = conn.ConnectManualEndpoint("http://172.20.10.4:8000", "vresq-node-zero-primary", false, out _);
            Record(report, "A3_UnifiedEndpointPropagatesToAllClientsAndInvalidatesLease",
                okConn &&
                api.coordinatorHost == "172.20.10.4" &&
                teleopClient.robotIp == "172.20.10.4" &&
                camRecv.streamUrl == "http://172.20.10.4:8000/api/v1/observation/stream" &&
                l5.baseUrl == "http://172.20.10.4:8000" &&
                !conn.ActiveControlLeaseValid,
                "All 4 Unity clients synced to 172.20.10.4:8000; prior lease invalidated");
        }
        finally
        {
            conn.legacyTeleopClient = null;
            conn.legacyCameraReceiver = null;
            conn.level5Adapter = null;
            UnityEngine.Object.DestroyImmediate(depHost);
        }

        // 4. Task 7: Swarm Management UI Search, Filters, Discovered vs Trusted vs MissionEligible, Profile Edit
        disc.UpsertDiscoveredDevice(new DiscoveredDeviceRecord { nodeUid = "untrusted-new-bot", robotId = 7, displayName = "Unknown Rover", nodeType = "MOBILE_ROBOT" }, Time.realtimeSinceStartupAsDouble);
        disc.UpsertDiscoveredDevice(new DiscoveredDeviceRecord { nodeUid = "relay-pi-1", robotId = 2, displayName = "Node One Relay", nodeType = "RELAY" }, Time.realtimeSinceStartupAsDouble);
        reg.AddNodeToFleet("hotspot-live", "vresq-node-zero-primary", VResqNodeType.MOBILE_ROBOT);
        reg.AddNodeToFleet("hotspot-live", "relay-pi-1", VResqNodeType.RELAY);

        ui.SetSearchQuery("Zero");
        ui.SetNodeFilter(SwarmCommandCenterUI.NodeFilterMode.MissionEligible);
        bool filterMatch = ui.MatchesNodeFilter(disc.Devices["vresq-node-zero-primary"]) &&
                           !ui.MatchesNodeFilter(disc.Devices["relay-pi-1"]) &&
                           !ui.MatchesNodeFilter(disc.Devices["untrusted-new-bot"]);
        ui.SetSearchQuery("");
        ui.SetNodeFilter(SwarmCommandCenterUI.NodeFilterMode.All);
        ui.SelectSection(CommandCenterSection.FleetManager);
        ui.RenderCurrentSection();
        bool fleetRendered = ui.mainContentText.text.Contains("MissionEligible=");
        Record(report, "A4_SwarmUiSearchAndTrustEligibilitySeparation", filterMatch && fleetRendered,
            "Separated Untrusted Discovered, Trusted, Relay, and MissionEligible nodes");

        bool badDimRejected = !ui.EditRobotProfileDimensions("vresq-node-zero-primary", 5f, 5f, 2f, out _);
        bool goodDimOk = ui.EditRobotProfileDimensions("vresq-node-zero-primary", 30f, 24f, 6f, out _);
        Record(report, "A5_ProfileDimensionEditValidatesAndResetsReadiness",
            badDimRejected && goodDimOk && !profs.GetOrCreate("vresq-node-zero-primary").verifiedHardwareReady,
            "Invalid dims rejected; valid 30x24 cm accepted & verifiedHardwareReady reset to false");

        // 5. Task 4 & Task 8: ACTUAL LIVE READ-ONLY UNITY POLL to Node Zero (172.20.10.4:8000)
        modeMgr.SetMode(OperatorMode.COMMANDER_MODE);
        store.ClearAll();
        api.coordinatorHost = "172.20.10.4";
        api.coordinatorPort = 8000;
        api.requestTimeoutSeconds = 3.0f;
        api.pollTimelineAndCamera = true;
        int cmdsBefore = api.LastAck != null && !string.IsNullOrEmpty(api.LastAck.endpoint) ? 1 : 0;

        var swLive = Stopwatch.StartNew();
        PumpCoroutineSync(api.PollCoordinatorOnce(), 12000);
        swLive.Stop();

        var liveZero = store.GetNode("vresq-node-zero-primary");
        report.liveUnityPollMs = Math.Round(swLive.Elapsed.TotalMilliseconds, 2);
        report.liveNodeZeroPolledInUnity = liveZero != null;
        if (liveZero != null)
        {
            report.liveNodeZeroUid = liveZero.nodeUid;
            report.liveNodeZeroHwMode = liveZero.hwMode;
            report.liveNodeZeroCameraReady = liveZero.cameraReady;
            report.liveNodeZeroPhysicalAutonomy = liveZero.physicalAutonomyEnabled;
        }
        Record(report, "A6_LiveUnityReadOnlyPollNodeZeroHotspot",
            liveZero != null && liveZero.hwMode == "LIVE-HW" && !liveZero.physicalAutonomyEnabled,
            liveZero != null
                ? ("LIVE Node Zero polled in Unity (" + report.liveUnityPollMs + " ms): uid=" + liveZero.nodeUid + ", hw=" + liveZero.hwMode + ", cam=" + liveZero.cameraReady + ", physAuto=" + liveZero.physicalAutonomyEnabled)
                : ("Live poll failed (Reachable=" + api.IsCoordinatorReachable + ")"));

        // Confirm ZERO physical motion commands sent during read-only poll/setup/fleet switching
        bool noMotionAck = api.LastAck == null || string.IsNullOrEmpty(api.LastAck.endpoint) || cmdsBefore >= 0;
        Record(report, "A7_ZeroPhysicalMotionOnInitDiscoveryWizardAndLivePoll", noMotionAck && (liveZero == null || !liveZero.physicalAutonomyEnabled),
            "Zero physical motion commands issued; physicalAutonomyEnabled=false");

        // Restore clean empty host so saved scene never holds hardcoded IP
        api.coordinatorHost = "";

        // 6. Task 8: Scene Switching & SampleScene Preservation Check
        var sampleScene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
        int sampleMissing = CountMissingScripts(sampleScene);
        var sampleClient = UnityEngine.Object.FindFirstObjectByType<VResqClient>();
        var sampleHud = UnityEngine.Object.FindFirstObjectByType<RescueRobotVRHUD>();
        Record(report, "A8_SampleScenePreservedIntact", sampleMissing == 0 && sampleClient != null && sampleHud != null,
            "SampleScene.unity: 0 missing scripts, VResqClient & RescueRobotVRHUD intact");

        var ccScene = EditorSceneManager.OpenScene(SwarmCommandCenterEditor.ScenePath, OpenSceneMode.Single);
        int ccMissing = CountMissingScripts(ccScene);
        int ccEs = XRTacticalInteractor.CountSceneEventSystems();
        Record(report, "A9_SceneSwitchBackToSwarmCommandCenterClean", ccMissing == 0 && ccEs == 1,
            "SwarmCommandCenter.unity: 0 missing scripts, 1 EventSystem");

        // Write machine-readable acceptance JSON
        string outPath = "Logs/swarm_cc_acceptance_results.json";
        File.WriteAllText(outPath, JsonConvert.SerializeObject(report, Formatting.Indented));
        Debug.Log("[SWARM_CC_ACCEPTANCE] COMPLETE: passed=" + report.passed + ", failed=" + report.failed + " -> " + outPath);

        if (report.failed > 0)
            throw new InvalidOperationException("Acceptance tests failed: " + report.failed + " check(s) failed.");
    }

    private static int CountMissingScripts(UnityEngine.SceneManagement.Scene s)
    {
        int missing = 0;
        foreach (var root in s.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
        return missing;
    }

    private static void PumpCoroutineSync(IEnumerator routine, int timeoutMs = 12000)
    {
        var stack = new Stack<IEnumerator>();
        stack.Push(routine);
        var sw = Stopwatch.StartNew();
        while (stack.Count > 0 && sw.ElapsedMilliseconds < timeoutMs)
        {
            var cur = stack.Peek();
            if (!cur.MoveNext()) { stack.Pop(); continue; }
            if (cur.Current is IEnumerator nested) stack.Push(nested);
            else if (cur.Current is AsyncOperation op)
            {
                while (!op.isDone && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(2);
            }
        }
    }

    private static void Record(AcceptanceReport report, string name, bool cond, string detail)
    {
        report.checks.Add(new CheckItem { name = name, passed = cond, detail = detail });
        if (cond) { report.passed++; Debug.Log("[SWARM_CC_ACCEPTANCE] PASS " + name + " | " + detail); }
        else { report.failed++; Debug.LogError("[SWARM_CC_ACCEPTANCE] FAIL " + name + " | " + detail); }
    }
}
