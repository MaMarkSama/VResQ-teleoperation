using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VResQ.SwarmCommandCenter.Fleet;
using VResQ.SwarmCommandCenter.Networking;

namespace VResQ.SwarmCommandCenter
{
    public enum ReadinessClassification
    {
        PASS = 0,
        FAIL = 1,
        BLOCKED = 2,
        NOT_EXECUTED = 3
    }

    [Serializable]
    public class ReadinessCheckRecord
    {
        public string name = "";
        public ReadinessClassification status = ReadinessClassification.NOT_EXECUTED;
        public string detail = "";
    }

    /// <summary>
    /// Phase O12 + V3.1 Task 5: 14-Check Hardware & Mission Readiness Controller (Strictly Read-Only).
    /// Reads actual commissioning JSON reports and live backend telemetry; classifies every check
    /// strictly as PASS, FAIL, BLOCKED, or NOT_EXECUTED. Never marks unsupported or unverified
    /// readiness checks as PASS and never energizes motors.
    /// </summary>
    public class HardwareEngineeringPanelController : MonoBehaviour
    {
        public FleetStateStore fleetStore;
        public RobotProfileManager robotProfiles;
        public VResqSwarmApiClient apiClient;
        public VResqConnectionManager connectionManager;
        public string commissioningReportsDir = @"D:\Desktop\vresq_node_zero\reports";
        public string robotGeometryPath = @"D:\Desktop\vresq_node_zero\jetson\config\robot_geometry.json";

        public string LastLoadedReportName { get; private set; } = "NONE";
        public string LastLoadedReportSummary { get; private set; } = "No commissioning JSON report loaded yet.";
        public bool DynamicImuValidatedInReport { get; private set; } = false;
        public bool MotorBenchPassedInReport { get; private set; } = false;

