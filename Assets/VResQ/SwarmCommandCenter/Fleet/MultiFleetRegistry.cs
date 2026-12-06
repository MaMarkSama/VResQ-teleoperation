using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace VResQ.SwarmCommandCenter.Fleet
{
    public enum VResqNodeType
    {
        MOBILE_ROBOT,
        RELAY,
        COMPUTE,
        COORDINATOR,
        OBSERVER,
        SIMULATED_ROBOT
    }

    [Serializable]
    public class FleetDescriptor
    {
        public string fleetId = "default-local";
        public string displayName = "Local Rescue Fleet";
        public string coordinatorEndpoint = "";
        public bool isRemoteVpn = false;
        public int missionEpoch = 1;
        public string activeStrategy = "balanced_spatial";
        public List<string> memberNodeUids = new List<string>();
        public List<string> maintenanceNodeUids = new List<string>();
        public List<string> quarantinedNodeUids = new List<string>();
        public Dictionary<string, List<string>> robotGroups = new Dictionary<string, List<string>>();
    }

    /// <summary>
    /// Phase N5 & N8: Extensible Multi-Fleet Registry (no hardcoded 3-node limit).
    /// Supports multiple fleets, dynamic membership, robot groups, maintenance/quarantine exclusion,
    /// strict cross-fleet mutation isolation, and credential-free JSON export.
    /// </summary>
    public class MultiFleetRegistry : MonoBehaviour
    {
        public static MultiFleetRegistry Instance { get; private set; }

        private readonly Dictionary<string, FleetDescriptor> _fleets = new Dictionary<string, FleetDescriptor>(StringComparer.Ordinal);
        private readonly Dictionary<string, VResqNodeType> _nodeTypes = new Dictionary<string, VResqNodeType>(StringComparer.Ordinal);

        [SerializeField] private string activeFleetId = "default-local";

        public string ActiveFleetId => activeFleetId;
        public IReadOnlyDictionary<string, FleetDescriptor> Fleets => _fleets;
        public FleetDescriptor ActiveFleet => _fleets.TryGetValue(activeFleetId, out var f) ? f : null;

        public event Action<string> OnActiveFleetChanged;
        public event Action OnRegistryChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            EnsureDefaultFleet();
        }

        public void EnsureDefaultFleet()
        {
            if (!_fleets.ContainsKey("default-local"))
            {
                _fleets["default-local"] = new FleetDescriptor
                {
                    fleetId = "default-local",
                    displayName = "Local LAN Fleet",
                    isRemoteVpn = false
                };
            }
        }

        public FleetDescriptor RegisterFleet(string fleetId, string displayName, string coordinatorEndpoint, bool isRemoteVpn)
        {
            if (string.IsNullOrWhiteSpace(fleetId)) return null;
            if (!_fleets.TryGetValue(fleetId, out var fleet))
            {
                fleet = new FleetDescriptor { fleetId = fleetId };
                _fleets[fleetId] = fleet;
            }
            fleet.displayName = string.IsNullOrWhiteSpace(displayName) ? fleetId : displayName;
            fleet.coordinatorEndpoint = coordinatorEndpoint ?? "";
            fleet.isRemoteVpn = isRemoteVpn;
            OnRegistryChanged?.Invoke();
            return fleet;
        }

        /// <summary>Switches active fleet view; NEVER triggers physical robot motion.</summary>
        public bool SelectActiveFleet(string fleetId)
        {
            if (string.IsNullOrWhiteSpace(fleetId) || !_fleets.ContainsKey(fleetId))
                return false;
            activeFleetId = fleetId;
            OnActiveFleetChanged?.Invoke(fleetId);
            return true;
        }

        public bool AddNodeToFleet(string fleetId, string nodeUid, VResqNodeType nodeType)
        {
            if (!_fleets.TryGetValue(fleetId, out var fleet) || string.IsNullOrWhiteSpace(nodeUid))
                return false;
            if (!fleet.memberNodeUids.Contains(nodeUid))
                fleet.memberNodeUids.Add(nodeUid);
            _nodeTypes[nodeUid] = nodeType;
            OnRegistryChanged?.Invoke();
            return true;
        }

        public bool RemoveNodeFromFleet(string fleetId, string nodeUid)
        {
            if (!_fleets.TryGetValue(fleetId, out var fleet)) return false;
            bool removed = fleet.memberNodeUids.Remove(nodeUid);
            fleet.maintenanceNodeUids.Remove(nodeUid);
            fleet.quarantinedNodeUids.Remove(nodeUid);
            if (removed) OnRegistryChanged?.Invoke();
            return removed;
        }

        public void SetNodeMaintenance(string fleetId, string nodeUid, bool inMaintenance)
        {
            if (!_fleets.TryGetValue(fleetId, out var fleet)) return;
            if (inMaintenance)
            {
                if (!fleet.maintenanceNodeUids.Contains(nodeUid)) fleet.maintenanceNodeUids.Add(nodeUid);
            }
            else fleet.maintenanceNodeUids.Remove(nodeUid);
            OnRegistryChanged?.Invoke();
        }

        public void SetNodeQuarantined(string fleetId, string nodeUid, bool quarantined)
        {
            if (!_fleets.TryGetValue(fleetId, out var fleet)) return;
            if (quarantined)
            {
                if (!fleet.quarantinedNodeUids.Contains(nodeUid)) fleet.quarantinedNodeUids.Add(nodeUid);
            }
            else fleet.quarantinedNodeUids.Remove(nodeUid);
            OnRegistryChanged?.Invoke();
        }

        public void AssignNodeToGroup(string fleetId, string groupName, string nodeUid)
        {
            if (!_fleets.TryGetValue(fleetId, out var fleet) || string.IsNullOrWhiteSpace(groupName)) return;
            if (!fleet.robotGroups.TryGetValue(groupName, out var list))
            {
                list = new List<string>();
                fleet.robotGroups[groupName] = list;
            }
            if (!list.Contains(nodeUid)) list.Add(nodeUid);
            OnRegistryChanged?.Invoke();
        }

        public bool IsNodeEligibleForNavigationTask(string fleetId, string nodeUid, out string reason)
        {
            if (!_fleets.TryGetValue(fleetId, out var fleet) || !fleet.memberNodeUids.Contains(nodeUid))
            {
                reason = "Node " + nodeUid + " is not a member of fleet " + fleetId;
                return false;
            }
            if (_nodeTypes.TryGetValue(nodeUid, out var nt) && (nt == VResqNodeType.RELAY || nt == VResqNodeType.OBSERVER || nt == VResqNodeType.COMPUTE))
            {
                reason = "Node type " + nt + " cannot receive mobile navigation tasks.";
                return false;
            }
            if (fleet.maintenanceNodeUids.Contains(nodeUid))
            {
                reason = "Node " + nodeUid + " is in maintenance mode.";
                return false;
            }
            if (fleet.quarantinedNodeUids.Contains(nodeUid))
            {
                reason = "Node " + nodeUid + " is quarantined.";
                return false;
            }
            reason = "Eligible";
            return true;
        }

        /// <summary>Enforces cross-fleet isolation: one fleet cannot mutate another fleet's mission without explicit authorization.</summary>
        public bool CanMutateFleetMission(string requestingFleetId, string targetFleetId, bool explicitCrossFleetAuthorized, out string reason)
        {
            if (string.Equals(requestingFleetId, targetFleetId, StringComparison.Ordinal))
            {
                reason = "Same-fleet mutation permitted.";
                return true;
            }
            if (explicitCrossFleetAuthorized)
            {
                reason = "Explicit cross-fleet authorization granted.";
                return true;
            }
            reason = "Cross-fleet mutation denied (" + requestingFleetId + " -> " + targetFleetId + ").";
            return false;
        }

        /// <summary>Exports non-secret fleet registry JSON (never contains credentials).</summary>
        public string ExportRegistryJsonRedacted()
        {
            return JsonConvert.SerializeObject(_fleets, Formatting.Indented);
        }
    }
}
