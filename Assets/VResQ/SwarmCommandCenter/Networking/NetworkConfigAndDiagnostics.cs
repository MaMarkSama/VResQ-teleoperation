using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using Newtonsoft.Json;
using UnityEngine;
using VResQ.SwarmCommandCenter.Fleet;
using VResQ.SwarmCommandCenter.Networking;

namespace VResQ.SwarmCommandCenter.Networking
{
    [Serializable]
    public class PersistentNetworkConfig
    {
        public int schemaVersion = 2;
        public string activeFleetId = "default-local";
        public string preferredInterfaceId = "";
        public bool autoSelectInterface = true;
        public string manualCoordinatorUrl = "";
        public float pollIntervalSeconds = 1.0f;
        public bool migratedFromLegacyFixedIp = false;
        public List<ConnectionProfile> savedProfiles = new List<ConnectionProfile>();
        public List<string> recentFleetIds = new List<string>();
    }

    /// <summary>
    /// Phase N15: Non-secret persistent configuration store, legacy fixed-IP migration,
    /// and exportable redacted diagnostics bundle builder.
    /// NEVER writes operator tokens or secrets to disk or diagnostic bundles.
    /// </summary>
    public class NetworkConfigAndDiagnostics : MonoBehaviour
    {
        public NetworkInterfaceManager interfaceManager;
        public DynamicRobotDiscoveryService discoveryService;
        public VResqConnectionManager connectionManager;
        public MultiFleetRegistry fleetRegistry;
        public RemoteAccessGatewayManager remoteGateway;
        public RobotProfileManager robotProfiles;
        public VResqSwarmApiClient apiClient;

        public PersistentNetworkConfig Config { get; private set; } = new PersistentNetworkConfig();

        public string DefaultConfigPath => Path.Combine(Application.persistentDataPath, "vresq_v2_network_config.json");

        public bool SaveConfig(string path = null)
        {
            string target = string.IsNullOrEmpty(path) ? DefaultConfigPath : path;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.WriteAllText(target, JsonConvert.SerializeObject(Config, Formatting.Indented));
                return true;
            }
            catch { return false; }
        }

        public bool LoadConfig(string path = null)
        {
            string target = string.IsNullOrEmpty(path) ? DefaultConfigPath : path;
            if (!File.Exists(target)) return false;
            try
            {
                var loaded = JsonConvert.DeserializeObject<PersistentNetworkConfig>(File.ReadAllText(target));
                if (loaded != null) Config = loaded;
                return true;
            }
            catch { return false; }
        }

        public void RecordRecentFleet(string fleetId)
        {
            if (string.IsNullOrWhiteSpace(fleetId)) return;
            Config.recentFleetIds.Remove(fleetId);
            Config.recentFleetIds.Insert(0, fleetId);
            while (Config.recentFleetIds.Count > 10)
                Config.recentFleetIds.RemoveAt(Config.recentFleetIds.Count - 1);
            Config.activeFleetId = fleetId;
        }

        public void SaveConnectionProfile(ConnectionProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.profileId)) return;
            Config.savedProfiles.RemoveAll(p => p.profileId == profile.profileId);
            Config.savedProfiles.Add(profile);
            connectionManager?.RegisterProfile(profile);
        }

        /// <summary>Migrates a legacy hardcoded robot IP into a non-secret ConnectionProfile without code edits.</summary>
        public ConnectionProfile MigrateLegacyFixedIp(string legacyIp, int port = 8000)
        {
            string url = "http://" + (legacyIp ?? "").Trim() + ":" + (port > 0 ? port : 8000);
            Config.manualCoordinatorUrl = url;
            Config.migratedFromLegacyFixedIp = true;
            var prof = new ConnectionProfile
            {
                profileId = "migrated-legacy-lan",
                displayName = "Migrated Legacy LAN (" + legacyIp + ")",
                mode = ConnectionMode.MANUAL_ENDPOINT,
                targetFleetId = "default-local",
                manualEndpointUrl = url
            };
            connectionManager?.RegisterProfile(prof);
            return prof;
        }

        public bool TestDnsResolution(string hostname, out string resolvedIp)
        {
            resolvedIp = "";
            if (string.IsNullOrWhiteSpace(hostname)) return false;
            try
            {
                var addrs = Dns.GetHostAddresses(hostname.Trim());
                if (addrs != null && addrs.Length > 0)
                {
                    resolvedIp = addrs[0].ToString();
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>Exports a diagnostic JSON bundle with all operator secrets strictly redacted.</summary>
        public string ExportRedactedDiagnosticsJson(IEnumerable<string> secretsToRedact = null)
        {
            var bundle = new Dictionary<string, object>
            {
                ["timestampUtc"] = DateTime.UtcNow.ToString("o"),
                ["unityVersion"] = Application.unityVersion,
                ["connectionMode"] = connectionManager != null ? connectionManager.CurrentMode.ToString() : "UNWIRED",
                ["connectionState"] = connectionManager != null ? connectionManager.CurrentState.ToString() : "UNWIRED",
                ["activeEndpoint"] = connectionManager != null ? connectionManager.ActiveEndpointUrl : "",
                ["activeFleetId"] = fleetRegistry != null ? fleetRegistry.ActiveFleetId : "default-local",
                ["interfaceCount"] = interfaceManager != null ? interfaceManager.Interfaces.Count : 0,
                ["selectedInterface"] = interfaceManager?.SelectedInterface?.name ?? "NONE",
                ["discoveredDeviceCount"] = discoveryService != null ? discoveryService.DeviceCount : 0,
                ["remoteAccessEnabled"] = remoteGateway != null && remoteGateway.remoteAccessEnabled,
                ["remoteMotionApproved"] = remoteGateway != null && remoteGateway.remoteMotionApproved,
                ["apiReachable"] = apiClient != null && apiClient.IsCoordinatorReachable,
                ["apiRttMs"] = apiClient != null ? apiClient.LastMeasuredRttMs : -1f,
                ["apiLossPct"] = apiClient != null ? apiClient.MeasuredHttpLossPct : 0f,
                ["apiReconnectCount"] = apiClient != null ? apiClient.ReconnectCount : 0,
                ["secretsIncluded"] = false
            };

            string raw = JsonConvert.SerializeObject(bundle, Formatting.Indented);
            return RemoteAccessGatewayManager.RedactSecrets(raw, secretsToRedact);
        }
    }
}
