using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VResQ.SwarmCommandCenter;
using VResQ.SwarmCommandCenter.Fleet;
using VResQ.SwarmCommandCenter.Networking;
using Debug = UnityEngine.Debug;

public static class SwarmCommandCenterEditor
{
    public const string ScenePath = "Assets/Scenes/SwarmCommandCenter.unity";
    public const string PrefabDir = "Assets/VResQ/SwarmCommandCenter/Prefabs";
    public const string PrefabPath = "Assets/VResQ/SwarmCommandCenter/Prefabs/SwarmCommandCenterRig.prefab";

    [MenuItem("V-ResQ/Swarm Command Center/Setup")]
    public static void SetupCommandCenterScene()
    {
        EnsureDirectory("Assets/Scenes");
        EnsureDirectory(PrefabDir);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 1. Camera & Lighting (comfortable VR/Desktop command view)
        var camObj = new GameObject("Main Camera");
        camObj.tag = "MainCamera";
        var cam = camObj.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = CommandCenterTheme.BgNavy;
        cam.transform.position = new Vector3(0f, 1.45f, -0.35f);
        cam.transform.LookAt(new Vector3(0f, 1.10f, 1.25f));
        camObj.AddComponent<AudioListener>();

        var lightObj = new GameObject("Directional Light");
        var light = lightObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.15f;
        light.color = new Color(0.92f, 0.96f, 1.0f);
        lightObj.transform.rotation = Quaternion.Euler(48f, -25f, 0f);

        // 2. Single EventSystem (never duplicate)
        EnsureSingleEventSystem();

        // 3. Modular SwarmCommandCenterRig (reusable additive prefab)
        var rig = new GameObject("SwarmCommandCenterRig");

        var modeManager = rig.AddComponent<OperatorModeManager>();
        var fleetStore = rig.AddComponent<FleetStateStore>();
        var apiClient = rig.AddComponent<VResqSwarmApiClient>();
        apiClient.autoPoll = false; // Never poll or actuate on scene open
        apiClient.modeManager = modeManager;
        apiClient.fleetStore = fleetStore;

        var safetyGuard = rig.AddComponent<SafetyAuthorityGuard>();
        safetyGuard.modeManager = modeManager;
        safetyGuard.fleetStore = fleetStore;
        safetyGuard.apiClient = apiClient;

        var missionPlanner = rig.AddComponent<MissionPlannerController>();
        missionPlanner.fleetStore = fleetStore;
        missionPlanner.safetyGuard = safetyGuard;
        missionPlanner.apiClient = apiClient;

        var activeVision = rig.AddComponent<ActiveVisionPanelController>();
        activeVision.modeManager = modeManager;
        activeVision.fleetStore = fleetStore;
        activeVision.apiClient = apiClient;

        var simLab = rig.AddComponent<SimulationLabController>();
        simLab.modeManager = modeManager;
        simLab.fleetStore = fleetStore;

        var replayCtrl = rig.AddComponent<BenchmarkReplayController>();
        replayCtrl.modeManager = modeManager;
        replayCtrl.fleetStore = fleetStore;

        var topologyCtrl = rig.AddComponent<SwarmTopologyController>();
        topologyCtrl.fleetStore = fleetStore;
        topologyCtrl.apiClient = apiClient;

        var decisionCtrl = rig.AddComponent<ExplainableDecisionController>();
        decisionCtrl.fleetStore = fleetStore;
        decisionCtrl.apiClient = apiClient;

        var cameraWallCtrl = rig.AddComponent<MultiRobotCameraWallController>();
        cameraWallCtrl.fleetStore = fleetStore;
        cameraWallCtrl.activeVision = activeVision;
        cameraWallCtrl.apiClient = apiClient;

        // V2 Dynamic Networking, Multi-Fleet, Remote Gateway, Profiles & Diagnostics (N1-N15)
        var netIfMgr = rig.AddComponent<NetworkInterfaceManager>();
        var discSvc = rig.AddComponent<DynamicRobotDiscoveryService>();
        discSvc.interfaceManager = netIfMgr;
        var connMgr = rig.AddComponent<VResqConnectionManager>();
        connMgr.interfaceManager = netIfMgr;
        connMgr.discoveryService = discSvc;
        connMgr.apiClient = apiClient;
        connMgr.operatorModeManager = modeManager;

        var fleetReg = rig.AddComponent<MultiFleetRegistry>();
        fleetReg.EnsureDefaultFleet();
        var remoteGw = rig.AddComponent<RemoteAccessGatewayManager>();
        remoteGw.interfaceManager = netIfMgr;
        remoteGw.discoveryService = discSvc;
        var robotProfs = rig.AddComponent<RobotProfileManager>();
        var cfgDiag = rig.AddComponent<NetworkConfigAndDiagnostics>();
        cfgDiag.interfaceManager = netIfMgr;
        cfgDiag.discoveryService = discSvc;
        cfgDiag.connectionManager = connMgr;
        cfgDiag.fleetRegistry = fleetReg;
        cfgDiag.remoteGateway = remoteGw;
        cfgDiag.robotProfiles = robotProfs;
        cfgDiag.apiClient = apiClient;

        var wizard = rig.AddComponent<FirstRunSetupWizardController>();
        wizard.interfaceManager = netIfMgr;
        wizard.discoveryService = discSvc;
        wizard.connectionManager = connMgr;
        wizard.fleetRegistry = fleetReg;
        wizard.robotProfiles = robotProfs;
        wizard.remoteGateway = remoteGw;
        wizard.configDiagnostics = cfgDiag;
        wizard.safetyGuard = safetyGuard;

        // 4. 3D Tactical Table Digital Twin
        var tableObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        tableObj.name = "TacticalTable";
        tableObj.transform.SetParent(rig.transform, false);
        tableObj.transform.position = new Vector3(0f, 0.78f, 0.95f);
        tableObj.transform.localScale = new Vector3(1.30f, 0.04f, 1.30f);
        ApplySolidColor(tableObj, CommandCenterTheme.BgGraphite);

        var tableMarkerRoot = new GameObject("TableMarkerRoot");
        tableMarkerRoot.transform.SetParent(rig.transform, false);
        tableMarkerRoot.transform.position = new Vector3(0f, 0.80f, 0.95f);

        var twin = rig.AddComponent<TacticalTableDigitalTwin>();
        twin.fleetStore = fleetStore;
        twin.tableRoot = tableMarkerRoot.transform;
        twin.metersPerBackendMeter = 0.35f;
        twin.tableSurfaceY = 0.02f;

        // 5. World-Space Command Center Canvas (12 primary nav + V2 sections + 5 mode switchers + global E-Stop)
        var canvasObj = BuildCommandCenterCanvas(
            rig.transform, modeManager, fleetStore, apiClient, safetyGuard,
            missionPlanner, activeVision, cameraWallCtrl, twin, topologyCtrl, decisionCtrl, simLab, replayCtrl);
        var uiComp = canvasObj.GetComponent<SwarmCommandCenterUI>();
        uiComp.interfaceManager = netIfMgr;
        uiComp.discoveryService = discSvc;
        uiComp.connectionManager = connMgr;
        uiComp.fleetRegistry = fleetReg;
        uiComp.remoteGateway = remoteGw;
        uiComp.robotProfiles = robotProfs;
        uiComp.configDiagnostics = cfgDiag;
        uiComp.setupWizard = wizard;

        // 6. XR + Desktop Tactical Interactor
        var interactor = rig.AddComponent<XRTacticalInteractor>();
        interactor.modeManager = modeManager;
        interactor.tacticalTable = twin;
        interactor.missionPlanner = missionPlanner;
        interactor.commandCenterCanvasRoot = canvasObj.transform;

        // Save reusable additive prefab
        PrefabUtility.SaveAsPrefabAssetAndConnect(rig, PrefabPath, InteractionMode.AutomatedAction);

        // Save standalone SwarmCommandCenter scene (SampleScene.unity stays untouched)
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[SWARM_CC_EDITOR] Setup complete: " + ScenePath + " & " + PrefabPath);
    }

