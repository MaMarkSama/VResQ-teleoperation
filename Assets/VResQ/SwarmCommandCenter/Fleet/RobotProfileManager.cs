using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VResQ.SwarmCommandCenter.Fleet
{
    [Serializable]
    public class RobotProfileRecord
    {
        public string nodeUid = "";
        public string profileName = "vresq_a02_3d_printed_v1";
        public VResqNodeType nodeType = VResqNodeType.MOBILE_ROBOT;
        public float lengthCm = 28.0f;
        public float widthCm = 22.0f;
        public float wheelbaseCm = 19.5f;
        public float collisionRadiusCm = 17.8f;
        public float safetyMarginCm = 5.0f;
        public string motorDriver = "l298n";
        public int firmwareProtocolVersion = 6;

        // Advertised capabilities (from TELEM cap_flags / config)
        public bool capPanTilt = false;
        public bool capBatteryAdc = false;
        public bool capGps = false;
        public bool capMq2 = false;
        public bool capMq135 = false;
        public bool capEncoders = false;
        public bool capImuCalibratedFw = false;

        // Strictly separated verified hardware readiness (never auto-true from advertised flags)
        public bool verifiedHardwareReady = false;
        public string localizationProvider = "unverified";
    }

    /// <summary>
    /// Phase N6: Unified Robot Profile & Capability Manager.
    /// Reuses robot_geometry.json, separates advertised capabilities from verified hardware readiness,
    /// supports credential-free import/export, and never bypasses SafetyAuthorityGuard.
    /// </summary>
    public class RobotProfileManager : MonoBehaviour
    {
        private readonly Dictionary<string, RobotProfileRecord> _profiles = new Dictionary<string, RobotProfileRecord>(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, RobotProfileRecord> Profiles => _profiles;

        public bool LoadGeometryIntoProfile(string nodeUid, string robotGeometryJsonPath, string geometryKey = null)
        {
            if (string.IsNullOrWhiteSpace(nodeUid) || string.IsNullOrEmpty(robotGeometryJsonPath) || !File.Exists(robotGeometryJsonPath))
                return false;

            try
            {
                var root = JObject.Parse(File.ReadAllText(robotGeometryJsonPath));
                string key = string.IsNullOrEmpty(geometryKey)
                    ? (root.Value<string>("default_profile") ?? "vresq_a02_3d_printed_v1")
                    : geometryKey;
                var p = root["profiles"]?[key] as JObject;
                if (p == null) return false;

                var rec = GetOrCreate(nodeUid);
                rec.profileName = key;
                rec.lengthCm = p.Value<float?>("length_cm") ?? 28f;
                rec.widthCm = p.Value<float?>("width_cm") ?? 22f;
                rec.wheelbaseCm = p.Value<float?>("wheelbase_cm") ?? 19.5f;
                rec.collisionRadiusCm = p.Value<float?>("collision_radius_cm") ?? 17.8f;
                rec.safetyMarginCm = p.Value<float?>("safety_margin_cm") ?? 5.0f;
                // Changing dimensions resets verifiedHardwareReady until re-validated
                rec.verifiedHardwareReady = false;
                return true;
            }
            catch { return false; }
        }

        public RobotProfileRecord GetOrCreate(string nodeUid)
        {
            if (!_profiles.TryGetValue(nodeUid, out var rec))
            {
                rec = new RobotProfileRecord { nodeUid = nodeUid };
                _profiles[nodeUid] = rec;
            }
            return rec;
        }

        public string ExportProfilesJsonRedacted() => JsonConvert.SerializeObject(_profiles, Formatting.Indented);

        public bool ImportProfilesJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var dict = JsonConvert.DeserializeObject<Dictionary<string, RobotProfileRecord>>(json);
                if (dict == null) return false;
                foreach (var kv in dict)
                {
                    kv.Value.verifiedHardwareReady = false; // Imported profiles never bypass safety validation
                    _profiles[kv.Key] = kv.Value;
                }
                return true;
            }
            catch { return false; }
        }
    }
}
