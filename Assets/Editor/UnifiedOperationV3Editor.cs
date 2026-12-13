using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VResQ.Core;
using VResQ.HMI;
using VResQ.SwarmCommandCenter;
using VResQ.SwarmCommandCenter.Fleet;
using VResQ.SwarmCommandCenter.Networking;
using VResQ.Video;

/// <summary>
/// Phases O1-O15 & O20: Controlled Additive Integration of Unified Operation V3 into SampleScene.unity.
/// Preserves existing XR Origin, EventSystem, Tactical_VR_HUD_Root, VResqClient, VResqCameraReceiver,
/// RescueRobotVRHUD, and VResqPresentationControls untouched with zero duplicated rigs/clients.
/// </summary>
public static class UnifiedOperationV3Editor
{
    public const string PrimaryScenePath = "Assets/Scenes/SampleScene.unity";
    public const string ModuleRootName = "UnifiedOperationV3_Module";

    [MenuItem("V-ResQ/Unified Operation V3/Integrate Into SampleScene")]
    public static void IntegrateIntoSampleScene()
    {
        if (!File.Exists(PrimaryScenePath))
            throw new InvalidOperationException("SampleScene.unity missing at " + PrimaryScenePath);

        // Safety rollback copy if not already created
        Directory.CreateDirectory("Logs/rollback");
        string bakPath = "Logs/rollback/SampleScene.unity.pre_v3.bak";
        if (!File.Exists(bakPath))
            File.Copy(PrimaryScenePath, bakPath, false);

        var scene = EditorSceneManager.OpenScene(PrimaryScenePath, OpenSceneMode.Single);

        // 1. Phase O15 + V3.1 Task 1: Fix missing TMP glyphs (U+2699 & non-ASCII Thai tofu boxes in bottom action button)
        int fixedGlyphs = 0;
        foreach (var tmp in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (tmp == null || string.IsNullOrEmpty(tmp.text)) continue;
            string orig = tmp.text;
            string updated = orig.Replace("\u2699", "[CFG]");
            if (updated.Contains("\u0E23\u0E2D\u0E1A\u0E19\u0E2D\u0E01"))
                updated = "[CAM] EXT/INT [Y]";
            if (updated != orig)
            {
                tmp.text = updated;
                EditorUtility.SetDirty(tmp);
                fixedGlyphs++;
            }
        }

        // 2. Remove any previous UnifiedOperationV3_Module for idempotency
        var existing = GameObject.Find(ModuleRootName);
        if (existing != null) UnityEngine.Object.DestroyImmediate(existing);

        // 3. Locate existing singletons in SampleScene (NEVER duplicate)
        var legacyClient = UnityEngine.Object.FindFirstObjectByType<VResqClient>();
        var legacyCam = UnityEngine.Object.FindFirstObjectByType<VResqCameraReceiver>();
        var legacyDisc = UnityEngine.Object.FindFirstObjectByType<VResqAutoDiscovery>();
        var legacyHud = UnityEngine.Object.FindFirstObjectByType<RescueRobotVRHUD>();
        var mainCam = Camera.main;

        // 4. Create single additive UnifiedOperationV3_Module
        var root = new GameObject(ModuleRootName);

        var modeMgr = root.AddComponent<OperatorModeManager>();
        var fleetStore = root.AddComponent<FleetStateStore>();
        var apiClient = root.AddComponent<VResqSwarmApiClient>();
        apiClient.autoPoll = false;
        apiClient.coordinatorHost = ""; // Resolved dynamically via ConnectionManager
        apiClient.modeManager = modeMgr;
        apiClient.fleetStore = fleetStore;

        var safetyGuard = root.AddComponent<SafetyAuthorityGuard>();
        safetyGuard.modeManager = modeMgr;
        safetyGuard.fleetStore = fleetStore;
        safetyGuard.apiClient = apiClient;

        var netIf = root.AddComponent<NetworkInterfaceManager>();
        var discSvc = root.AddComponent<DynamicRobotDiscoveryService>();
        discSvc.interfaceManager = netIf;
        discSvc.legacyDiscovery = legacyDisc;

        var connMgr = root.AddComponent<VResqConnectionManager>();
        connMgr.interfaceManager = netIf;
        connMgr.discoveryService = discSvc;
        connMgr.apiClient = apiClient;
        connMgr.operatorModeManager = modeMgr;
        connMgr.legacyTeleopClient = legacyClient;
        connMgr.legacyCameraReceiver = legacyCam;

        var fleetReg = root.AddComponent<MultiFleetRegistry>();
        fleetReg.EnsureDefaultFleet();
        var remoteGw = root.AddComponent<RemoteAccessGatewayManager>();
        remoteGw.interfaceManager = netIf;
        remoteGw.discoveryService = discSvc;
        var robotProfs = root.AddComponent<RobotProfileManager>();
        var cfgDiag = root.AddComponent<NetworkConfigAndDiagnostics>();
        cfgDiag.interfaceManager = netIf;
        cfgDiag.discoveryService = discSvc;
        cfgDiag.connectionManager = connMgr;
        cfgDiag.fleetRegistry = fleetReg;
        cfgDiag.remoteGateway = remoteGw;
        cfgDiag.robotProfiles = robotProfs;
        cfgDiag.apiClient = apiClient;

        var wizard = root.AddComponent<FirstRunSetupWizardController>();
        wizard.interfaceManager = netIf;
        wizard.discoveryService = discSvc;
        wizard.connectionManager = connMgr;
        wizard.fleetRegistry = fleetReg;
        wizard.robotProfiles = robotProfs;
        wizard.remoteGateway = remoteGw;
        wizard.configDiagnostics = cfgDiag;
        wizard.safetyGuard = safetyGuard;

        var planner = root.AddComponent<MissionPlannerController>();
        planner.fleetStore = fleetStore;
        planner.safetyGuard = safetyGuard;
        planner.apiClient = apiClient;

        var vision = root.AddComponent<ActiveVisionPanelController>();
        vision.modeManager = modeMgr;
        vision.fleetStore = fleetStore;
        vision.apiClient = apiClient;

        var camWall = root.AddComponent<MultiRobotCameraWallController>();
        camWall.fleetStore = fleetStore;
        camWall.activeVision = vision;
        camWall.apiClient = apiClient;

        var topo = root.AddComponent<SwarmTopologyController>();
        topo.fleetStore = fleetStore;
        topo.apiClient = apiClient;

        var dec = root.AddComponent<ExplainableDecisionController>();
        dec.fleetStore = fleetStore;
        dec.apiClient = apiClient;

        var eng = root.AddComponent<HardwareEngineeringPanelController>();
        eng.fleetStore = fleetStore;
        eng.robotProfiles = robotProfs;
        eng.apiClient = apiClient;
        eng.connectionManager = connMgr;

        var timeline = root.AddComponent<OperationalTimelineController>();
        timeline.apiClient = apiClient;
        timeline.connectionManager = connMgr;
        timeline.safetyGuard = safetyGuard;

        var sim = root.AddComponent<SimulationLabController>();
        sim.modeManager = modeMgr;
        sim.fleetStore = fleetStore;

        var replay = root.AddComponent<BenchmarkReplayController>();
        replay.modeManager = modeMgr;
        replay.fleetStore = fleetStore;

        var inputCtx = root.AddComponent<UnifiedOperationInputContext>();
        inputCtx.modeManager = modeMgr;

        // 5. Embedded 3D Tactical Table Digital Twin positioned cleanly in lower foreground of Camera.main
        Vector3 camPos = mainCam != null ? mainCam.transform.position : new Vector3(0f, 1.4f, 0f);
        Vector3 camFwd = mainCam != null ? mainCam.transform.forward : Vector3.forward;
        Vector3 flatFwd = new Vector3(camFwd.x, 0f, camFwd.z).normalized;
        if (flatFwd.sqrMagnitude < 0.01f) flatFwd = Vector3.forward;

        var tableAnchor = new GameObject("UnifiedTacticalTableAnchor");
        tableAnchor.transform.SetParent(root.transform, false);
        tableAnchor.transform.position = camPos + flatFwd * 1.45f + Vector3.down * 0.45f;
        tableAnchor.transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);

