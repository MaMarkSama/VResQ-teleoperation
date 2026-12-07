using System;
using System.Text;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VResQ.SwarmCommandCenter.Fleet;
using VResQ.SwarmCommandCenter.Networking;

namespace VResQ.SwarmCommandCenter
{
    /// <summary>
    /// Phases U2, U4, U8: Modular 12-section Swarm Command Center UI controller.
    /// - Exposes ONLY backend-verified allocation strategies (balanced_spatial, hungarian, greedy,
    ///   travel_cost, load_aware, space_time) separated from formations (scatter, line, wedge, relay_chain, hold).
    /// - Renders Environmental Intelligence strictly gated by hardware capability flags with
    ///   non-certified gas/O2 disclaimers.
    /// - Throttles UI text rebuilds cleanly (no per-frame GC spikes).
    /// </summary>
    public class SwarmCommandCenterUI : MonoBehaviour
    {
        public static readonly string[] VerifiedAllocationStrategies =
        {
            "balanced_spatial", "hungarian", "greedy", "travel_cost", "load_aware", "space_time"
        };

        public static readonly string[] VerifiedFormations =
        {
            "relay_chain", "wedge", "line", "scatter", "hold"
        };

        [Header("Core Dependencies")]
        public OperatorModeManager modeManager;
        public FleetStateStore fleetStore;
        public VResqSwarmApiClient apiClient;
        public SafetyAuthorityGuard safetyGuard;
        public MissionPlannerController missionPlanner;
        public ActiveVisionPanelController activeVision;
        public MultiRobotCameraWallController cameraWall;
        public TacticalTableDigitalTwin digitalTwin;
        public SwarmTopologyController topologyController;
        public ExplainableDecisionController explainableDecisions;
        public SimulationLabController simulationLab;
        public BenchmarkReplayController benchmarkReplay;
        public NetworkInterfaceManager interfaceManager;
        public DynamicRobotDiscoveryService discoveryService;
        public VResqConnectionManager connectionManager;
        public MultiFleetRegistry fleetRegistry;
        public RemoteAccessGatewayManager remoteGateway;
        public RobotProfileManager robotProfiles;
        public NetworkConfigAndDiagnostics configDiagnostics;
        public FirstRunSetupWizardController setupWizard;

        public enum NodeFilterMode
        {
            All = 0,
            DiscoveredUntrusted = 1,
            TrustedPaired = 2,
            MissionEligible = 3,
            RelaysOnly = 4,
            MaintenanceOrQuarantined = 5
        }

        [Header("Swarm Management UI Search & Filters (Task 7)")]
        public string searchQuery = "";
        public string groupFilter = "";
        public NodeFilterMode activeNodeFilter = NodeFilterMode.All;
        public string LastActionableError { get; private set; } = "";

        public void SetSearchQuery(string query) { searchQuery = (query ?? "").Trim(); MarkDirty(); }
        public void SetGroupFilter(string group) { groupFilter = (group ?? "").Trim(); MarkDirty(); }
        public void SetNodeFilter(NodeFilterMode filter) { activeNodeFilter = filter; MarkDirty(); }

        public bool EditRobotProfileDimensions(string nodeUid, float lengthCm, float widthCm, float safetyMarginCm, out string status)
        {
            if (robotProfiles == null || string.IsNullOrWhiteSpace(nodeUid))
            {
                status = "Cannot edit profile: RobotProfileManager or node_uid missing.";
                LastActionableError = status;
                return false;
            }
            if (lengthCm < 10f || lengthCm > 200f || widthCm < 10f || widthCm > 200f || safetyMarginCm < 0f || safetyMarginCm > 100f)
            {
                status = "Invalid chassis dimensions (expected 10..200 cm, safety margin 0..100 cm).";
                LastActionableError = status;
                return false;
            }
            var rec = robotProfiles.GetOrCreate(nodeUid);
            rec.lengthCm = lengthCm;
            rec.widthCm = widthCm;
            rec.safetyMarginCm = safetyMarginCm;
            rec.verifiedHardwareReady = false; // Dimension change requires safety re-validation
            LastActionableError = "";
            status = "Updated profile " + nodeUid + " (" + lengthCm + "x" + widthCm + " cm); hardware readiness reset for re-validation.";
            MarkDirty();
            return true;
        }

        [Header("UI Text Targets (Wired by SwarmCommandCenterEditor)")]
        public TMP_Text headerStatusText;
        public TMP_Text safetyBannerText;
        public TMP_Text activeSectionTitleText;
        public TMP_Text mainContentText;
        public TMP_Text ackStatusText;

        [Header("Runtime State")]
        [SerializeField] private CommandCenterSection activeSection = CommandCenterSection.CommandCenter;
        [SerializeField] private string selectedStrategy = "balanced_spatial";
        [SerializeField] private string selectedFormation = "relay_chain";
        [Range(1f, 10f)] public float uiRefreshHz = 4f;

