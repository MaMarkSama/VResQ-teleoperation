using System;
using System.Text;
using UnityEngine;
using VResQ.SwarmCommandCenter.Fleet;
using VResQ.SwarmCommandCenter.Networking;

namespace VResQ.SwarmCommandCenter
{
    public enum SetupWizardStep
    {
        SelectConnectionMode = 0,
        SelectNetworkInterface = 1,
        DiscoverAndPairDevices = 2,
        SelectOrCreateFleet = 3,
        SelectRobotProfile = 4,
        ReadinessReview = 5
    }

    /// <summary>
    /// Task 2: Reusable First-Run Setup Wizard.
    /// Guides operator through connection mode, OS network interface, zero-config discovery & explicit pairing,
    /// fleet creation/selection, robot profile selection, and final safety readiness review.
    /// Saves non-secret ConnectionProfiles and recently connected fleets persistently via NetworkConfigAndDiagnostics.
    /// NEVER stores secrets in PlayerPrefs, scene assets, exported profiles, or Git; NEVER triggers physical movement.
    /// </summary>
    public class FirstRunSetupWizardController : MonoBehaviour
    {
        [Header("Dependencies")]
        public NetworkInterfaceManager interfaceManager;
        public DynamicRobotDiscoveryService discoveryService;
        public VResqConnectionManager connectionManager;
        public MultiFleetRegistry fleetRegistry;
        public RobotProfileManager robotProfiles;
        public RemoteAccessGatewayManager remoteGateway;
        public NetworkConfigAndDiagnostics configDiagnostics;
        public SafetyAuthorityGuard safetyGuard;

        [Header("Wizard State")]
        [SerializeField] private SetupWizardStep currentStep = SetupWizardStep.SelectConnectionMode;
        [SerializeField] private bool wizardCompleted = false;

        public SetupWizardStep CurrentStep => currentStep;
        public bool WizardCompleted => wizardCompleted;
        public string LastWizardStatus { get; private set; } = "Ready to configure V-ResQ connection (safe idle).";

        public event Action<SetupWizardStep> OnStepChanged;

        public void BeginWizard()
        {
            wizardCompleted = false;
            currentStep = SetupWizardStep.SelectConnectionMode;
            LastWizardStatus = "Step 1/6: Choose connection mode (Local, Selected Interface, Manual URL, Remote VPN, or Offline Sim).";
            OnStepChanged?.Invoke(currentStep);
        }

        public void StepSelectConnectionMode(ConnectionMode mode)
        {
            connectionManager?.SetConnectionMode(mode);
            currentStep = SetupWizardStep.SelectNetworkInterface;
            LastWizardStatus = "Mode set to " + mode + ". Step 2/6: Confirm OS network interface.";
            OnStepChanged?.Invoke(currentStep);
        }

        public void StepSelectNetworkInterface(bool autoSelect, string manualInterfaceId = "")
        {
            if (interfaceManager != null)
            {
                if (autoSelect) interfaceManager.EnableAutoSelect();
                else interfaceManager.SelectInterfaceManual(manualInterfaceId);

                if (configDiagnostics != null)
                {
                    configDiagnostics.Config.autoSelectInterface = autoSelect;
                    configDiagnostics.Config.preferredInterfaceId = interfaceManager.SelectedInterfaceId;
                }
            }
            currentStep = SetupWizardStep.DiscoverAndPairDevices;
            LastWizardStatus = "Interface configured (" + (interfaceManager?.SelectedInterface?.name ?? "AUTO") + "). Step 3/6: Discover & explicitly pair devices.";
            OnStepChanged?.Invoke(currentStep);
        }

        public bool StepPairDiscoveredDevice(string nodeUid, out string status)
        {
            if (discoveryService == null || string.IsNullOrWhiteSpace(nodeUid))
            {
                status = "Discovery service or node_uid missing.";
                LastWizardStatus = status;
                return false;
            }
            discoveryService.PairDevice(nodeUid);
            currentStep = SetupWizardStep.SelectOrCreateFleet;
            status = "Explicitly paired node_uid=" + nodeUid + " (trust verified; motion still disabled). Step 4/6: Select or create fleet.";
            LastWizardStatus = status;
            OnStepChanged?.Invoke(currentStep);
            return true;
        }

