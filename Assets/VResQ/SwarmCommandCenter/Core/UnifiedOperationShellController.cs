using System;
using System.Text;
using TMPro;
using UnityEngine;
using VResQ.Core;
using VResQ.SwarmCommandCenter.Fleet;
using VResQ.SwarmCommandCenter.Networking;
using VResQ.Video;

namespace VResQ.SwarmCommandCenter
{
    /// <summary>
    /// Phase O3: 13 Unified Operation Navigation Tabs mounted inside SampleScene.unity.
    /// </summary>
    public enum UnifiedOperationTab
    {
        Live = 0,
        Telemetry = 1,
        Protocol = 2,
        Swarm = 3,
        Mission = 4,
        Network = 5,
        Fleet = 6,
        Vision = 7,
        System = 8,
        Controls = 9,
        Settings = 10,
        Simulation = 11,
        ReplayAndBenchmark = 12
    }

    /// <summary>
    /// Phases O1-O17: Unified Operation V3 Shell Controller embedded inside SampleScene.unity.
    /// Bridges the original RescueRobotVRHUD / VResqClient / VResqCameraReceiver with ALL V2
    /// Swarm, Mission, Network, Multi-Fleet, Digital Twin, Active Vision, Engineering, Simulation,
    /// and Replay subsystems in ONE unified workspace without duplicating rigs or clients.
    /// </summary>
    public class UnifiedOperationShellController : MonoBehaviour
    {
        public static UnifiedOperationShellController Instance { get; private set; }

        [Header("Original SampleScene Operation Components (Reused — Never Duplicated)")]
        public VResqClient legacyTeleopClient;
        public VResqCameraReceiver legacyCameraReceiver;
        public VResqAutoDiscovery legacyAutoDiscovery;
        public RescueRobotVRHUD legacyVrHud;

        [Header("Embedded V2/V3 Unified Subsystems")]
        public OperationLayoutManager layoutManager;
        public UnifiedOperationInputContext inputContext;
        public OperatorModeManager modeManager;
        public FleetStateStore fleetStore;
        public VResqSwarmApiClient apiClient;
        public SafetyAuthorityGuard safetyGuard;
        public NetworkInterfaceManager interfaceManager;
        public DynamicRobotDiscoveryService discoveryService;
        public VResqConnectionManager connectionManager;
        public MultiFleetRegistry fleetRegistry;
        public RemoteAccessGatewayManager remoteGateway;
        public RobotProfileManager robotProfiles;
        public NetworkConfigAndDiagnostics configDiagnostics;
        public FirstRunSetupWizardController setupWizard;
        public MissionPlannerController missionPlanner;
        public ActiveVisionPanelController activeVision;
        public MultiRobotCameraWallController cameraWall;
        public TacticalTableDigitalTwin digitalTwin;
        public SwarmTopologyController topologyController;
        public ExplainableDecisionController explainableDecisions;
        public HardwareEngineeringPanelController engineeringPanel;
        public OperationalTimelineController operationalTimeline;
        public SimulationLabController simulationLab;
        public BenchmarkReplayController benchmarkReplay;

        [Header("Unified Shell UI Targets (In-Scene SampleScene Overlay)")]
        public TMP_Text topShellStatusText;
        public TMP_Text provenanceBadgeText;
        public TMP_Text activeTabTitleText;
        public TMP_Text drawerBodyText;

        [Header("Runtime State")]
        [SerializeField] private UnifiedOperationTab activeTab = UnifiedOperationTab.Live;
        [SerializeField] private bool showSetupWizardOnFirstRun = false;

        public UnifiedOperationTab ActiveTab => activeTab;
        public UnifiedOperationTab TabBeforeSwarm { get; private set; } = UnifiedOperationTab.Live;
        public int TabSwitchCount { get; private set; }