        var tableSurface = GameObject.CreatePrimitive(PrimitiveType.Cube);
        tableSurface.name = "TacticalTableSurface";
        tableSurface.transform.SetParent(tableAnchor.transform, false);
        tableSurface.transform.localScale = new Vector3(1.10f, 0.025f, 0.90f);
        ApplyTableMaterial(tableSurface, CommandCenterTheme.BgGraphite);

        var markerRoot = new GameObject("TableMarkerRoot");
        markerRoot.transform.SetParent(tableAnchor.transform, false);
        markerRoot.transform.localPosition = new Vector3(0f, 0.02f, 0f);

        var twin = root.AddComponent<TacticalTableDigitalTwin>();
        twin.fleetStore = fleetStore;
        twin.tableRoot = markerRoot.transform;
        twin.metersPerBackendMeter = 0.28f;
        twin.tableSurfaceY = 0.015f;
        tableAnchor.SetActive(false); // Hidden in default PILOT_LAYOUT; expands in COMMANDER/HYBRID/RESEARCH

        // 6. World-Space Unified Operation V3 Dock & Expandable Drawer Canvas (visible in VR, Desktop & RenderTexture)
        var shell = root.AddComponent<UnifiedOperationShellController>();
        var layoutMgr = root.AddComponent<OperationLayoutManager>();