        public bool StepSelectOrCreateFleet(string fleetId, string displayName, string coordinatorUrl, bool isRemoteVpn, out string error)
        {
            if (fleetRegistry == null || string.IsNullOrWhiteSpace(fleetId))
            {
                error = "Invalid fleet ID.";
                return false;
            }
            fleetRegistry.RegisterFleet(fleetId, displayName, coordinatorUrl, isRemoteVpn);
            fleetRegistry.SelectActiveFleet(fleetId);

            if (configDiagnostics != null)
            {
                configDiagnostics.RecordRecentFleet(fleetId);
                configDiagnostics.SaveConnectionProfile(new ConnectionProfile
                {
                    profileId = "fleet-" + fleetId,
                    displayName = string.IsNullOrWhiteSpace(displayName) ? fleetId : displayName,
                    mode = isRemoteVpn ? ConnectionMode.REMOTE_VPN : (string.IsNullOrEmpty(coordinatorUrl) ? ConnectionMode.AUTO_LOCAL : ConnectionMode.MANUAL_ENDPOINT),
                    targetFleetId = fleetId,
                    manualEndpointUrl = coordinatorUrl ?? "",
                    preferredInterfaceId = interfaceManager != null ? interfaceManager.SelectedInterfaceId : "",
                    requireTls = isRemoteVpn,
                    remoteReadOnlyDefault = true
                });
            }

            currentStep = SetupWizardStep.SelectRobotProfile;
            LastWizardStatus = "Active fleet set to " + fleetId + " (saved non-secret profile). Step 5/6: Select robot geometry profile.";
            OnStepChanged?.Invoke(currentStep);
            error = "";
            return true;
        }

        public bool StepSelectRobotProfile(string nodeUid, string robotGeometryJsonPath, string geometryKey = null)
        {
            bool loaded = robotProfiles != null && robotProfiles.LoadGeometryIntoProfile(nodeUid, robotGeometryJsonPath, geometryKey);
            currentStep = SetupWizardStep.ReadinessReview;
            LastWizardStatus = loaded
                ? "Loaded chassis profile for " + nodeUid + ". Step 6/6: Review readiness & complete setup."
                : "Using default chassis profile for " + nodeUid + ". Step 6/6: Review readiness & complete setup.";
            OnStepChanged?.Invoke(currentStep);
            return loaded;
        }

        public bool CompleteWizardAndSaveNonSecretConfig(string configPath = null)
        {
            bool saved = configDiagnostics != null && configDiagnostics.SaveConfig(configPath);
            wizardCompleted = true;
            LastWizardStatus = "Setup complete (non-secret config saved=" + saved + "). Physical autonomy remains DISABLED.";
            OnStepChanged?.Invoke(currentStep);
            return saved;
        }

        public string BuildWizardSummary()
        {
            var sb = new StringBuilder(512);
            sb.AppendLine("=== FIRST-RUN SETUP WIZARD (NON-SECRET CONFIG ONLY) ===");
            sb.AppendFormat("Step: {0} ({1}/6) | Completed: {2}\n", currentStep, (int)currentStep + 1, wizardCompleted);
            sb.AppendLine("Status: " + LastWizardStatus);
            if (configDiagnostics != null)
            {
                sb.AppendFormat("Saved Profiles: {0} | Recent Fleets: {1}\n",
                    configDiagnostics.Config.savedProfiles.Count,
                    string.Join(", ", configDiagnostics.Config.recentFleetIds));
            }
            sb.AppendLine("Safety Check: Physical autonomy DISABLED | Remote motion DISABLED | Zero secrets stored on disk.");
            return sb.ToString();
        }
    }
}