        private readonly StringBuilder _sb = new StringBuilder(1536);
        private float nextWorkspaceRefresh;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void Start()
        {
            BindLegacyReferencesIfMissing();
            DockToOperationsHud();
            var nav = layoutManager?.unifiedCanvasRoot?.Find("UnifiedTabBar");
            var top = layoutManager?.unifiedCanvasRoot?.Find("UnifiedTopBar");
            if (top != null)
            {
                Bind(top, "UnifiedGlobalEStop", () => safetyGuard?.RequestGlobalEmergencyStop());
                foreach (OperationLayoutMode layout in Enum.GetValues(typeof(OperationLayoutMode)))
                    Bind(top, "Layout_" + layout, () => SelectLayout(layout));
                Bind(top, "Layout_Reset", () => { layoutManager.ResetToDefaultLayout(); RenderActiveTab(); });
                Bind(top, "Drawer_Expand", () => { layoutManager.SetDrawerExpanded(!layoutManager.DrawerExpanded); RenderActiveTab(); });
                Bind(top, "Cam_Fullscreen", () =>
                {
                    bool expand = !layoutManager.FullscreenCamera;
                    SelectTab(UnifiedOperationTab.Live);
                    layoutManager.SetFullscreenCamera(expand);
                });
                Bind(top, "Tactical_Map", ToggleTacticalMap);
            }
            if (nav != null)
            {
                var canvas = layoutManager.unifiedCanvasRoot.GetComponent<Canvas>();
                if (canvas != null) canvas.worldCamera = Camera.main;
                var xrRaycaster = layoutManager.unifiedCanvasRoot.GetComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>()
                    ?? layoutManager.unifiedCanvasRoot.gameObject.AddComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>();
                xrRaycaster.ignoreReversedGraphics = false;
                foreach (UnifiedOperationTab tab in Enum.GetValues(typeof(UnifiedOperationTab)))
                {
                    var button = nav.Find("Tab_" + tab)?.GetComponent<UnityEngine.UI.Button>();
                    if (button != null) button.onClick.AddListener(() => SelectTab(tab));
                }
            }
            // Load saved non-secret config; show Setup Wizard banner if no saved profile exists
            if (configDiagnostics != null)
            {
                bool hasConfig = configDiagnostics.LoadConfig();
                showSetupWizardOnFirstRun = !hasConfig || configDiagnostics.Config.savedProfiles.Count == 0;
                if (showSetupWizardOnFirstRun && setupWizard != null)
                    setupWizard.BeginWizard();
            }
            // Start safely in PILOT_LAYOUT (original VR teleoperation remains primary view)
            layoutManager?.SetLayout(OperationLayoutMode.PILOT_LAYOUT);
            RenderActiveTab();
        }

        private static void Bind(Transform root, string name, UnityEngine.Events.UnityAction callback)
        {
            var button = root.Find(name)?.GetComponent<UnityEngine.UI.Button>();
            if (button != null) button.onClick.AddListener(callback);
        }

        private void Update()
        {
            if (Time.unscaledTime < nextWorkspaceRefresh) return;
            nextWorkspaceRefresh = Time.unscaledTime + .5f;
            RenderActiveTab();
        }

        public void ToggleTacticalMap()
        {
            var operations = legacyVrHud != null ? legacyVrHud.GetComponent<VResqOperationsPanel>() : null;
            if (operations == null) return;
            if (operations.ActiveTab == "Table") SelectTab(activeTab);
            else
            {
                inputContext?.SetContext(OperationInputContext.UiNavigation);
                operations.Show("Table");
            }
        }