        var canvasObj = BuildUnifiedOverlayCanvas(root.transform, camPos, flatFwd, shell, layoutMgr, safetyGuard, out var drawerPanel);

        layoutMgr.unifiedDrawerPanel = drawerPanel;
        layoutMgr.unifiedDrawerRect = drawerPanel.GetComponent<RectTransform>();
        layoutMgr.unifiedCanvasRoot = canvasObj.transform;
        layoutMgr.tacticalTableRoot = tableAnchor;
        layoutMgr.tacticalTableTransform = tableAnchor.transform;

        shell.legacyTeleopClient = legacyClient;
        shell.legacyCameraReceiver = legacyCam;
        shell.legacyAutoDiscovery = legacyDisc;
        shell.legacyVrHud = legacyHud;
        shell.layoutManager = layoutMgr;
        shell.inputContext = inputCtx;
        shell.modeManager = modeMgr;
        shell.fleetStore = fleetStore;
        shell.apiClient = apiClient;
        shell.safetyGuard = safetyGuard;
        shell.interfaceManager = netIf;
        shell.discoveryService = discSvc;
        shell.connectionManager = connMgr;
        shell.fleetRegistry = fleetReg;
        shell.remoteGateway = remoteGw;
        shell.robotProfiles = robotProfs;
        shell.configDiagnostics = cfgDiag;
        shell.setupWizard = wizard;
        shell.missionPlanner = planner;
        shell.activeVision = vision;
        shell.cameraWall = camWall;
        shell.digitalTwin = twin;
        shell.topologyController = topo;
        shell.explainableDecisions = dec;
        shell.engineeringPanel = eng;
        shell.operationalTimeline = timeline;
        shell.simulationLab = sim;
        shell.benchmarkReplay = replay;