    [MenuItem("V-ResQ/Swarm Command Center/Validate Scene")]
    public static void ValidateScene()
    {
        if (!File.Exists(ScenePath))
            throw new InvalidOperationException("SwarmCommandCenter scene missing at " + ScenePath + ". Run Setup first.");

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        int missingScripts = 0;
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
        }
        Require(missingScripts == 0, "Zero missing scripts in SwarmCommandCenter scene");

        int eventSystems = XRTacticalInteractor.CountSceneEventSystems();
        Require(eventSystems == 1, "Exactly one EventSystem in SwarmCommandCenter scene (found " + eventSystems + ")");

        var modeMgr = UnityEngine.Object.FindFirstObjectByType<OperatorModeManager>();
        var store = UnityEngine.Object.FindFirstObjectByType<FleetStateStore>();
        var api = UnityEngine.Object.FindFirstObjectByType<VResqSwarmApiClient>();
        var safety = UnityEngine.Object.FindFirstObjectByType<SafetyAuthorityGuard>();
        var ui = UnityEngine.Object.FindFirstObjectByType<SwarmCommandCenterUI>();
        var twin = UnityEngine.Object.FindFirstObjectByType<TacticalTableDigitalTwin>();
        var planner = UnityEngine.Object.FindFirstObjectByType<MissionPlannerController>();
        var vision = UnityEngine.Object.FindFirstObjectByType<ActiveVisionPanelController>();
        var sim = UnityEngine.Object.FindFirstObjectByType<SimulationLabController>();
        var replay = UnityEngine.Object.FindFirstObjectByType<BenchmarkReplayController>();
        var interactor = UnityEngine.Object.FindFirstObjectByType<XRTacticalInteractor>();
        var topo = UnityEngine.Object.FindFirstObjectByType<SwarmTopologyController>();
        var dec = UnityEngine.Object.FindFirstObjectByType<ExplainableDecisionController>();
        var camWall = UnityEngine.Object.FindFirstObjectByType<MultiRobotCameraWallController>();