        public void DockToOperationsHud()
        {
            var workspace = layoutManager?.unifiedCanvasRoot;
            if (workspace == null || legacyVrHud == null) return;
            if (workspace.parent != legacyVrHud.transform)
                workspace.SetParent(legacyVrHud.transform, false);
            // Dock cleanly above HMI_Hand_Ribbon (+521..+551): UnifiedTabBar sits at +563..+605, UnifiedTopBar at +610..+686 (ZERO overlap)
            workspace.localPosition = new Vector3(0f, 260f, -10f);
            workspace.localRotation = Quaternion.identity;
            layoutManager.SetWorkspaceBaseScale(Vector3.one);
            var opsPanel = legacyVrHud.GetComponent<VResqOperationsPanel>();
            if (opsPanel?.commandRig != null)
            {
                legacyVrHud.transform.Find("Operations_Navigation")?.gameObject.SetActive(false);
                var embeddedUi = opsPanel.commandRig.GetComponentInChildren<SwarmCommandCenterUI>(true);
                if (embeddedUi != null)
                {
                    if (modeManager != null) embeddedUi.modeManager = modeManager;
                    if (fleetStore != null) embeddedUi.fleetStore = fleetStore;
                    if (apiClient != null) embeddedUi.apiClient = apiClient;
                    if (safetyGuard != null) embeddedUi.safetyGuard = safetyGuard;
                    if (connectionManager != null) embeddedUi.connectionManager = connectionManager;
                    if (fleetRegistry != null) embeddedUi.fleetRegistry = fleetRegistry;
                    if (missionPlanner != null) embeddedUi.missionPlanner = missionPlanner;
                    if (activeVision != null) embeddedUi.activeVision = activeVision;
                    if (cameraWall != null) embeddedUi.cameraWall = cameraWall;
                    if (digitalTwin != null) embeddedUi.digitalTwin = digitalTwin;
                    if (topologyController != null) embeddedUi.topologyController = topologyController;
                    if (explainableDecisions != null) embeddedUi.explainableDecisions = explainableDecisions;
                    if (simulationLab != null) embeddedUi.simulationLab = simulationLab;
                    if (benchmarkReplay != null) embeddedUi.benchmarkReplay = benchmarkReplay;
                }
            }
        }

        public void BindLegacyReferencesIfMissing()
        {
            if (legacyTeleopClient == null) legacyTeleopClient = FindFirstObjectByType<VResqClient>();
            if (legacyCameraReceiver == null) legacyCameraReceiver = FindFirstObjectByType<VResqCameraReceiver>();
            if (legacyAutoDiscovery == null) legacyAutoDiscovery = FindFirstObjectByType<VResqAutoDiscovery>();
            if (legacyVrHud == null) legacyVrHud = FindFirstObjectByType<RescueRobotVRHUD>();

            if (connectionManager != null)
            {
                connectionManager.legacyTeleopClient = legacyTeleopClient;
                connectionManager.legacyCameraReceiver = legacyCameraReceiver;
            }
            if (discoveryService != null && legacyAutoDiscovery != null)
                discoveryService.legacyDiscovery = legacyAutoDiscovery;
        }