        // Default to PILOT_LAYOUT and pre-dock onto Tactical_VR_HUD_Root so EditMode & frame 0 have ZERO overlap
        shell.DockToOperationsHud();
        layoutMgr.SetLayout(OperationLayoutMode.PILOT_LAYOUT);
        shell.RenderActiveTab();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, PrimaryScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log("[UNIFIED_OP_V3] Integrated UnifiedOperationV3_Module into SampleScene.unity (fixed U+2699 glyphs=" + fixedGlyphs + ")");
    }

    [MenuItem("V-ResQ/Unified Operation V3/Build Unified Windows Desktop")]
    public static void BuildUnifiedDesktop()
    {
        IntegrateIntoSampleScene();

        string buildDir = "Builds/Windows";
        Directory.CreateDirectory(buildDir);
        string exePath = Path.Combine(buildDir, "VResQ-UnifiedOperationV3.exe");

        var scenes = File.Exists(SwarmCommandCenterEditor.ScenePath)
            ? new[] { PrimaryScenePath, SwarmCommandCenterEditor.ScenePath }
            : new[] { PrimaryScenePath };

        var opts = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = exePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(opts);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Unified V3 Desktop build failed: " + report.summary.result);

        Debug.Log("[UNIFIED_OP_V3] Desktop build succeeded: " + exePath + " (" + report.summary.totalSize + " bytes)");
    }

    private static GameObject BuildUnifiedOverlayCanvas(
        Transform parent,
        Vector3 camPos,
        Vector3 flatFwd,
        UnifiedOperationShellController shell,
        OperationLayoutManager layoutMgr,
        SafetyAuthorityGuard safetyGuard,
        out GameObject drawerPanel)
    {
        var canvasObj = new GameObject("UnifiedOperationV3_Canvas");
        canvasObj.transform.SetParent(parent, false);
        // Positioned in front of Camera.main; top bar sits cleanly at top edge so original video screen stays clear
        canvasObj.transform.position = camPos + flatFwd * 1.55f + Vector3.up * 0.08f;
        canvasObj.transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);
        canvasObj.transform.localScale = Vector3.one * 0.00105f;

        var canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 50;
        var rt = canvasObj.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(1500f, 820f);
        canvasObj.AddComponent<GraphicRaycaster>();

        // 1. Opaque Persistent Top Unified Shell Bar (Aether-Titanium MK-VI)
        VResqStyleAssetGenerator.EnsureAllAssetsGenerated();
        Color solidNavy = VResqCyberStyle.BgCarbonSolid;
        Color solidGraphite = VResqCyberStyle.BgCard;
        var topBar = CreatePanel(canvasObj.transform, "UnifiedTopBar", new Vector2(0f, 388f), new Vector2(1480f, 76f), solidNavy);
        var topGlow = new GameObject("UnifiedTopGlow", typeof(RectTransform), typeof(Image));
        topGlow.transform.SetParent(topBar.transform, false);
        var glowRt = topGlow.GetComponent<RectTransform>();
        glowRt.anchoredPosition = new Vector2(0f, 36.5f);
        glowRt.sizeDelta = new Vector2(1420f, 3f);
        var glowImg = topGlow.GetComponent<Image>();
        glowImg.color = VResqCyberStyle.AccentIce;
        glowImg.raycastTarget = false;
        shell.topShellStatusText = CreateText(topBar.transform, "TopShellStatus", new Vector2(-280f, 19f), new Vector2(880f, 26f), 15f, VResqCyberStyle.AccentIce, "V-RESQ MK-VI | PILOT | default-local | AUTO:OFF");
        shell.topShellStatusText.fontStyle = FontStyles.Bold;
        shell.topShellStatusText.textWrappingMode = TextWrappingModes.NoWrap;
        shell.topShellStatusText.overflowMode = TextOverflowModes.Ellipsis;
        shell.provenanceBadgeText = CreateText(topBar.transform, "ProvenanceBadge", new Vector2(315f, 19f), new Vector2(280f, 26f), 14f, VResqCyberStyle.AccentAmber, "PROV: UNAVAILABLE");
        shell.provenanceBadgeText.fontStyle = FontStyles.Bold;
        shell.provenanceBadgeText.textWrappingMode = TextWrappingModes.NoWrap;

        // Global Red E-STOP button always reachable in every layout
        CreateButton(topBar.transform, "UnifiedGlobalEStop", "E-STOP", new Vector2(650f, 0f), new Vector2(144f, 52f), VResqCyberStyle.BtnCrimson, 17f);

        // 6 Layout Mode Switcher buttons + Workspace Reset button along bottom row of top bar
        var layouts = (OperationLayoutMode[])Enum.GetValues(typeof(OperationLayoutMode));
        for (int i = 0; i < layouts.Length; i++)
        {
            var lm = layouts[i];
            float lx = -635f + i * 130f;
            CreateButton(topBar.transform, "Layout_" + lm, OperationLayoutManager.LayoutLabel(lm),
                new Vector2(lx, -18f), new Vector2(122f, 28f), VResqCyberStyle.BtnBase, 12.5f);
        }
        CreateButton(topBar.transform, "Layout_Reset", "RESET", new Vector2(180f, -18f), new Vector2(82f, 28f), solidGraphite, 12f);
        CreateButton(topBar.transform, "Drawer_Expand", "EXPAND", new Vector2(272f, -18f), new Vector2(88f, 28f), solidGraphite, 12f);
        CreateButton(topBar.transform, "Cam_Fullscreen", "FULL CAM", new Vector2(372f, -18f), new Vector2(96f, 28f), VResqCyberStyle.BtnCyan, 12f);

        // 2. Opaque 13-Tab Operation Navigation Strip right below top bar
        var tabBar = CreatePanel(canvasObj.transform, "UnifiedTabBar", new Vector2(0f, 324f), new Vector2(1480f, 42f), solidGraphite);
        var tabs = (UnifiedOperationTab[])Enum.GetValues(typeof(UnifiedOperationTab));
        for (int i = 0; i < tabs.Length; i++)
        {
            var tb = tabs[i];
            float tx = -675f + i * 112f;
            Color tabBg = tb == UnifiedOperationTab.Live ? VResqCyberStyle.BtnCyan : VResqCyberStyle.BtnBase;
            CreateButton(tabBar.transform, "Tab_" + tb, UnifiedOperationShellController.TabLabel(tb),
                new Vector2(tx, 0f), new Vector2(106f, 32f), tabBg, 13f);
        }

        // 3. Opaque Centered Expandable Unified Drawer Panel (V3.1: alpha=1.0, 980px wide so left/right HUD wings stay readable)
        drawerPanel = CreatePanel(canvasObj.transform, "UnifiedDrawerPanel", new Vector2(0f, 115f), new Vector2(980f, 320f), solidNavy);
        var borderOutline = drawerPanel.AddComponent<Outline>();
        borderOutline.effectColor = CommandCenterTheme.AccentCyan;
        borderOutline.effectDistance = new Vector2(2f, -2f);
        shell.activeTabTitleText = CreateText(drawerPanel.transform, "DrawerTitle", new Vector2(0f, 134f), new Vector2(930f, 32f), 20f, CommandCenterTheme.AccentCyan, "LIVE");
        shell.drawerBodyText = CreateText(drawerPanel.transform, "DrawerBody", new Vector2(0f, -18f), new Vector2(930f, 260f), 14f, CommandCenterTheme.TextPrimary, "Unified Operation V3.1 Ready.");
        shell.drawerBodyText.alignment = TextAlignmentOptions.TopLeft;
        shell.drawerBodyText.overflowMode = TextOverflowModes.Truncate;
        drawerPanel.SetActive(false);

        return canvasObj;
    }

    public static void EnsureMapButton(Transform topBar)
    {
        if (topBar != null && topBar.Find("Tactical_Map") == null)
            CreateButton(topBar, "Tactical_Map", "MAP", new Vector2(470f, -18f), new Vector2(86f, 28f), CommandCenterTheme.BorderSlate, 11f);
    }

    private static GameObject CreatePanel(Transform parent, string name, Vector2 pos, Vector2 size, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.AddComponent<Image>();
        VResqCyberStyle.ApplyPanel(img, color);
        return go;
    }

    private static TMP_Text CreateText(Transform parent, string name, Vector2 pos, Vector2 size, float fontSize, Color color, string text)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        return tmp;
    }

    private static Button CreateButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, Color bgColor, float fontSize)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.AddComponent<Image>();
        VResqCyberStyle.ApplyButton(img, bgColor);
        var btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        var txt = CreateText(go.transform, "Label", Vector2.zero, size - new Vector2(8f, 4f), fontSize, VResqCyberStyle.TextPrimary, label);
        txt.alignment = TextAlignmentOptions.Center;
        txt.fontStyle = FontStyles.Bold;
        txt.raycastTarget = false;
        return btn;
    }

    private static void ApplyTableMaterial(GameObject go, Color c)
    {
        var r = go.GetComponent<Renderer>();
        if (r == null) return;
        var sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (sh == null) return;
        var m = new Material(sh);
        m.color = c;
        r.sharedMaterial = m;
    }
}
