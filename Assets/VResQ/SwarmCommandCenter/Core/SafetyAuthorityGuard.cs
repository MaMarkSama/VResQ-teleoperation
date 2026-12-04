using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    /// <summary>
    /// Phase U13: Centralized safety & authority guard.
    /// Enforces:
    /// - E-stop accessible from every mode (never auto-cleared).
    /// - Zero motion from UI init, node selection, mode switching, or menu interaction.
    /// - Simulated / Replay states can NEVER authorize real motor movement.
    /// - Verified localization + physical_autonomy_enabled required before physical mission start.
    /// - Explicitly distinguishes HTTP ACK from verified physical stop.
    /// </summary>
    public class SafetyAuthorityGuard : MonoBehaviour
    {
        public static SafetyAuthorityGuard Instance { get; private set; }

        public OperatorModeManager modeManager;
        public FleetStateStore fleetStore;
        public VResqSwarmApiClient apiClient;

        public string LastSafetyBanner { get; private set; } = "SAFE IDLE — Physical autonomy disabled by default.";
        public event Action<string> OnSafetyBannerChanged;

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
            if (modeManager == null) modeManager = OperatorModeManager.Instance;
            if (fleetStore == null) fleetStore = FleetStateStore.Instance;
            if (apiClient == null) apiClient = VResqSwarmApiClient.Instance;
        }

        /// <summary>Global E-stop request accessible from EVERY mode. Never auto-clears E-stop.</summary>
        public void RequestGlobalEmergencyStop()
        {
            SetBanner("E-STOP REQUESTED — Awaiting backend ACK (physical E-stop switch remains independent).");
            if (apiClient != null)
            {
                apiClient.SendAuthenticatedPost("/api/estop", new JObject(), ack =>
                {
                    if (ack.state == CommandAckState.Accepted)
                        SetBanner("E-STOP HTTP ACK RECEIVED — Verify physical chassis is stationary; manual reset required.");
                    else
                        SetBanner("E-STOP REQUEST FAILED (" + ack.detail + ") — USE PHYSICAL HARDWARE E-STOP!");
                }, isEmergencyStop: true);
            }
        }

        /// <summary>Validates whether a physical autonomous mission request is permitted to be submitted.</summary>
        public bool ValidatePhysicalMissionRequest(string targetNodeUid, out string rejectReason)
        {
            if (modeManager != null && !modeManager.AllowsPhysicalTransport)
            {
                rejectReason = "Blocked: " + modeManager.CurrentMode + " cannot send physical mission commands.";
                return false;
            }

            var node = fleetStore != null ? fleetStore.GetNode(targetNodeUid) : null;
            if (node == null)
            {
                rejectReason = "Blocked: target node_uid not found in FleetStateStore.";
                return false;
            }
            if (node.nodeKind == NodeKind.ComputeRelay)
            {
                rejectReason = "Blocked: relay node (" + node.nodeName + ") is network infrastructure, not a mobile robot.";
                return false;
            }
            if (node.linkStatus != NodeLinkStatus.Online)
            {
                rejectReason = "Blocked: node link state is " + node.linkStatus + " (stale/disconnected authority).";
                return false;
            }
            if (node.estopLatched)
            {
                rejectReason = "Blocked: E-stop is latched on " + node.nodeName + ".";
                return false;
            }
            if (node.domain != TelemetryDomain.PhysicalLive)
            {
                rejectReason = "Blocked: simulated/unavailable state cannot authorize physical robot motion.";
                return false;
            }
            if (!node.physicalAutonomyEnabled)
            {
                rejectReason = "Blocked: physical_autonomy_enabled is FALSE on backend (disabled by default).";
                return false;
            }
            if (!node.localizationVerified)
            {
                rejectReason = "Blocked: localization is unverified (" + node.poseProvenance + ").";
                return false;
            }

            rejectReason = "";
            return true;
        }

        private void SetBanner(string msg)
        {
            LastSafetyBanner = msg;
            OnSafetyBannerChanged?.Invoke(msg);
        }
    }
}