        /// <summary>
        /// Switches between the 13 Unified Operation tabs inside SampleScene.
        /// NEVER triggers physical robot movement or acquires drive authority.
        /// </summary>
        public void SelectTab(UnifiedOperationTab tab)
        {
            if (tab == UnifiedOperationTab.Swarm && activeTab != UnifiedOperationTab.Swarm) TabBeforeSwarm = activeTab;
            activeTab = tab;
            TabSwitchCount++;

            if (tab == UnifiedOperationTab.Live)
            {
                inputContext?.SetContext(OperationInputContext.Teleoperation);
                layoutManager?.SetLayout(OperationLayoutMode.PILOT_LAYOUT);
            }
            else if (tab == UnifiedOperationTab.Mission)
            {
                inputContext?.SetContext(OperationInputContext.MissionEditing);
                layoutManager?.SetLayout(OperationLayoutMode.COMMANDER_LAYOUT);
            }
            else if (tab == UnifiedOperationTab.Simulation)
            {
                inputContext?.SetContext(OperationInputContext.Simulation);
                layoutManager?.SetLayout(OperationLayoutMode.RESEARCH_LAYOUT);
            }
            else if (tab == UnifiedOperationTab.ReplayAndBenchmark)
            {
                inputContext?.SetContext(OperationInputContext.Replay);
                layoutManager?.SetLayout(OperationLayoutMode.RESEARCH_LAYOUT);
            }
            else if (tab == UnifiedOperationTab.System || tab == UnifiedOperationTab.Protocol)
            {
                inputContext?.SetContext(OperationInputContext.UiNavigation);
                layoutManager?.SetLayout(OperationLayoutMode.ENGINEERING_LAYOUT);
            }
            else if (tab == UnifiedOperationTab.Vision)
            {
                inputContext?.SetContext(OperationInputContext.CameraControl);
                layoutManager?.SetLayout(OperationLayoutMode.MULTI_CAMERA_LAYOUT);
            }
            else
            {
                inputContext?.SetContext(OperationInputContext.UiNavigation);
                if (layoutManager != null && layoutManager.CurrentLayout == OperationLayoutMode.PILOT_LAYOUT)
                    layoutManager.SetLayout(OperationLayoutMode.HYBRID_LAYOUT);
            }

            var operations = legacyVrHud != null ? legacyVrHud.GetComponent<VResqOperationsPanel>() : null;
            if (operations != null && operations.commandRig != null)
            {
                bool sharedPage = tab == UnifiedOperationTab.Swarm || tab == UnifiedOperationTab.Live ||
                    tab == UnifiedOperationTab.Telemetry || tab == UnifiedOperationTab.Protocol ||
                    tab == UnifiedOperationTab.System || tab == UnifiedOperationTab.Controls;
                if (sharedPage)
                {
                    operations.Show(tab == UnifiedOperationTab.Swarm ? "Command" : tab.ToString());
                }
                else operations.Show("Workspace");
            }
            RenderActiveTab();
        }

        public void SelectLayout(OperationLayoutMode layout)
        {
            layoutManager?.SetLayout(layout);
            RenderActiveTab();
        }

        public string ComputeDataProvenanceTag()
        {
            if (modeManager != null && modeManager.CurrentMode == OperatorMode.SIMULATION_MODE) return "SIMULATED";
            if (modeManager != null && modeManager.CurrentMode == OperatorMode.REPLAY_MODE) return "REPLAY (READ-ONLY)";
            var n = fleetStore != null ? fleetStore.GetNode(fleetStore.PrimarySelectedUid) : null;
            if (n == null) return "UNAVAILABLE";
            if (n.linkStatus == NodeLinkStatus.Stale) return "STALE";
            if (n.domain == TelemetryDomain.PhysicalLive)
                return n.localizationVerified ? "LIVE (VERIFIED)" : "LIVE / NOT VERIFIED POSE";
            return "ESTIMATED";
        }