        public CommandCenterSection ActiveSection => activeSection;
        public string SelectedStrategy => selectedStrategy;
        public string SelectedFormation => selectedFormation;

        private bool _dirty = true;
        private float _lastRenderTime;
        private string requestBlock = "";
        private readonly StringBuilder _sb = new StringBuilder(1024);

        private void OnEnable()
        {
            if (modeManager == null) modeManager = OperatorModeManager.Instance;
            if (fleetStore == null) fleetStore = FleetStateStore.Instance;
            if (apiClient == null) apiClient = VResqSwarmApiClient.Instance;
            if (safetyGuard == null) safetyGuard = SafetyAuthorityGuard.Instance;

            if (fleetStore != null) fleetStore.OnFleetChanged += MarkDirty;
            if (modeManager != null) modeManager.OnModeChanged += HandleModeChanged;
            if (apiClient != null) apiClient.OnCommandAckUpdated += HandleAckUpdated;
            if (safetyGuard != null) safetyGuard.OnSafetyBannerChanged += HandleBannerChanged;
            MarkDirty();
        }

        private void Start()
        {
            var operations = GetComponentInParent<VResQ.Core.VResqOperationsPanel>();
            if (operations != null && operations.commandFrame != null)
            {
                var bar = operations.commandFrame.GetComponent<RectTransform>();
                AddWorkspaceButton(bar, "Live", 56, 126, operations.OpenLiveFromCommand);
                AddWorkspaceButton(bar, "Nodes", 205, 140, operations.OpenNodesFromCommand);
            }
            foreach (OperatorMode mode in Enum.GetValues(typeof(OperatorMode)))
                BindButton("Mode_" + mode, () => modeManager?.SetMode(mode));
            foreach (CommandCenterSection section in Enum.GetValues(typeof(CommandCenterSection)))
                BindButton("Nav_" + section, () => SelectSection(section));
            BindButton("GlobalEStopButton", TriggerEmergencyStop);
            BindButton("AllocateTasks", RequestAllocateTasks);
            BindButton("PauseMission", () => RequestMissionFsm("pause"));
        }