        Require(modeMgr != null && store != null && api != null && safety != null, "Core SwarmCommandCenter managers present");
        Require(ui != null && twin != null && planner != null && vision != null && sim != null && replay != null && interactor != null && topo != null && dec != null && camWall != null, "All Command Center subsystems present");
        Require(!api.autoPoll, "API autoPoll is disabled by default (no unprompted network/robot traffic)");
        Require(safety.LastSafetyBanner.Contains("disabled"), "Physical autonomy is disabled by default");
        Require(ui.headerStatusText != null && ui.safetyBannerText != null && ui.mainContentText != null && ui.ackStatusText != null, "SwarmCommandCenterUI TMP_Text fields are wired");
        Require(File.Exists(PrefabPath), "Reusable additive prefab exists at " + PrefabPath);

        Debug.Log("[SWARM_CC_EDITOR] PASS ValidateScene: all checks green.");
    }

    [MenuItem("V-ResQ/Swarm Command Center/Setup Network and Fleet Manager")]
    public static void SetupNetworkAndFleetManager() => SetupCommandCenterScene();

    [MenuItem("V-ResQ/Swarm Command Center/Validate Network Configuration")]
    public static void ValidateNetworkConfiguration()
    {
        ValidateScene();
        var api = UnityEngine.Object.FindFirstObjectByType<VResqSwarmApiClient>();
        Require(string.IsNullOrEmpty(api.coordinatorHost), "No hardcoded robot IP in VResqSwarmApiClient.coordinatorHost");
        var netIf = UnityEngine.Object.FindFirstObjectByType<NetworkInterfaceManager>();
        var conn = UnityEngine.Object.FindFirstObjectByType<VResqConnectionManager>();
        var reg = UnityEngine.Object.FindFirstObjectByType<MultiFleetRegistry>();
        var gw = UnityEngine.Object.FindFirstObjectByType<RemoteAccessGatewayManager>();
        Require(netIf != null && conn != null && reg != null && gw != null, "All V2 Networking & Multi-Fleet managers wired");
        Require(!gw.remoteAccessEnabled && !gw.remoteMotionApproved, "Remote access & remote motion disabled by default");
        Debug.Log("[SWARM_CC_EDITOR] PASS ValidateNetworkConfiguration");
    }

    [MenuItem("V-ResQ/Swarm Command Center/Discover Local Fleet")]
    public static void DiscoverLocalFleet()
    {
        var netIf = UnityEngine.Object.FindFirstObjectByType<NetworkInterfaceManager>();
        if (netIf != null)
        {
            int count = netIf.RefreshInterfaces(true);
            Debug.Log("[SWARM_CC_EDITOR] Enumerated " + count + " OS interfaces. Selected: " + (netIf.SelectedInterface?.name ?? "NONE"));
        }
    }

    [MenuItem("V-ResQ/Swarm Command Center/Validate API Contracts")]
    public static void ValidateApiContracts() => SwarmCommandCenterInteractiveValidation.RunAll();

    [MenuItem("V-ResQ/Swarm Command Center/Validate Safety Authority")]
    public static void ValidateSafetyAuthority() => SwarmCommandCenterNetworkV2Tests.RunAll();

    [MenuItem("V-ResQ/Swarm Command Center/Run Network Regression")]
    public static void RunNetworkRegression() => SwarmCommandCenterNetworkV2Tests.RunAll();

    [MenuItem("V-ResQ/Swarm Command Center/Run Swarm Regression")]
    public static void RunSwarmRegression() => SwarmCommandCenterRegressionChecks.RunAll();

    [MenuItem("V-ResQ/Swarm Command Center/Run Regression Checks")]
    public static void RunRegressionChecks()
    {
        SwarmCommandCenterRegressionChecks.RunAll();
    }

    [MenuItem("V-ResQ/Swarm Command Center/Build Desktop")]
    public static void BuildDesktop()
    {
        if (!File.Exists(ScenePath))
            SetupCommandCenterScene();

        string buildDir = "Builds/Windows";
        Directory.CreateDirectory(buildDir);
        string exePath = Path.Combine(buildDir, "VResQ-SwarmCommandCenter.exe");

        var scenes = File.Exists("Assets/Scenes/SampleScene.unity")
            ? new[] { "Assets/Scenes/SampleScene.unity", ScenePath }
            : new[] { ScenePath };

        var opts = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = exePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(opts);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Desktop build failed: " + report.summary.result);

        Debug.Log("[SWARM_CC_EDITOR] Desktop build succeeded: " + exePath + " (" + report.summary.totalSize + " bytes)");
    }

    private static GameObject BuildCommandCenterCanvas(
        Transform parent,
        OperatorModeManager modeManager,
        FleetStateStore fleetStore,
        VResqSwarmApiClient apiClient,
        SafetyAuthorityGuard safetyGuard,
        MissionPlannerController missionPlanner,
        ActiveVisionPanelController activeVision,
        MultiRobotCameraWallController cameraWall,
        TacticalTableDigitalTwin digitalTwin,
        SwarmTopologyController topologyController,
        ExplainableDecisionController explainableDecisions,
        SimulationLabController simulationLab,
        BenchmarkReplayController benchmarkReplay)
    {
        var canvasObj = new GameObject("CommandCenterCanvas");
        canvasObj.transform.SetParent(parent, false);
        canvasObj.transform.position = new Vector3(0f, 1.48f, 1.85f);
        canvasObj.transform.localScale = Vector3.one * 0.0014f;

        var canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var rt = canvasObj.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(1440f, 820f);
        canvasObj.AddComponent<GraphicRaycaster>();

        var bg = canvasObj.AddComponent<Image>();
        bg.color = CommandCenterTheme.BgNavy;

        var ui = canvasObj.AddComponent<SwarmCommandCenterUI>();
        ui.modeManager = modeManager;
        ui.fleetStore = fleetStore;
        ui.apiClient = apiClient;
        ui.safetyGuard = safetyGuard;
        ui.missionPlanner = missionPlanner;
        ui.activeVision = activeVision;
        ui.cameraWall = cameraWall;
        ui.digitalTwin = digitalTwin;
        ui.topologyController = topologyController;
        ui.explainableDecisions = explainableDecisions;
        ui.simulationLab = simulationLab;
        ui.benchmarkReplay = benchmarkReplay;

        // Top Safety Banner
        ui.safetyBannerText = CreateText(canvasObj.transform, "SafetyBanner",
            new Vector2(0f, 375f), new Vector2(1400f, 44f), 20, CommandCenterTheme.StatusAmber,
            "PILOT MODE | PHYSICAL AUTONOMY DISABLED");

        // Header Status Bar
        ui.headerStatusText = CreateText(canvasObj.transform, "HeaderStatus",
            new Vector2(-280f, 325f), new Vector2(820f, 40f), 18, CommandCenterTheme.TextPrimary,
            "V-ResQ LEVEL 5+ SWARM COMMAND CENTER");

        // 5 Operator Mode Switcher Buttons (no robot actuation on mode switch)
        var modes = (OperatorMode[])Enum.GetValues(typeof(OperatorMode));
        string[] modeLabels = { "PILOT", "COMMANDER", "HYBRID", "SIM LAB", "REPLAY" };
        for (int i = 0; i < modes.Length; i++)
        {
            var m = modes[i];
            float mx = 155f + i * 116f;
            CreateButton(canvasObj.transform, "Mode_" + m, modeLabels[i],
                new Vector2(mx, 325f), new Vector2(110f, 38f), CommandCenterTheme.BorderSlate, 13f);
        }

        // Persistent Global Red E-Stop Button
        CreateButton(canvasObj.transform, "GlobalEStopButton", "COORDINATOR E-STOP",
            new Vector2(560f, 375f), new Vector2(240f, 42f), CommandCenterTheme.SafetyRed, 16f);

        // Left Navigation Rail (12 Primary Sections; all 21 V2 sections accessible via UI controller)
        for (int i = 0; i < 12; i++)
        {
            var sec = (CommandCenterSection)i;
            float y = 260f - i * 48f;
            CreateButton(canvasObj.transform, "Nav_" + sec, CommandCenterTheme.SectionLabel(sec),
                new Vector2(-560f, y), new Vector2(260f, 40f), CommandCenterTheme.BgGraphite, 15f);
        }

        // Main Content Area
        ui.activeSectionTitleText = CreateText(canvasObj.transform, "SectionTitle",
            new Vector2(140f, 260f), new Vector2(1060f, 44f), 24, CommandCenterTheme.AccentCyan,
            "COMMAND CENTER");

        ui.mainContentText = CreateText(canvasObj.transform, "MainContent",
            new Vector2(140f, -10f), new Vector2(1060f, 460f), 18, CommandCenterTheme.TextPrimary,
            "Awaiting telemetry or simulation scenario...");
        ui.mainContentText.alignment = TextAlignmentOptions.TopLeft;
        var content = ui.mainContentText.rectTransform;
        var viewport = new GameObject("CommandReportScroll", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
        var rect = viewport.GetComponent<RectTransform>();
        rect.SetParent(canvasObj.transform, false);
        rect.anchoredPosition = content.anchoredPosition;
        rect.sizeDelta = content.sizeDelta;
        viewport.GetComponent<Image>().color = CommandCenterTheme.BgGraphite;
        content.SetParent(rect, false);
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(-28, 460);
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var reportScroll = viewport.GetComponent<ScrollRect>();
        reportScroll.viewport = rect;
        reportScroll.content = content;
        reportScroll.horizontal = false;
        reportScroll.movementType = ScrollRect.MovementType.Clamped;
        CreateButton(canvasObj.transform, "AllocateTasks", "Allocate tasks", new Vector2(-105, -280), new Vector2(190, 42), CommandCenterTheme.BorderSlate);
        CreateButton(canvasObj.transform, "PauseMission", "Pause mission", new Vector2(105, -280), new Vector2(190, 42), CommandCenterTheme.BorderSlate);

        // Bottom ACK / Authority Footer
        ui.ackStatusText = CreateText(canvasObj.transform, "AckStatus",
            new Vector2(140f, -355f), new Vector2(1060f, 42f), 16, CommandCenterTheme.TextMuted,
            "ACK: IDLE | No active robot actuation");

        return canvasObj;
    }

    private static TMP_Text CreateText(Transform parent, string name, Vector2 anchoredPos, Vector2 size, float fontSize, Color color, string initialText)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = size;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = initialText;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.raycastTarget = false;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        return tmp;
    }

    private static Button CreateButton(Transform parent, string name, string label, Vector2 anchoredPos, Vector2 size, Color bgColor, float fontSize = 15f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = size;
        var img = go.AddComponent<Image>();
        img.color = bgColor;
        var btn = go.AddComponent<Button>();
        var txt = CreateText(go.transform, "Label", Vector2.zero, size - new Vector2(12f, 4f), fontSize, CommandCenterTheme.TextPrimary, label);
        txt.alignment = TextAlignmentOptions.Center;
        return btn;
    }

    private static void EnsureSingleEventSystem()
    {
        var existing = UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None);
        if (existing.Length > 0) return;

        var esObj = new GameObject("EventSystem");
        esObj.AddComponent<EventSystem>();
        var inputSysType = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
        if (inputSysType != null)
            esObj.AddComponent(inputSysType);
        else
            esObj.AddComponent<StandaloneInputModule>();
    }

    private static void ApplySolidColor(GameObject go, Color color)
    {
        var rend = go.GetComponent<Renderer>();
        if (rend == null) return;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (shader == null) return;
        var mat = new Material(shader);
        mat.color = color;
        rend.sharedMaterial = mat;
    }

    private static void EnsureDirectory(string dir)
    {
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
    }

    private static void Require(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException("[SWARM_CC_EDITOR] FAIL: " + msg);
        Debug.Log("[SWARM_CC_EDITOR] PASS: " + msg);
    }
}