        public void RenderActiveTab()
        {
            string fleetTag = fleetRegistry != null ? fleetRegistry.ActiveFleetId : "default-local";
            string connTag = connectionManager != null ? (connectionManager.CurrentMode + ":" + connectionManager.CurrentState) : "LOCAL";
            string layoutTag = layoutManager != null ? OperationLayoutManager.LayoutLabel(layoutManager.CurrentLayout) : "PILOT";
            string provTag = ComputeDataProvenanceTag();

            if (topShellStatusText != null)
            {
                topShellStatusText.text = string.Format(
                    "V-RESQ MK-VI | {0} | {1} | {2} | AUTO:OFF",
                    layoutTag, fleetTag, connTag);
            }
            var tabStrip = layoutManager?.unifiedCanvasRoot?.Find("UnifiedTabBar");
            if (tabStrip != null)
            {
                foreach (UnifiedOperationTab t in Enum.GetValues(typeof(UnifiedOperationTab)))
                {
                    var img = tabStrip.Find("Tab_" + t)?.GetComponent<UnityEngine.UI.Image>();
                    if (img != null)
                        img.color = (t == activeTab) ? VResQ.HMI.VResqCyberStyle.BtnCyan : VResQ.HMI.VResqCyberStyle.BtnBase;
                }
            }
            if (provenanceBadgeText != null)
                provenanceBadgeText.text = "PROV: " + provTag;
            if (activeTabTitleText != null)
                activeTabTitleText.text = TabLabel(activeTab).ToUpperInvariant();

            if (drawerBodyText == null) return;
            _sb.Clear();

            switch (activeTab)
            {
                case UnifiedOperationTab.Live:
                    _sb.AppendLine("=== LIVE TELEOPERATION (ORIGINAL COCKPIT ACTIVE) ===");
                    _sb.AppendFormat("Legacy VResqClient Endpoint: {0}:{1} | Connected: {2}\n",
                        legacyTeleopClient != null ? legacyTeleopClient.robotIp : "(none)",
                        legacyTeleopClient != null ? legacyTeleopClient.port : 8000,
                        legacyTeleopClient != null && legacyTeleopClient.IsConnected);
                    _sb.AppendFormat("Input Context: {0} | Drive Permitted: {1}\n",
                        inputContext != null ? inputContext.ActiveContext.ToString() : "UNKNOWN",
                        inputContext != null && inputContext.DriveInputPermitted);
                    break;
                case UnifiedOperationTab.Telemetry:
                    _sb.AppendLine("=== TELEMETRY & PROVENANCE (UNAVAILABLE VALUES NEVER FABRICATED) ===");
                    _sb.AppendLine("Data Provenance: " + provTag);
                    if (fleetStore != null && fleetStore.NodeCount > 0)
                    {
                        foreach (var n in fleetStore.GetAllNodesSorted())
                            _sb.AppendFormat(" - {0} ({1}) | ESP32={2} | Cam={3} | Pose={4} | Batt={5}\n",
                                n.nodeName, n.nodeUid, n.esp32Online ? "ONLINE" : "OFFLINE",
                                n.cameraReady ? "READY" : "UNAVAILABLE", n.poseProvenance,
                                n.hasBattery ? n.batteryV.ToString("F2") + "V" : "UNAVAILABLE");
                    }
                    else _sb.AppendLine("No live node telemetry received yet (connect via Network tab).");
                    break;
                case UnifiedOperationTab.Protocol:
                case UnifiedOperationTab.System:
                    if (engineeringPanel != null) _sb.Append(engineeringPanel.BuildEngineeringSummary());
                    break;
                case UnifiedOperationTab.Swarm:
                    _sb.AppendLine("=== EMBEDDED SWARM OPERATIONS (BACKEND AUTHORITATIVE) ===");
                    if (fleetStore != null)
                        _sb.AppendFormat("FSM: {0} (E{1}) | Strategy: {2} | Formation: {3} | Tasks: {4}/{5}\n",
                            fleetStore.MissionFsmState, fleetStore.MissionEpoch, fleetStore.ActiveAllocationAlgorithm,
                            fleetStore.ActiveFormation, fleetStore.TasksCompleted, fleetStore.TasksTotal);
                    if (digitalTwin != null) _sb.AppendLine(digitalTwin.BuildSelectedRobotInspectionSummary());
                    if (explainableDecisions != null) { _sb.AppendLine(); _sb.Append(explainableDecisions.BuildExplainableSummary()); }
                    if (operationalTimeline != null) { _sb.AppendLine(); _sb.Append(operationalTimeline.BuildTimelineSummary(4)); }
                    break;
                case UnifiedOperationTab.Mission:
                    _sb.AppendLine("=== EMBEDDED MISSION PLANNER (PREVIEW ONLY — NEVER MOVES ON CLICK) ===");
                    if (missionPlanner != null)
                    {
                        _sb.AppendFormat("Draft Tasks: {0} | Regions: {1} | No-Go: {2} | Sim Obstacles: {3} | Undo: {4} | Redo: {5}\n",
                            missionPlanner.DraftTasks.Count, missionPlanner.ExplorationRegions.Count,
                            missionPlanner.NoGoZones.Count, missionPlanner.SimObstacles.Count,
                            missionPlanner.CanUndo, missionPlanner.CanRedo);
                        _sb.AppendLine(missionPlanner.LastValidationMessage);
                    }
                    break;
                case UnifiedOperationTab.Network:
                    if (topologyController != null) _sb.Append(topologyController.BuildTopologySummary(Time.realtimeSinceStartupAsDouble));
                    if (setupWizard != null) { _sb.AppendLine(); _sb.Append(setupWizard.BuildWizardSummary()); }
                    break;
                case UnifiedOperationTab.Fleet:
                    _sb.AppendLine("=== EMBEDDED MULTI-FLEET & ROBOT MANAGER (CLIENT-SIDE REGISTRY) ===");
                    if (fleetRegistry != null)
                    {
                        _sb.AppendFormat("Active Fleet: {0} | Registered Fleets: {1}\n", fleetRegistry.ActiveFleetId, fleetRegistry.Fleets.Count);
                        foreach (var kv in fleetRegistry.Fleets)
                            _sb.AppendFormat(" - {0} ({1}): {2} member(s), RemoteVPN={3}\n",
                                kv.Value.fleetId, kv.Value.displayName, kv.Value.memberNodeUids.Count, kv.Value.isRemoteVpn);
                    }
                    break;
                case UnifiedOperationTab.Vision:
                    if (cameraWall != null) _sb.Append(cameraWall.BuildCameraWallSummary(Time.realtimeSinceStartupAsDouble));
                    break;
                case UnifiedOperationTab.Controls:
                    _sb.AppendLine("=== UNIFIED CONTROLS & AUTHORITY ===");
                    _sb.AppendLine("Existing VR hands, keyboard, joystick, speed presets, and Global E-Stop remain active.");
                    _sb.AppendLine("Opening any UI panel suppresses manual drive input automatically.");
                    break;
                case UnifiedOperationTab.Settings:
                    if (configDiagnostics != null) _sb.Append(configDiagnostics.ExportRedactedDiagnosticsJson());
                    break;
                case UnifiedOperationTab.Simulation:
                    if (simulationLab != null)
                    {
                        _sb.AppendLine(simulationLab.SimulationBanner);
                        _sb.AppendFormat("Simulated Nodes: {0} | Seed: {1} | Layout: {2} | Strategy: {3}\n",
                            simulationLab.simulatedNodeCount, simulationLab.randomSeed, simulationLab.obstacleLayout, simulationLab.strategy);
                    }
                    break;
                case UnifiedOperationTab.ReplayAndBenchmark:
                    if (benchmarkReplay != null)
                        _sb.AppendFormat("Replay Domain: {0} | Frame: {1}/{2} | CSV Rows: {3} (Strictly Read-Only)\n",
                            benchmarkReplay.loadedDomain, benchmarkReplay.currentFrameIndex, benchmarkReplay.FrameCount, benchmarkReplay.LoadedBenchmarks.Count);
                    break;
            }
            drawerBodyText.text = _sb.ToString();
            var operations = legacyVrHud != null ? legacyVrHud.GetComponent<VResqOperationsPanel>() : null;
            operations?.RenderWorkspace(TabLabel(activeTab), drawerBodyText.text, provTag, layoutManager != null && layoutManager.DrawerExpanded);
        }

        public static string TabLabel(UnifiedOperationTab t)
        {
            switch (t)
            {
                case UnifiedOperationTab.Live: return "Live";
                case UnifiedOperationTab.Telemetry: return "Telemetry";
                case UnifiedOperationTab.Protocol: return "Protocol";
                case UnifiedOperationTab.Swarm: return "Swarm";
                case UnifiedOperationTab.Mission: return "Mission";
                case UnifiedOperationTab.Network: return "Network";
                case UnifiedOperationTab.Fleet: return "Fleet";
                case UnifiedOperationTab.Vision: return "Vision";
                case UnifiedOperationTab.System: return "System";
                case UnifiedOperationTab.Controls: return "Controls";
                case UnifiedOperationTab.Settings: return "Settings";
                case UnifiedOperationTab.Simulation: return "Simulation";
                case UnifiedOperationTab.ReplayAndBenchmark: return "Replay & Bench";
                default: return t.ToString();
            }
        }
    }
}