        public static TMP_Text AddWorkspaceLabel(RectTransform parent, string text, float x, float width)
        {
            var go = new GameObject(text, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = new Vector2(x, 0);
            rect.sizeDelta = new Vector2(width, 46);
            var label = go.GetComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = 20;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            return label;
        }

        public static UnityEngine.UI.Button AddWorkspaceButton(RectTransform parent, string text, float x, float width,
            UnityEngine.Events.UnityAction action)
        {
            var go = new GameObject(text, typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = new Vector2(x, 0);
            rect.sizeDelta = new Vector2(width, 48);
            var image = go.GetComponent<UnityEngine.UI.Image>();
            image.color = CommandCenterTheme.BorderSlate;
            var button = go.GetComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(action);
            AddWorkspaceLabel(rect, text, 0, width - 14);
            return button;
        }

        private void BindButton(string name, UnityEngine.Events.UnityAction action)
        {
            var button = transform.Find(name)?.GetComponent<UnityEngine.UI.Button>();
            if (button != null) button.onClick.AddListener(action);
        }

        private void OnDisable()
        {
            if (fleetStore != null) fleetStore.OnFleetChanged -= MarkDirty;
            if (modeManager != null) modeManager.OnModeChanged -= HandleModeChanged;
            if (apiClient != null) apiClient.OnCommandAckUpdated -= HandleAckUpdated;
            if (safetyGuard != null) safetyGuard.OnSafetyBannerChanged -= HandleBannerChanged;
        }

        private void Update()
        {
            if ((_dirty || apiClient != null) && Time.realtimeSinceStartup - _lastRenderTime >= (1f / Mathf.Max(1f, uiRefreshHz)))
            {
                _dirty = false;
                _lastRenderTime = Time.realtimeSinceStartup;
                RenderCurrentSection();
            }
        }

        public void SelectSection(CommandCenterSection section)
        {
            activeSection = section;
            var scroll = mainContentText != null ? mainContentText.GetComponentInParent<UnityEngine.UI.ScrollRect>() : null;
            if (scroll != null) scroll.verticalNormalizedPosition = 1;
            // Opening an information panel NEVER acquires drive authority
            MarkDirty();
        }

        public void SetStrategy(string strategy)
        {
            foreach (var s in VerifiedAllocationStrategies)
            {
                if (string.Equals(s, strategy, StringComparison.OrdinalIgnoreCase))
                {
                    selectedStrategy = s;
                    MarkDirty();
                    return;
                }
            }
        }

        public void SetFormation(string formation)
        {
            foreach (var f in VerifiedFormations)
            {
                if (string.Equals(f, formation, StringComparison.OrdinalIgnoreCase))
                {
                    selectedFormation = f;
                    MarkDirty();
                    return;
                }
            }
        }

        public void RequestApplyFormation()
        {
            if (apiClient == null) return;
            apiClient.SendAuthenticatedPost("/api/swarm/mission", new JObject
            {
                ["action"] = "set_formation",
                ["formation"] = selectedFormation
            });
        }

        public void RequestAllocateTasks()
        {
            if (GetRequestBlock() != "") return;
            apiClient.SendAuthenticatedPost("/api/swarm/level5/allocate", new JObject
            {
                ["algorithm"] = selectedStrategy
            });
        }

        public void RequestMissionFsm(string action)
        {
            if (GetRequestBlock() != "") return;
            apiClient.SendAuthenticatedPost("/api/swarm/level5/fsm", new JObject
            {
                ["action"] = action
            });
        }

        private string GetRequestBlock()
        {
            if (modeManager != null && !modeManager.AllowsPhysicalTransport) return "Simulation / Replay: physical commands blocked";
            if (apiClient == null || string.IsNullOrWhiteSpace(apiClient.coordinatorHost)) return "No coordinator selected";
            if (!apiClient.HasRecentLevel5Status) return "Waiting for live Level 5 status";
            return "";
        }

        public void TriggerEmergencyStop()
        {
            safetyGuard?.RequestGlobalEmergencyStop();
        }

        private void HandleModeChanged(OperatorMode prev, OperatorMode next) => MarkDirty();
        private void HandleBannerChanged(string msg) => MarkDirty();
        private void HandleAckUpdated(CommandAckRecord ack) => MarkDirty();
        private void MarkDirty() => _dirty = true;

        public void RenderCurrentSection()
        {
            requestBlock = GetRequestBlock();
            foreach (string name in new[] { "AllocateTasks", "PauseMission" })
            {
                var button = transform.Find(name)?.GetComponent<UnityEngine.UI.Button>();
                if (button != null) button.interactable = requestBlock.Length == 0;
            }
            if (headerStatusText != null && modeManager != null)
            {
                int nCount = fleetStore != null ? fleetStore.NodeCount : 0;
                string fleetTag = fleetRegistry != null ? fleetRegistry.ActiveFleetId : "default-local";
                string connTag = connectionManager != null ? (connectionManager.CurrentMode + ":" + connectionManager.CurrentState) : "LOCAL";
                headerStatusText.text = string.Format(
                    "V-RESQ V2 | FLEET: {0} | {1} | {2} | NODES: {3} | FSM: {4} (E{5})",
                    fleetTag,
                    connTag,
                    OperatorModeManager.GetModeDisplayName(modeManager.CurrentMode),
                    nCount,
                    fleetStore != null ? fleetStore.MissionFsmState : "IDLE",
                    fleetStore != null ? fleetStore.MissionEpoch : 1
                );
            }

            if (safetyBannerText != null && safetyGuard != null)
                safetyBannerText.text = safetyGuard.LastSafetyBanner;

            if (activeSectionTitleText != null)
                activeSectionTitleText.text = CommandCenterTheme.SectionLabel(activeSection).ToUpperInvariant();

            if (ackStatusText != null && apiClient != null && apiClient.LastAck != null)
            {
                var a = apiClient.LastAck;
                ackStatusText.text = requestBlock.Length > 0 && a.state == CommandAckState.Idle
                    ? requestBlock
                    : string.Format("LAST CMD: {0} [{1}] ({2:F1} ms) {3}", a.endpoint, a.state, a.rttMs, a.detail);
            }

            if (mainContentText == null) return;
            _sb.Clear();

            switch (activeSection)
            {
                case CommandCenterSection.CommandCenter:
                    _sb.AppendLine("FLEET  " + (fleetStore?.NodeCount ?? 0) + " nodes");
                    _sb.AppendLine("MISSION  " + (fleetStore?.MissionFsmState ?? "UNAVAILABLE") +
                        "  |  " + (fleetStore?.TasksCompleted ?? 0) + "/" + (fleetStore?.TasksTotal ?? 0) + " tasks");
                    _sb.AppendLine("COORDINATOR  " + (apiClient?.IsCoordinatorReachable == true ? "ONLINE" : "OFFLINE") + "\n");
                    BuildFleetOverview(_sb);
                    if (explainableDecisions != null) { _sb.AppendLine(); _sb.Append(explainableDecisions.BuildExplainableSummary()); }
                    break;
                case CommandCenterSection.Teleoperation:
                    BuildTeleoperation(_sb);
                    break;
                case CommandCenterSection.FleetMonitor:
                    BuildFleetOverview(_sb);
                    if (topologyController != null) { _sb.AppendLine(); _sb.Append(topologyController.BuildTopologySummary(Time.realtimeSinceStartupAsDouble)); }
                    break;
                case CommandCenterSection.SwarmControl:
                    BuildSwarmControl(_sb);
                    if (explainableDecisions != null) { _sb.AppendLine(); _sb.Append(explainableDecisions.BuildExplainableSummary()); }
                    break;
                case CommandCenterSection.MissionPlanner:
                    BuildMissionPlanner(_sb);
                    break;
                case CommandCenterSection.ActiveVision:
                    BuildActiveVision(_sb);
                    break;
                case CommandCenterSection.DigitalTwin:
                    BuildDigitalTwin(_sb);
                    break;
                case CommandCenterSection.EnvironmentalIntelligence:
                    BuildEnvironmentalIntel(_sb);
                    break;
                case CommandCenterSection.SystemHealth:
                    BuildSystemHealth(_sb);
                    if (topologyController != null) { _sb.AppendLine(); _sb.Append(topologyController.BuildTopologySummary(Time.realtimeSinceStartupAsDouble)); }
                    break;
                case CommandCenterSection.SimulationLab:
                    BuildSimulationLab(_sb);
                    break;
                case CommandCenterSection.BenchmarkAndReplay:
                    BuildBenchmarkReplay(_sb);
                    break;
                case CommandCenterSection.Settings:
                    BuildSettings(_sb);
                    break;
                case CommandCenterSection.ConnectionManager:
                    BuildConnectionManager(_sb);
                    break;
                case CommandCenterSection.FleetManager:
                    BuildFleetManager(_sb);
                    break;
                case CommandCenterSection.RobotManager:
                    BuildRobotManager(_sb);
                    break;
                case CommandCenterSection.NetworkTopology:
                    if (topologyController != null) _sb.Append(topologyController.BuildTopologySummary(Time.realtimeSinceStartupAsDouble));
                    break;
                case CommandCenterSection.RemoteAccess:
                    BuildRemoteAccess(_sb);
                    break;
                case CommandCenterSection.TaskManagement:
                    BuildSwarmControl(_sb);
                    break;
                case CommandCenterSection.DecisionInspector:
                    if (explainableDecisions != null) _sb.Append(explainableDecisions.BuildExplainableSummary());
                    break;
                case CommandCenterSection.SafetyCenter:
                    BuildSafetyCenter(_sb);
                    break;
                case CommandCenterSection.Diagnostics:
                    if (configDiagnostics != null) _sb.Append(configDiagnostics.ExportRedactedDiagnosticsJson());
                    break;
            }
            mainContentText.text = _sb.ToString();
        }

        private void BuildConnectionManager(StringBuilder sb)
        {
            sb.AppendLine("=== DYNAMIC CONNECTION & INTERFACE MANAGER (NO HARDCODED IPS) ===");
            if (connectionManager != null)
            {
                sb.AppendFormat("Mode: {0} | State: {1} | Endpoint: {2} | LeaseValid: {3}\n",
                    connectionManager.CurrentMode, connectionManager.CurrentState,
                    string.IsNullOrEmpty(connectionManager.ActiveEndpointUrl) ? "(none)" : connectionManager.ActiveEndpointUrl,
                    connectionManager.ActiveControlLeaseValid);
            }
            if (interfaceManager != null)
            {
                sb.AppendFormat("OS Interfaces: {0} | AutoSelect: {1} | Active: {2}\n",
                    interfaceManager.Interfaces.Count, interfaceManager.autoSelectInterface,
                    interfaceManager.SelectedInterface?.name ?? "NONE");
            }
            if (discoveryService != null)
            {
                int untrusted = 0, paired = 0, revoked = 0;
                foreach (var d in discoveryService.Devices.Values)
                {
                    if (d.trustState == NodeTrustState.PairedVerified) paired++;
                    else if (d.trustState == NodeTrustState.Revoked || d.trustState == NodeTrustState.Quarantined) revoked++;
                    else untrusted++;
                }
                sb.AppendFormat("Discovery Separation -> Untrusted Discovered: {0} | Trusted/Paired: {1} | Revoked/Quarantined: {2}\n",
                    untrusted, paired, revoked);
            }
            if (setupWizard != null) { sb.AppendLine(); sb.Append(setupWizard.BuildWizardSummary()); }
        }

        private void BuildFleetManager(StringBuilder sb)
        {
            sb.AppendLine("=== MULTI-FLEET REGISTRY (CLIENT-SIDE REGISTRY; BACKEND ENFORCES cluster_id) ===");
            if (!string.IsNullOrEmpty(LastActionableError))
                sb.AppendLine("ACTIONABLE ERROR: " + LastActionableError);
            sb.AppendFormat("Filter: {0} | Search: '{1}' | Group: '{2}'\n", activeNodeFilter, searchQuery, groupFilter);
            if (fleetRegistry == null) { sb.AppendLine("MultiFleetRegistry not wired."); return; }
            sb.AppendFormat("Active Fleet: {0} | Registered Fleets: {1}\n", fleetRegistry.ActiveFleetId, fleetRegistry.Fleets.Count);
            foreach (var kv in fleetRegistry.Fleets)
            {
                var f = kv.Value;
                int eligible = 0;
                foreach (var uid in f.memberNodeUids)
                    if (fleetRegistry.IsNodeEligibleForNavigationTask(f.fleetId, uid, out _)) eligible++;
                sb.AppendFormat(" - [{0}] {1} | RemoteVPN={2} | Members={3} | MissionEligible={4} | Maint={5} | Quarantined={6}\n",
                    f.fleetId, f.displayName, f.isRemoteVpn, f.memberNodeUids.Count, eligible,
                    f.maintenanceNodeUids.Count, f.quarantinedNodeUids.Count);
            }
            if (discoveryService != null && discoveryService.DeviceCount > 0)
            {
                sb.AppendLine("--- Filtered Nodes ---");
                foreach (var d in discoveryService.Devices.Values)
                {
                    if (!MatchesNodeFilter(d)) continue;
                    bool elig = fleetRegistry.IsNodeEligibleForNavigationTask(fleetRegistry.ActiveFleetId, d.nodeUid, out string eligReason);
                    sb.AppendFormat("  * {0} ({1}) | Type={2} | Trust={3} | Eligible={4} ({5})\n",
                        d.displayName, d.nodeUid, d.nodeType, d.trustState, elig, eligReason);
                }
            }
        }

        public bool MatchesNodeFilter(DiscoveredDeviceRecord d)
        {
            if (d == null) return false;
            if (!string.IsNullOrEmpty(searchQuery))
            {
                bool hit = (d.nodeUid != null && d.nodeUid.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                           (d.displayName != null && d.displayName.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                           (d.nodeType != null && d.nodeType.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0);
                if (!hit) return false;
            }
            if (activeNodeFilter == NodeFilterMode.DiscoveredUntrusted) return d.trustState == NodeTrustState.UntrustedDiscovered;
            if (activeNodeFilter == NodeFilterMode.TrustedPaired) return d.trustState == NodeTrustState.PairedVerified;
            if (activeNodeFilter == NodeFilterMode.RelaysOnly) return string.Equals(d.nodeType, "RELAY", StringComparison.OrdinalIgnoreCase);
            if (activeNodeFilter == NodeFilterMode.MissionEligible)
                return fleetRegistry != null && fleetRegistry.IsNodeEligibleForNavigationTask(fleetRegistry.ActiveFleetId, d.nodeUid, out _);
            if (activeNodeFilter == NodeFilterMode.MaintenanceOrQuarantined)
                return d.trustState == NodeTrustState.Quarantined || d.trustState == NodeTrustState.Revoked ||
                       (fleetRegistry?.ActiveFleet != null && (fleetRegistry.ActiveFleet.maintenanceNodeUids.Contains(d.nodeUid) || fleetRegistry.ActiveFleet.quarantinedNodeUids.Contains(d.nodeUid)));
            return true;
        }

        private void BuildRobotManager(StringBuilder sb)
        {
            sb.AppendLine("=== ROBOT PROFILES & CAPABILITY READINESS ===");
            if (robotProfiles == null) { sb.AppendLine("RobotProfileManager not wired."); return; }
            sb.AppendFormat("Registered Robot Profiles: {0}\n", robotProfiles.Profiles.Count);
            foreach (var kv in robotProfiles.Profiles)
            {
                var p = kv.Value;
                sb.AppendFormat(" - {0} ({1}, {2}) | {3:F0}x{4:F0} cm | VerifiedHW={5} | FW=V{6}\n",
                    p.nodeUid, p.nodeType, p.profileName, p.lengthCm, p.widthCm, p.verifiedHardwareReady, p.firmwareProtocolVersion);
            }
        }

        private void BuildRemoteAccess(StringBuilder sb)
        {
            sb.AppendLine("=== SELF-HOSTED REMOTE ACCESS (WIREGUARD VPN + TLS) ===");
            if (remoteGateway == null) { sb.AppendLine("RemoteAccessGatewayManager not wired."); return; }
            sb.AppendFormat("Remote Kill-Switch: {0} | Remote Motion Approved: {1} | Local Supervision: {2} | Role: {3}\n",
                remoteGateway.remoteAccessEnabled ? "ENABLED" : "DISABLED",
                remoteGateway.remoteMotionApproved, remoteGateway.localSupervisionConfirmed, remoteGateway.currentRole);
            sb.AppendFormat("Gateway Host: {0} | RequireVPN: {1} | EnforceTLS: {2} | Audit Entries: {3}\n",
                string.IsNullOrEmpty(remoteGateway.gatewayConfig.dnsHostname) ? "(unconfigured)" : remoteGateway.gatewayConfig.dnsHostname,
                remoteGateway.gatewayConfig.requireWireGuardVpn,
                remoteGateway.gatewayConfig.enforceTlsCertificateValidation,
                remoteGateway.AuditLog.Count);
        }

        private void BuildSafetyCenter(StringBuilder sb)
        {
            sb.AppendLine("=== SAFETY & DISTRIBUTED AUTHORITY CENTER ===");
            sb.AppendLine("Banner: " + (safetyGuard != null ? safetyGuard.LastSafetyBanner : "UNWIRED"));
            sb.AppendLine("Policy: mission_enabled=false & physical_autonomy_enabled=false by default.");
            sb.AppendLine("Policy: Local ESP32 watchdog remains independent of Unity, VPN gateway, and Internet.");
            if (connectionManager != null)
                sb.AppendFormat("Control Lease Invalidations (on disconnect/endpoint switch): {0}\n", connectionManager.LeaseInvalidationCount);
        }

        private void BuildTeleoperation(StringBuilder sb)
        {
            sb.AppendLine("=== TELEOPERATION & MANUAL AUTHORITY ===");
            sb.AppendFormat("Operator Mode: {0} | Manual Drive Allowed: {1} | Menu Focus: {2}\n",
                modeManager != null ? modeManager.CurrentMode.ToString() : "UNKNOWN",
                modeManager != null && modeManager.AllowsManualDriveInput,
                modeManager != null && modeManager.MenuInteractionActive);
            var primary = fleetStore != null ? fleetStore.GetNode(fleetStore.PrimarySelectedUid) : null;
            if (primary == null)
            {
                sb.AppendLine("No mobile robot selected. Select an online mobile robot to monitor teleoperation.");
                return;
            }
            sb.AppendFormat("Selected Robot: {0} (uid={1}, id={2}) | Link={3} | ESP32={4} | E-Stop={5}\n",
                primary.nodeName, primary.nodeUid, primary.robotId, primary.linkStatus,
                primary.esp32Online ? "ONLINE" : "OFFLINE", primary.estopLatched ? "LATCHED" : "CLEAR");
            sb.AppendLine("Note: Opening menus automatically suppresses manual drive input.");
        }

        private void BuildMissionPlanner(StringBuilder sb)
        {
            sb.AppendLine("=== INTERACTIVE MISSION AUTHORING (PREVIEW ONLY — NEVER MOVES ROBOTS ON CLICK) ===");
            if (missionPlanner == null) { sb.AppendLine("MissionPlannerController not wired."); return; }
            sb.AppendFormat("Draft Tasks: {0} | Regions: {1} | No-Go Zones: {2} | Sim Obstacles: {3} | Undo: {4} | Redo: {5}\n",
                missionPlanner.DraftTasks.Count, missionPlanner.ExplorationRegions.Count,
                missionPlanner.NoGoZones.Count, missionPlanner.SimObstacles.Count,
                missionPlanner.CanUndo, missionPlanner.CanRedo);
            sb.AppendLine("Validation: " + missionPlanner.LastValidationMessage);
            foreach (var t in missionPlanner.DraftTasks)
            {
                sb.AppendFormat(" - {0} [{1}] ({2:F0},{3:F0}) cm | Pri={4:F1} | Robot={5} | {6}\n",
                    t.taskId, t.taskType, t.targetCm.x, t.targetCm.y, t.priority,
                    string.IsNullOrEmpty(t.assignedNodeUid) ? "AUTO" : t.assignedNodeUid,
                    t.reachable ? "REACHABLE" : "BLOCKED: " + t.reachabilityNote);
            }
        }

        private void BuildActiveVision(StringBuilder sb)
        {
            sb.AppendLine("=== ACTIVE VISION & MULTI-ROBOT CAMERA WALL ===");
            if (activeVision != null)
            {
                sb.AppendFormat("Mode: {0} | Camera Lease: {1} | Pan: {2:F1} deg | Tilt: {3:F1} deg | HeadTrack Stale: {4}\n",
                    activeVision.ActiveMode, activeVision.HasCameraLease ? "HELD" : "VIEW-ONLY",
                    activeVision.CommandedPanDeg, activeVision.CommandedTiltDeg,
                    activeVision.IsHeadTrackingStale(Time.realtimeSinceStartup));
            }
            if (cameraWall != null)
            {
                sb.AppendLine();
                sb.Append(cameraWall.BuildCameraWallSummary(Time.realtimeSinceStartupAsDouble));
            }
        }

        private void BuildDigitalTwin(StringBuilder sb)
        {
            sb.AppendLine("=== 3D TACTICAL TABLE DIGITAL TWIN ===");
            if (digitalTwin == null) { sb.AppendLine("TacticalTableDigitalTwin not wired."); return; }
            sb.AppendFormat("Geometry Profile: {0} ({1:F1}x{2:F1} cm, collision_r={3:F1} cm, safety_margin={4:F1} cm)\n",
                digitalTwin.geometry.profileName, digitalTwin.geometry.lengthCm, digitalTwin.geometry.widthCm,
                digitalTwin.geometry.collisionRadiusCm, digitalTwin.geometry.safetyMarginCm);
            sb.AppendFormat("Scale: {0:F2} m/100cm | Footprint Radius: {1:F3} m | Profile: {2} (maxTraj={3})\n",
                digitalTwin.metersPerBackendMeter, digitalTwin.GetSafetyFootprintRadiusMeters(),
                digitalTwin.performanceProfile, digitalTwin.MaxTrajectoryPoints);
            sb.AppendFormat("Active Markers: {0} | Pooled: {1} | Fault Exclusion Zones: {2} | Planned Paths: {3} | Reservations: {4}\n",
                digitalTwin.ActiveMarkerCount, digitalTwin.PooledMarkerCount, digitalTwin.ExclusionZoneMarkerCount,
                digitalTwin.PlannedPaths.Count, digitalTwin.Reservations.Count);
            sb.AppendFormat("Overlays: Footprints={0} | CameraFOV={1} ({2:F0} deg) | ExpObstaclePaths={3} (separated from physical exec)\n",
                digitalTwin.showSafetyFootprints, digitalTwin.showCameraFov, digitalTwin.cameraFovDeg,
                digitalTwin.showExperimentalObstaclePaths);
        }

        private void BuildSimulationLab(StringBuilder sb)
        {
            sb.AppendLine("=== ISOLATED SIMULATION LAB (ZERO PHYSICAL TRANSPORT) ===");
            if (simulationLab == null) { sb.AppendLine("SimulationLabController not wired."); return; }
            sb.AppendLine(simulationLab.SimulationBanner);
            sb.AppendFormat("Nodes: {0} | Seed: {1} | Layout: {2} | Strategy: {3} | Elapsed: {4:F1}s\n",
                simulationLab.simulatedNodeCount, simulationLab.randomSeed, simulationLab.obstacleLayout,
                simulationLab.strategy, simulationLab.SimElapsedSeconds);
            sb.AppendFormat("Perturbations: PacketLoss={0:F1}% | LocNoise={1:F1} cm | MotorAsym={2:F1}%\n",
                simulationLab.packetLossPct, simulationLab.localizationNoiseCm, simulationLab.motorAsymmetryPct);
        }

        private void BuildBenchmarkReplay(StringBuilder sb)
        {
            sb.AppendLine("=== BENCHMARK & MISSION REPLAY (STRICTLY READ-ONLY) ===");
            if (benchmarkReplay == null) { sb.AppendLine("BenchmarkReplayController not wired."); return; }
            sb.AppendFormat("Domain: {0} | Frame: {1}/{2} | Playing: {3} ({4:F1}x) | CSV Rows: {5}\n",
                benchmarkReplay.loadedDomain, benchmarkReplay.currentFrameIndex, benchmarkReplay.FrameCount,
                benchmarkReplay.isPlaying, benchmarkReplay.playbackSpeed, benchmarkReplay.LoadedBenchmarks.Count);
            int show = Math.Min(5, benchmarkReplay.LoadedBenchmarks.Count);
            for (int i = 0; i < show; i++)
            {
                var b = benchmarkReplay.LoadedBenchmarks[i];
                sb.AppendFormat(" - [{0}] {1}: {2} | Cov={3:F1}% | Ov={4:F1}% | Coll={5}\n",
                    b.domain, b.scenario, BenchmarkReplayController.FormatCompletionSummary(b),
                    b.coveragePct, b.overlapPct, b.collisions);
            }
        }

        private void BuildSettings(StringBuilder sb)
        {
            sb.AppendLine("=== COMMAND CENTER SETTINGS & AUTHORITY ===");
            sb.AppendFormat("Coordinator URL: {0} | AutoPoll: {1} | Poll Interval: {2:F2}s | Timeout: {3:F1}s\n",
                apiClient != null ? apiClient.BaseUrl : "N/A",
                apiClient != null && apiClient.autoPoll,
                apiClient != null ? apiClient.pollIntervalSeconds : 0f,
                apiClient != null ? apiClient.requestTimeoutSeconds : 0f);
            sb.AppendLine("Safety Policy: Physical autonomy is DISABLED by default; E-stop never auto-clears.");
        }

        private void BuildFleetOverview(StringBuilder sb)
        {
            if (fleetStore == null || fleetStore.NodeCount == 0)
            {
                sb.AppendLine("No live nodes polled yet (Jetson fleet offline or polling disabled).");
                sb.AppendLine("Use Simulation Lab or Replay Mode while hardware is offline.");
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            foreach (var n in fleetStore.GetAllNodesSorted())
            {
                string kindTag = n.nodeKind == NodeKind.ComputeRelay ? "[RELAY INFRA]" : "[ROBOT]";
                sb.AppendFormat("{0} {1} (id={2}, uid={3}) | {4} | {5} | Age: {6:F1}s\n",
                    kindTag, n.nodeName, n.robotId, n.nodeUid, n.domain, n.linkStatus, n.AgeSeconds(now));
                sb.AppendFormat("   ESP32: {0} (V{1}, cap=0x{2:X}) | Cam: {3} | Pose: {4} (Ver={5}) | PhysAuto: {6} | E-Stop: {7}\n",
                    n.esp32Online ? "ONLINE" : "OFFLINE", n.protocolVersion, n.capFlags,
                    n.cameraReady ? "READY" : "OFF", n.poseProvenance, n.localizationVerified,
                    n.physicalAutonomyEnabled ? "ON" : "OFF", n.estopLatched ? "LATCHED" : "CLEAR");
            }
        }

        private void BuildSwarmControl(StringBuilder sb)
        {
            sb.AppendFormat("Mission FSM: {0} | Epoch: {1}\n", fleetStore.MissionFsmState, fleetStore.MissionEpoch);
            sb.AppendFormat("Allocation Strategy (Task Optimizer): {0}\n", selectedStrategy);
            sb.AppendFormat("Swarm Formation (Geometry):           {0}\n", selectedFormation);
            sb.AppendFormat("Tasks: {0} done / {1} active / {2} pending / {3} total | Coverage: {4:F1}% | Overlap: {5:F1}%\n",
                fleetStore.TasksCompleted, fleetStore.TasksActive, fleetStore.TasksPending,
                fleetStore.TasksTotal, fleetStore.CoveragePct, fleetStore.OverlapPct);
            sb.AppendLine("Note: All mutations require backend operator auth & ACK. Unity never runs a second autonomous engine.");
        }

        private void BuildEnvironmentalIntel(StringBuilder sb)
        {
            sb.AppendLine("ENVIRONMENTAL INTELLIGENCE (Capability-Gated — Non-Certified Indicators Only)");
            sb.AppendLine("DISCLAIMER: BME280, MQ-2 & MQ-135 are NOT certified gas or O2 life-safety instruments.");
            if (fleetStore == null) return;
            foreach (var n in fleetStore.GetMobileRobots())
            {
                sb.AppendFormat("\n[{0}] ({1})\n", n.nodeName, n.domain);
                if (n.hasBme280)
                    sb.AppendFormat("  BME280: {0:F2} C | {1:F1}% RH | {2:F1} hPa (O2 sensor: NOT PRESENT)\n", n.tempC, n.humidityPct, n.pressureHpa);
                else
                    sb.AppendLine("  BME280: UNAVAILABLE (no default fallback substituted)");

                if (n.hasMpu6050)
                    sb.AppendFormat("  MPU6050: Pitch {0:F2} deg | Roll {1:F2} deg | RelYaw {2:F2} deg (FW Cal: {3})\n",
                        n.pitchDeg, n.rollDeg, n.yawDeg, n.capImuBiasCalibratedFw);
                else
                    sb.AppendLine("  MPU6050: UNAVAILABLE");

                sb.AppendLine(n.hasUltrasonic ? string.Format("  Ultrasonic: {0:F1} cm", n.ultrasonicCm) : "  Ultrasonic: UNAVAILABLE");
                sb.AppendLine(n.capGps ? string.Format("  GNSS: fix={0} sats={1}", n.hasGpsFix, n.gpsSats) : "  GNSS: NOT INSTALLED (disabled by cap_flags)");
                sb.AppendLine((n.capMq2 || n.capMq135) ? string.Format("  Gas Raw: MQ2={0} MQ135={1} (uncertified)", n.mq2Raw, n.mq135Raw) : "  MQ-2/MQ-135: NOT INSTALLED (disabled by cap_flags)");
            }
        }

        private void BuildSystemHealth(StringBuilder sb)
        {
            if (fleetStore == null) return;
            foreach (var n in fleetStore.GetAllNodesSorted())
            {
                sb.AppendFormat("[{0}] RTT: {1:F1} ms | CPU: {2:F1} C | GPU: {3:F1} C | RAM: {4:F1}% | Disk: {5:F1}% | Load: {6:F2}\n",
                    n.nodeName, n.networkRttMs, n.cpuTempC, n.gpuTempC, n.ramPct, n.diskPct, n.load1m);
            }
        }
    }
}