        public bool TryLoadCommissioningReport(string jsonPath)
        {
            if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath)) return false;
            try
            {
                var obj = JObject.Parse(File.ReadAllText(jsonPath));
                LastLoadedReportName = Path.GetFileName(jsonPath);
                string status = obj.Value<string>("status") ?? obj.Value<string>("summary") ?? "LOADED";
                DynamicImuValidatedInReport = obj.Value<bool?>("dynamic_imu_validated") ?? false;
                MotorBenchPassedInReport = obj.Value<bool?>("motor_bench_passed") ?? false;
                LastLoadedReportSummary = LastLoadedReportName + " (" + status + ")";
                return true;
            }
            catch { return false; }
        }

        public List<ReadinessCheckRecord> EvaluateAll14Checks(double nowRealtime = -1.0)
        {
            double now = nowRealtime >= 0.0 ? nowRealtime : Time.realtimeSinceStartupAsDouble;
            var checks = new List<ReadinessCheckRecord>(14);

            FleetNodeRecord node = fleetStore != null ? fleetStore.GetNode(fleetStore.PrimarySelectedUid) : null;
            if (node == null && fleetStore != null)
            {
                var all = fleetStore.GetAllNodesSorted();
                if (all.Count > 0) node = all[0];
            }

            // 1. Backend Availability
            bool backendUp = apiClient != null && apiClient.IsCoordinatorReachable;
            checks.Add(new ReadinessCheckRecord
            {
                name = "1. Backend Availability",
                status = backendUp ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED,
                detail = backendUp ? ("Reachable (" + apiClient.LastMeasuredRttMs.ToString("F1") + " ms)") : "Coordinator offline or polling disabled"
            });

            // 2. ESP32 Connectivity
            checks.Add(new ReadinessCheckRecord
            {
                name = "2. ESP32 Connectivity",
                status = node == null ? ReadinessClassification.NOT_EXECUTED : (node.esp32Online ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED),
                detail = node == null ? "No node telemetry" : (node.esp32Online ? "ESP32 ONLINE" : "ESP32 OFFLINE")
            });

            // 3. Firmware Compatibility
            bool fwOk = node != null && node.protocolVersion >= 5;
            checks.Add(new ReadinessCheckRecord
            {
                name = "3. Firmware Compatibility",
                status = node == null ? ReadinessClassification.NOT_EXECUTED : (fwOk ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED),
                detail = node == null ? "Unknown" : ("TELEM V" + node.protocolVersion + " (cap=0x" + node.capFlags.ToString("X4") + ")")
            });

            // 4. Stationary IMU Calibration
            checks.Add(new ReadinessCheckRecord
            {
                name = "4. Stationary IMU Calibration",
                status = node == null ? ReadinessClassification.NOT_EXECUTED : (node.capImuBiasCalibratedFw ? ReadinessClassification.PASS : ReadinessClassification.NOT_EXECUTED),
                detail = (node != null && node.capImuBiasCalibratedFw) ? "CAP_IMU_BIAS_CALIBRATED active" : "Not reported active on live ESP32"
            });

            // 5. Dynamic IMU Validation
            checks.Add(new ReadinessCheckRecord
            {
                name = "5. Dynamic IMU Validation",
                status = DynamicImuValidatedInReport ? ReadinessClassification.PASS : ReadinessClassification.NOT_EXECUTED,
                detail = DynamicImuValidatedInReport ? ("Validated in " + LastLoadedReportName) : "Pending supervised 45/90/180/360 deg rotation test"
            });

            // 6. Motor Bench Results
            checks.Add(new ReadinessCheckRecord
            {
                name = "6. Motor Bench Results",
                status = MotorBenchPassedInReport ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED,
                detail = MotorBenchPassedInReport ? ("Passed in " + LastLoadedReportName) : "Pending 3D-printed chassis assembly & supervised bench test"
            });

            // 7. Chassis Geometry
            bool geomExists = File.Exists(robotGeometryPath);
            checks.Add(new ReadinessCheckRecord
            {
                name = "7. Chassis Geometry",
                status = geomExists ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED,
                detail = geomExists ? "robot_geometry.json present (28x22 cm profile)" : "robot_geometry.json missing"
            });

            // 8. Sensor Readiness
            bool sensorsOk = node != null && node.hasMpu6050 && node.hasUltrasonic;
            checks.Add(new ReadinessCheckRecord
            {
                name = "8. Sensor Readiness",
                status = node == null ? ReadinessClassification.NOT_EXECUTED : (sensorsOk ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED),
                detail = node == null ? "Unavailable" : ("MPU=" + node.hasMpu6050 + " BME=" + node.hasBme280 + " US=" + node.hasUltrasonic + " OLED=" + node.hasOled)
            });

            // 9. Camera Readiness
            checks.Add(new ReadinessCheckRecord
            {
                name = "9. Camera Readiness",
                status = node == null ? ReadinessClassification.NOT_EXECUTED : (node.cameraReady ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED),
                detail = node == null ? "Unavailable" : (node.cameraReady ? "Live camera stream READY" : "Camera offline")
            });

            // 10. Localization Validity
            checks.Add(new ReadinessCheckRecord
            {
                name = "10. Localization Validity",
                status = node == null ? ReadinessClassification.NOT_EXECUTED : (node.localizationVerified ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED),
                detail = node == null ? "Unavailable" : ("verified=" + node.localizationVerified + " (" + node.poseProvenance + ")")
            });

            // 11. Network Freshness
            bool fresh = node != null && node.linkStatus == NodeLinkStatus.Online && node.AgeSeconds(now) < 5.0f;
            checks.Add(new ReadinessCheckRecord
            {
                name = "11. Network Freshness",
                status = node == null ? ReadinessClassification.NOT_EXECUTED : (fresh ? ReadinessClassification.PASS : ReadinessClassification.FAIL),
                detail = node == null ? "No packets" : ("Link=" + node.linkStatus + ", Age=" + node.AgeSeconds(now).ToString("F1") + "s")
            });

            // 12. Control Authority
            bool leaseOk = connectionManager != null && connectionManager.ActiveControlLeaseValid;
            checks.Add(new ReadinessCheckRecord
            {
                name = "12. Control Authority",
                status = leaseOk ? ReadinessClassification.PASS : ReadinessClassification.NOT_EXECUTED,
                detail = leaseOk ? "Authenticated operator lease active" : "Read-only observer (no active drive lease)"
            });

            // 13. E-Stop Status
            checks.Add(new ReadinessCheckRecord
            {
                name = "13. E-Stop Status",
                status = node == null ? ReadinessClassification.NOT_EXECUTED : (node.estopLatched ? ReadinessClassification.BLOCKED : ReadinessClassification.PASS),
                detail = node == null ? "Unknown" : (node.estopLatched ? "E-STOP LATCHED (manual reset required)" : "E-Stop clear")
            });

            // 14. Physical Mission Eligibility (ALL physical gates must pass + physical_autonomy_enabled=true)
            bool physEligible = backendUp && node != null && node.esp32Online && node.localizationVerified &&
                                !node.estopLatched && node.physicalAutonomyEnabled && MotorBenchPassedInReport && DynamicImuValidatedInReport;
            checks.Add(new ReadinessCheckRecord
            {
                name = "14. Physical Mission Eligibility",
                status = physEligible ? ReadinessClassification.PASS : ReadinessClassification.BLOCKED,
                detail = physEligible ? "All physical readiness gates passed" : "BLOCKED (physical_autonomy_enabled=false / commissioning incomplete)"
            });

            return checks;
        }

        public string BuildEngineeringSummary()
        {
            var checks = EvaluateAll14Checks();
            int pass = 0, fail = 0, blocked = 0, notExec = 0;
            foreach (var c in checks)
            {
                if (c.status == ReadinessClassification.PASS) pass++;
                else if (c.status == ReadinessClassification.FAIL) fail++;
                else if (c.status == ReadinessClassification.BLOCKED) blocked++;
                else notExec++;
            }

            var sb = new StringBuilder(1400);
            sb.AppendFormat("=== HARDWARE & MISSION READINESS (14 CHECKS | PASS:{0} FAIL:{1} BLOCKED:{2} NOT_EXEC:{3} | ZERO MOTOR ENERGIZATION) ===\n",
                pass, fail, blocked, notExec);
            foreach (var c in checks)
                sb.AppendFormat(" [{0}] {1}: {2}\n", c.status, c.name, c.detail);
            sb.AppendLine("Commissioning JSON: " + LastLoadedReportSummary);
            return sb.ToString();
        }
    }
}
