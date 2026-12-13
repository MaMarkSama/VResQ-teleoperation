using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using VResQ.Control;
using VResQ.Core;
using VResQ.HMI;

/// <summary>
/// Combined Verification Suite for:
/// 1. Phase P1 Canonical Node Registry & Source Fencing (VResqP1NodeRegistryTests)
/// 2. Phase P2 Manual Endpoint & View vs Control Lease Separation
/// 3. VR Web-Dashboard Control Parity (Hold-to-Drive D-Pad, Motor Test route/guard, OLED FX/Auto, AI Snap, Web Control Deck)
/// 4. MQ-2 & MQ-135 Qualitative Gas Telemetry Deserialization, Capability Flags & HUD Honesty
/// </summary>
public static class VResqParityAndGasTests
{
    [Serializable]
    private class CheckResult
    {
        public string name;
        public bool passed;
        public string detail;
    }

    [Serializable]
    private class SuiteReport
    {
        public string suite = "VResQ_VR_Parity_P2_And_MQ2_MQ135";
        public string timestamp_utc;
        public int total;
        public int passed;
        public int failed;
        public List<CheckResult> results = new List<CheckResult>();
    }

    [MenuItem("V-ResQ/Run Full P1 + VR Parity + MQ2-MQ135 Suite")]
    public static void RunAll()
    {
        var report = new SuiteReport { timestamp_utc = DateTime.UtcNow.ToString("O") };

        void Check(bool condition, string name, string detail = "")
        {
            report.total++;
            if (condition)
            {
                report.passed++;
                report.results.Add(new CheckResult { name = name, passed = true, detail = detail });
                Debug.Log("[PARITY_GAS_TEST] PASS: " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            }
            else
            {
                report.failed++;
                report.results.Add(new CheckResult { name = name, passed = false, detail = detail });
                Debug.LogError("[PARITY_GAS_TEST] FAIL: " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            }
        }

        try
        {
            RunVrControlParityAndP2Checks(Check);
            RunMq2Mq135Checks(Check);
            RunGimbal360AndIrChecks(Check);
        }
        catch (Exception ex)
        {
            Check(false, "Unhandled exception during VR Parity & Gas suite", ex.ToString());
        }
        finally
        {
            VResqNodeRegistry.Shared.Clear();
        }

        // Also run full P1 Node Registry + VResqRegressionChecks.VerifyScene() + VResqOperationsChecks
        try
        {
            VResqP1NodeRegistryTests.RunAll();
            Check(true, "Full P1 Node Registry (P1.1-P1.23) + VResqRegressionChecks + VResqOperationsChecks passed");
        }
        catch (Exception ex)
        {
            Check(false, "VResqP1NodeRegistryTests.RunAll() failed", ex.Message);
        }
        finally
        {
            VResqNodeRegistry.Shared.Clear();
        }

        string outPath = Path.Combine(Application.dataPath, "..", "Logs", "vr_parity_and_gas_results.json");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, JsonConvert.SerializeObject(report, Formatting.Indented));
        Debug.Log($"[PARITY_GAS_TEST] SUMMARY: {report.passed}/{report.total} passed, {report.failed} failed -> {outPath}");

        if (report.failed > 0)
        {
            throw new InvalidOperationException($"VResqParityAndGasTests failed ({report.failed}/{report.total} failures). See {outPath}");
        }
    }

    private static void RunVrControlParityAndP2Checks(Action<bool, string, string> Check)
    {
        VResqNodeRegistry.Shared.Clear();
        var root = new GameObject("VR_Parity_Fixture");
        try
        {
            var client = root.AddComponent<VResqClient>();
            client.connectOnStart = false;
            client.autoReconnect = false;
            var teleop = root.AddComponent<VResqTeleopController>();
            var deck = root.AddComponent<VResqWebControlDeck>();

            // 1. Default connection is read-only view (ControlLeaseRequested == false)
            Check(!client.ControlLeaseRequested, "VR.1 VResqClient starts in read-only View mode (ControlLeaseRequested=false)", "");

            // 2. Manual endpoint parser handles bare IP, host:port, http URL, and rejects invalid input
            bool badEmpty = !client.ConnectManualEndpoint("", out string emptyMsg);
            bool badUrl = !client.ConnectManualEndpoint("://broken", out _);
            bool okHostPort = client.ConnectManualEndpoint("192.168.1.138:8000", out string okMsg);
            Check(badEmpty && badUrl && okHostPort && client.robotIp == "192.168.1.138" && client.port == 8000 && !client.ControlLeaseRequested,
                "VR.2 ConnectManualEndpoint parses host:port into read-only View without hardcoding IPs",
                $"ip={client.robotIp}:{client.port}, msg={okMsg}");

            bool okBareHost = client.ConnectManualEndpoint("192.168.1.123", out _);
            Check(okBareHost && client.robotIp == "192.168.1.123" && client.port == 8000,
                "VR.3 ConnectManualEndpoint defaults bare host to port 8000",
                $"ip={client.robotIp}:{client.port}");

            // 3. Motor test path builder matches exact FastAPI /api/motor_test/{pattern}?pwm=&seconds= route + clamps safely
            string pathLeft = VResqClient.BuildMotorTestPath("left", 999, 9.5f);
            string pathInvalid = VResqClient.BuildMotorTestPath("evil;rm", 10, 0.01f);
            Check(pathLeft == "/api/motor_test/left?pwm=220&seconds=1.00" &&
                  pathInvalid == "/api/motor_test/both?pwm=60&seconds=0.15",
                "VR.4 BuildMotorTestPath targets /api/motor_test/{pattern} with strict PWM & duration clamps",
                $"left='{pathLeft}', fallback='{pathInvalid}'");

            // 4. Motor test strictly blocked while disarmed
            int sentBefore = client.OperatorCommandsSent;
            client.SendMotorTestCommand("both", 150, 0.30f);
            Check(client.OperatorCommandsSent == sentBefore && client.LastCommandStatus.Contains("blocked"),
                "VR.5 SendMotorTestCommand refuses to run while disarmed",
                $"status={client.LastCommandStatus}");

            // 5. Virtual D-Pad drive blocked while disarmed, works when armed, and HoldButton auto-zeroes on pointer exit/up
            bool blockedDisarmed = !teleop.SetVirtualDrive(1f, 0f) && !teleop.VirtualDriveActive;
            SetPrivateField(teleop, "<DriveArmed>k__BackingField", true);
            bool okArmed = teleop.SetVirtualDrive(0.8f, -0.5f) && teleop.VirtualDriveActive &&
                           Mathf.Approximately(teleop.VirtualDriveInput.y, 0.8f) &&
                           Mathf.Approximately(teleop.VirtualDriveInput.x, -0.5f);
            bool rejectedNan = !teleop.SetVirtualDrive(float.NaN, 0f) && !teleop.VirtualDriveActive;
            Check(blockedDisarmed && okArmed && rejectedNan,
                "VR.6 VResqTeleopController virtual D-Pad enforces DriveArmed & rejects non-finite axes", "");

            // HoldButton fail-safe auto-zero on OnPointerExit & Release
            var btnObj = new GameObject("TestHoldBtn");
            btnObj.transform.SetParent(root.transform, false);
            var hold = btnObj.AddComponent<VResqHoldButton>();
            hold.linearAxis = 1f;
            hold.angularAxis = 0f;
            hold.OnHeldChanged += (l, a) => teleop.SetVirtualDrive(l, a);
            hold.OnReleased += () => teleop.ClearVirtualDrive();
            hold.OnPointerDown(null);
            bool heldActive = hold.IsHeld && teleop.VirtualDriveActive && Mathf.Approximately(teleop.VirtualDriveInput.y, 1f);
            hold.OnPointerExit(null);
            bool exitZeroed = !hold.IsHeld && !teleop.VirtualDriveActive && teleop.VirtualDriveInput == Vector2.zero;
            Check(heldActive && exitZeroed,
                "VR.7 VResqHoldButton auto-zeroes virtual drive immediately on pointer exit/release", "");

            // ReleaseControlLease disarms teleop & clears virtual drive
            hold.OnPointerDown(null);
            client.ReleaseControlLease();
            Check(!teleop.DriveArmed && !teleop.VirtualDriveActive && !client.ControlLeaseRequested,
                "VR.8 ReleaseControlLease disarms drive, clears virtual D-Pad, and returns to read-only View", "");

            // 6. VR Web Control Deck builds cleanly, stays hidden by default, and wires hold buttons + Web-parity controls
            deck.EnsureBuilt();
            var holdButtons = deck.deckRoot.GetComponentsInChildren<VResqHoldButton>(true);
            bool hasAllKeyControls =
                deck.deckRoot.transform.Find("WEB_REQ_CTRL") != null &&
                deck.deckRoot.transform.Find("WEB_REL_CTRL") != null &&
                deck.deckRoot.transform.Find("WEB_ESTOP") != null &&
                deck.deckRoot.transform.Find("WEB_OLED_0") != null &&
                deck.deckRoot.transform.Find("WEB_OLED_FX") != null &&
                deck.deckRoot.transform.Find("WEB_OLED_AUTO") != null &&
                deck.deckRoot.transform.Find("WEB_AI_SNAP") != null &&
                deck.deckRoot.transform.Find("WEB_MOT_L") != null &&
                deck.deckRoot.transform.Find("WEB_MOT_B") != null &&
                deck.deckRoot.transform.Find("WEB_MOT_R") != null &&
                deck.deckRoot.transform.Find("WEB_GIMBAL_L") != null &&
                deck.deckRoot.transform.Find("WEB_GIMBAL_R") != null &&
                deck.deckRoot.transform.Find("WEB_GIMBAL_UP") != null &&
                deck.deckRoot.transform.Find("WEB_GIMBAL_DN") != null &&
                deck.deckRoot.transform.Find("WEB_GIMBAL_STOP") != null &&
                deck.deckRoot.transform.Find("WEB_IR_LIGHT") != null &&
                deck.deckRoot.transform.Find("WEB_IR_ENHANCE") != null &&
                deck.deckRoot.transform.Find("WEB_DAY_VIVID") != null;
            Check(!deck.IsOpen && holdButtons.Length == 8 && hasAllKeyControls,
                "VR.9 VResqWebControlDeck builds 4 D-Pad + 4 Gimbal 360 hold buttons + IR 3W controls and stays closed by default",
                $"holdButtons={holdButtons.Length}");

            // 7. Direct LAN WebSocket disables system/env HTTP proxy so control link cannot be hijacked
            using (var directWs = VResqClient.CreateDirectLanWebSocket())
            {
                Check(directWs.Options.Proxy == null,
                    "VR.10 VResqClient.CreateDirectLanWebSocket sets Options.Proxy = null to bypass Windows/env HTTP_PROXY", "");
            }

            // 8. Async Arm + Lease flow: E-STOP latched gives clear message; pending arm auto-completes on motion_authorized=true
            client.ConnectManualEndpoint("192.168.1.138:8000", out _);
            SetPrivateField(client, "_authenticated", true);
            SetPrivateField(client, "<AssignedWsOwner>k__BackingField", "ws-unity-1");
            string estopJson = "{\"identity\":{\"node_uid\":\"vresq-node-zero-primary\"},\"esp32_online\":true,\"estop\":true,\"motion_authorized\":false,\"safety\":{\"owner\":null,\"estop_latched\":true},\"telemetry\":{\"temp_c\":30,\"humidity\":50,\"ultrasonic_cm\":40,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90}}";
            client.ProcessIncomingJsonWithSource(estopJson, false, "192.168.1.138", 8000, VResqNodeRegistry.Shared.ActiveEndpointGeneration);
            teleop.SetDriveArmed(true);
            bool estopBlocked = !teleop.DriveArmed && !teleop.PendingArmRequest && teleop.DriveStatus.Contains("E-STOP");

            // 9. Explicit ESP32 offline diagnostic when USB/UART to ESP32 is unplugged
            string espOfflineJson = "{\"identity\":{\"node_uid\":\"vresq-node-zero-primary\"},\"esp32_online\":false,\"hw_mode\":\"LIVE-HW\",\"estop\":false,\"motion_authorized\":false,\"telemetry\":{\"temp_c\":30,\"humidity\":50,\"ultrasonic_cm\":0,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90}}";
            client.ProcessIncomingJsonWithSource(espOfflineJson, false, "192.168.1.138", 8000, VResqNodeRegistry.Shared.ActiveEndpointGeneration);
            teleop.SetDriveArmed(true);
            bool espOfflineReported = !teleop.DriveArmed && !teleop.PendingArmRequest && teleop.DriveStatus.Contains("ESP32");
            Check(espOfflineReported,
                "VR.11 SetDriveArmed explicitly diagnoses ESP32 Serial offline when USB/UART is disconnected",
                $"status='{teleop.DriveStatus}'");

            // 10. Cooperative Web <-> VR Lease Takeover & Polite Release on Disarm
            string webHoldsLeaseJson = "{\"identity\":{\"node_uid\":\"vresq-node-zero-primary\"},\"esp32_online\":true,\"estop\":false,\"motion_authorized\":true,\"safety\":{\"owner\":\"ws-web-browser\",\"authority\":\"operator\",\"estop_latched\":false},\"telemetry\":{\"temp_c\":30,\"humidity\":50,\"ultrasonic_cm\":40,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90}}";
            client.ProcessIncomingJsonWithSource(webHoldsLeaseJson, false, "192.168.1.138", 8000, VResqNodeRegistry.Shared.ActiveEndpointGeneration);
            bool detectsWebOwner = client.ControlHeldByOtherOperator && !client.IsMotionAuthorizedForMe;
            teleop.SetDriveArmed(true);
            // Offline test fixture has no live WebSocket, so RequestControlLease safely refuses to queue a lease on a closed socket
            // while TeleopController stays disarmed and awaits verified backend lease grant (owner == AssignedWsOwner).
            bool pendingTakeover = !teleop.DriveArmed && teleop.PendingArmRequest &&
                                   (client.ControlLeaseRequested || client.LastCommandStatus.Contains("Reconnect"));

            string unityGrantedJson = "{\"identity\":{\"node_uid\":\"vresq-node-zero-primary\"},\"esp32_online\":true,\"estop\":false,\"motion_authorized\":true,\"safety\":{\"owner\":\"ws-unity-1\",\"authority\":\"operator\",\"estop_latched\":false},\"telemetry\":{\"temp_c\":30,\"humidity\":50,\"ultrasonic_cm\":40,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90}}";
            client.ProcessIncomingJsonWithSource(unityGrantedJson, false, "192.168.1.138", 8000, VResqNodeRegistry.Shared.ActiveEndpointGeneration);
            bool completedArm = teleop.TryCompletePendingArm(client) && teleop.DriveArmed && !teleop.PendingArmRequest && client.YouHoldControlLease;

            teleop.SetDriveArmed(false);
            bool politeRelease = !teleop.DriveArmed && !client.ControlLeaseRequested;
            Check(estopBlocked && detectsWebOwner && pendingTakeover && completedArm && politeRelease,
                "VR.12 Cooperative Web<->VR lease arbitration: detects Web owner, requests takeover, arms on grant, and releases lease on disarm",
                $"estop={estopBlocked}, webOwner={detectsWebOwner}, takeover={pendingTakeover}, armed={completedArm}, released={politeRelease}");

            // 11. Left-hand joystick direct motor drive profile (no left-grip deadman required by default; clean shaping)
            var defaultProfile = new VResqProfileData();
            Vector2 fwdDrive = VResqQuestInput.ShapeDrive(new Vector2(0.45f, 1.0f), defaultProfile.stickDeadzone, defaultProfile.steeringSensitivity, false, false);
            Vector2 deadDrive = VResqQuestInput.ShapeDrive(new Vector2(0.03f, 0.04f), defaultProfile.stickDeadzone, defaultProfile.steeringSensitivity, false, false);
            Check(!defaultProfile.questGripRequired && fwdDrive.y > 0.7f && fwdDrive.x > 0.2f && deadDrive == Vector2.zero,
                "VR.13 Left-hand joystick defaults to direct motor drive (questGripRequired=false) with clean deadzone",
                $"gripReq={defaultProfile.questGripRequired}, fwd=({fwdDrive.x:F2},{fwdDrive.y:F2})");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void RunMq2Mq135Checks(Action<bool, string, string> Check)
    {
        VResqNodeRegistry.Shared.Clear();
        var root = new GameObject("MQ_Gas_Fixture");
        try
        {
            var client = root.AddComponent<VResqClient>();
            client.connectOnStart = false;
            client.autoReconnect = false;
            double now = VResqNodeRegistry.NowRealtime();
            const string uid = "vresq-node-zero-primary";

            VResqNodeRegistry.Shared.ReportDiscovery(uid, "V-ResQ Node Zero", 1, 0, "t2-dashboard", "192.168.1.138", 8000, "udp_beacon", now);
            VResqNodeRegistry.Shared.SelectViewNode(uid, out int gen, out _);
            client.robotIp = "192.168.1.138";
            client.port = 8000;
            SetPrivateField(client, "selectedNodeUid", uid);

            // 1. Exact schema matching live Node Zero when MQ-2 / MQ-135 are NOT installed
            string notInstalledJson = "{\"identity\":{\"node_uid\":\"" + uid + "\",\"node_name\":\"V-ResQ Node Zero\",\"robot_id\":1,\"role\":\"t2-dashboard\"},\"telemetry\":{\"temp_c\":30.0,\"humidity\":50.0,\"ultrasonic_cm\":40.0,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90,\"protocol_version\":6,\"cap_flags\":0,\"capabilities\":{\"mq2\":false,\"mq135\":false,\"encoders\":false,\"imu_bias_calibrated_fw\":false},\"gas_raw\":{\"mq2_present\":false,\"mq2_raw\":0,\"mq135_present\":false,\"mq135_raw\":0,\"certified_gas_measurement\":false}},\"analytics\":{\"gas_sensors\":{\"mq2\":{\"sensor\":\"MQ-2\",\"present\":false,\"status\":\"NOT_INSTALLED\",\"certified_gas_measurement\":false},\"mq135\":{\"sensor\":\"MQ-135\",\"present\":false,\"status\":\"NOT_INSTALLED\",\"certified_gas_measurement\":false},\"certified_gas_measurement\":false}}}";
            bool ok0 = client.ProcessIncomingJsonWithSource(notInstalledJson, false, "192.168.1.138", 8000, gen);
            var reg = VResqNodeRegistry.Shared.GetNode(uid);
            string fmt0 = RescueRobotVRHUD.FormatGasSummary(client.LatestState, compact: false, out bool high0);
            Check(ok0 && !reg.capabilities.hasMq2 && !reg.capabilities.hasMq135 &&
                  fmt0.Contains("NOT INSTALLED") && !fmt0.Contains("ppm") && !high0,
                "GAS.1 Absent MQ-2/MQ-135 explicitly renders NOT INSTALLED without fake ppm",
                $"fmt='{fmt0}'");

            // 2. Warming up & calibrating state
            string warmupJson = "{\"identity\":{\"node_uid\":\"" + uid + "\"},\"telemetry\":{\"temp_c\":30.0,\"humidity\":50.0,\"ultrasonic_cm\":40.0,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90,\"protocol_version\":6,\"cap_flags\":12,\"capabilities\":{\"mq2\":true,\"mq135\":true},\"gas_raw\":{\"mq2_present\":true,\"mq2_raw\":512,\"mq135_present\":true,\"mq135_raw\":420,\"certified_gas_measurement\":false}},\"analytics\":{\"gas_sensors\":{\"mq2\":{\"sensor\":\"MQ-2\",\"present\":true,\"status\":\"WARMING_UP\",\"raw_adc\":512},\"mq135\":{\"sensor\":\"MQ-135\",\"present\":true,\"status\":\"CALIBRATING\",\"raw_adc\":420}}}}";
            bool ok1 = client.ProcessIncomingJsonWithSource(warmupJson, false, "192.168.1.138", 8000, gen);
            string fmt1 = RescueRobotVRHUD.FormatGasSummary(client.LatestState, compact: false, out bool high1);
            Check(ok1 && reg.capabilities.hasMq2 && reg.capabilities.hasMq135 && reg.capabilities.protocolVersion == 6 &&
                  fmt1.Contains("WARMING_UP") && fmt1.Contains("CALIBRATING") && !high1,
                "GAS.2 MQ-2/MQ-135 capability flags & WARMING_UP/CALIBRATING states propagate to registry & HUD",
                $"hasMq2={reg.capabilities.hasMq2}, hasMq135={reg.capabilities.hasMq135}");

            // 3. Elevated & High Anomaly detection
            string anomalyJson = "{\"identity\":{\"node_uid\":\"" + uid + "\"},\"telemetry\":{\"temp_c\":30.0,\"humidity\":50.0,\"ultrasonic_cm\":40.0,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90,\"protocol_version\":6,\"cap_flags\":12,\"capabilities\":{\"mq2\":true,\"mq135\":true},\"gas_raw\":{\"mq2_present\":true,\"mq2_raw\":1840,\"mq135_present\":true,\"mq135_raw\":920,\"certified_gas_measurement\":false}},\"analytics\":{\"gas_sensors\":{\"mq2\":{\"sensor\":\"MQ-2\",\"present\":true,\"status\":\"HIGH_ANOMALY\",\"raw_adc\":1840,\"ratio_to_baseline\":2.15,\"z_score\":6.4,\"anomaly\":true},\"mq135\":{\"sensor\":\"MQ-135\",\"present\":true,\"status\":\"ELEVATED_ANOMALY\",\"raw_adc\":920,\"ratio_to_baseline\":1.52,\"z_score\":3.4,\"anomaly\":true}}}}";
            bool ok2 = client.ProcessIncomingJsonWithSource(anomalyJson, false, "192.168.1.138", 8000, gen);
            string fmt2 = RescueRobotVRHUD.FormatGasSummary(client.LatestState, compact: false, out bool high2);
            Check(ok2 && high2 && fmt2.Contains("HIGH ANOMALY") && fmt2.Contains("2.15x") && fmt2.Contains("ELEVATED") && fmt2.Contains("1.52x"),
                "GAS.3 HIGH_ANOMALY & ELEVATED_ANOMALY render ratios/ADC and flag highAnomaly alert",
                $"high={high2}, fmt='{fmt2}'");

            // 4. Protocol report surfaces MQ-2 / MQ-135 uncertified section
            var protoJson = JObject.Parse("{\"serial\":{\"protocol\":{\"name\":\"TELEM_V6\"}},\"state\":{\"telemetry\":{\"gas_raw\":{\"mq2_present\":true,\"mq2_raw\":1840,\"mq135_present\":true,\"mq135_raw\":920,\"certified_gas_measurement\":false}}}}");
            string reportStr = VResqDashboardReport.Protocol(protoJson);
            Check(reportStr.Contains("GAS SENSORS (MQ-2 / MQ-135") && reportStr.Contains("1840") && reportStr.Contains("920") && reportStr.Contains("False"),
                "GAS.4 VResqDashboardReport.Protocol includes MQ-2/MQ-135 raw readings and uncertified flag", "");

            // 5. ADC 12-bit rail saturation (>= 4090) renders SATURATED + ADC + 3.30V warning without fake ppm
            string satJson = "{\"identity\":{\"node_uid\":\"" + uid + "\"},\"telemetry\":{\"temp_c\":30.0,\"humidity\":50.0,\"ultrasonic_cm\":40.0,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90,\"protocol_version\":6,\"cap_flags\":12,\"capabilities\":{\"mq2\":true,\"mq135\":true},\"gas_raw\":{\"mq2_present\":true,\"mq2_raw\":4095,\"mq135_present\":true,\"mq135_raw\":4095,\"certified_gas_measurement\":false}},\"analytics\":{\"gas_sensors\":{\"mq2\":{\"sensor\":\"MQ-2\",\"present\":true,\"status\":\"NOMINAL\",\"raw_adc\":4095,\"ratio_to_baseline\":1.0},\"mq135\":{\"sensor\":\"MQ-135\",\"present\":true,\"status\":\"NOMINAL\",\"raw_adc\":4095,\"ratio_to_baseline\":1.0}}},\"sensor_calibration\":{\"node_uid\":\"" + uid + "\",\"pitch_offset_deg\":1.25,\"roll_offset_deg\":-0.5,\"sea_level_hpa\":1012.4}}";
            bool okSat = client.ProcessIncomingJsonWithSource(satJson, false, "192.168.1.138", 8000, gen);
            string fmtSatFull = RescueRobotVRHUD.FormatGasSummary(client.LatestState, compact: false, out bool highSat);
            string fmtSatCompact = RescueRobotVRHUD.FormatGasSummary(client.LatestState, compact: true, out _);
            Check(okSat && !highSat &&
                  fmtSatFull.Contains("SATURATED") && fmtSatFull.Contains("4095") && fmtSatFull.Contains("3.30V") &&
                  !fmtSatFull.Contains("ppm") && fmtSatCompact.Contains("SAT 4095"),
                "GAS.5 ADC 12-bit saturation (4095) displays explicit SATURATED + 3.30V alert without fake ppm",
                $"full='{fmtSatFull}', compact='{fmtSatCompact}'");

            // 6. Sensor Calibration payload contract & VR Control Deck calibration buttons
            var calPayload = JObject.Parse(VResqClient.BuildSensorCalibrationPayload(
                zeroImuLevel: true, triggerEsp32Imu: true, zeroAltitude: false,
                triggerEsp32Bme: true, triggerEsp32I2cRecover: false,
                recalibrateGas: "both", resetOffsets: false));
            var resetPayload = JObject.Parse(VResqClient.BuildSensorCalibrationPayload(resetOffsets: true));
            var deck = root.AddComponent<VResqWebControlDeck>();
            deck.EnsureBuilt();
            var deckRootT = deck.transform.Find("VR_WebControl_Deck");
            bool hasAllCalBtns = deckRootT != null &&
                                 deckRootT.Find("WEB_CAL_IMU") != null &&
                                 deckRootT.Find("WEB_CAL_ALT") != null &&
                                 deckRootT.Find("WEB_CAL_BME") != null &&
                                 deckRootT.Find("WEB_CAL_I2C") != null &&
                                 deckRootT.Find("WEB_CAL_GAS_R0") != null &&
                                 deckRootT.Find("WEB_CAL_RESET") != null;
            Check((bool)calPayload["zero_imu_level"] &&
                  (bool)calPayload["trigger_esp32_imu"] &&
                  (bool)calPayload["trigger_esp32_bme"] &&
                  (string)calPayload["recalibrate_gas"] == "both" &&
                  calPayload["reset"] == null &&
                  (bool)resetPayload["reset"] &&
                  client.LatestState.sensor_calibration != null &&
                  Mathf.Abs(client.LatestState.sensor_calibration.pitch_offset_deg - 1.25f) < 0.01f &&
                  hasAllCalBtns,
                "CAL.1 Sensor calibration payload schema, snapshot deserialization & VR Control Deck buttons wired",
                $"cal={calPayload.ToString(Formatting.None)}, btns={hasAllCalBtns}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void RunGimbal360AndIrChecks(Action<bool, string, string> Check)
    {
        VResqNodeRegistry.Shared.Clear();
        var root = new GameObject("Gimbal_IR_Fixture");
        try
        {
            var client = root.AddComponent<VResqClient>();
            client.connectOnStart = false;
            client.autoReconnect = false;
            double now = VResqNodeRegistry.NowRealtime();
            const string uid = "vresq-node-one-secondary";

            VResqNodeRegistry.Shared.ReportDiscovery(uid, "V-ResQ Node One", 2, 0, "relay", "192.168.1.122", 8000, "udp_beacon", now);
            VResqNodeRegistry.Shared.SelectViewNode(uid, out int gen, out _);
            client.robotIp = "192.168.1.122";
            client.port = 8000;
            SetPrivateField(client, "selectedNodeUid", uid);

            // GIMBAL.1: CAP_PAN_TILT_360 (0x0080 = 128) | CAP_IR_NIGHT_VISION (0x0100 = 256) = 384
            string capJson = "{\"identity\":{\"node_uid\":\"" + uid + "\"},\"telemetry\":{\"temp_c\":32.0,\"humidity\":55.0,\"ultrasonic_cm\":80.0,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90,\"protocol_version\":6,\"cap_flags\":384,\"capabilities\":{\"pan_tilt_360\":true,\"ir_night_vision\":true}}}";
            bool okCap = client.ProcessIncomingJsonWithSource(capJson, false, "192.168.1.122", 8000, gen);
            var reg = VResqNodeRegistry.Shared.GetNode(uid);
            Check(okCap && reg != null && reg.capabilities.hasPanTilt360 && reg.capabilities.hasIrNightVision,
                "GIMBAL.1 CAP_PAN_TILT_360 (0x0080) & CAP_IR_NIGHT_VISION (0x0100) propagate to VResqNodeRegistry",
                $"pan360={reg?.capabilities.hasPanTilt360}, ir={reg?.capabilities.hasIrNightVision}");

            // GIMBAL.2: BuildGimbalJogPayload clamps velocity, guards NaN, and forces zero on stop=true
            var jogObj = JObject.Parse(VResqClient.BuildGimbalJogPayload(2.5f, -0.72f, stop: false, dtSec: 0.08f));
            var stopObj = JObject.Parse(VResqClient.BuildGimbalJogPayload(0.8f, 0.8f, stop: true));
            var nanObj = JObject.Parse(VResqClient.BuildGimbalJogPayload(float.NaN, float.PositiveInfinity, stop: false));
            Check((string)jogObj["servo_type"] == "continuous_360" &&
                  Math.Abs((double)jogObj["pan_vel"] - 1.0) < 0.01 &&
                  Math.Abs((double)jogObj["tilt_vel"] + 0.72) < 0.01 &&
                  (bool)stopObj["stop_gimbal"] && (double)stopObj["pan_vel"] == 0.0 && (double)stopObj["tilt_vel"] == 0.0 &&
                  (double)nanObj["pan_vel"] == 0.0 && (double)nanObj["tilt_vel"] == 0.0,
                "GIMBAL.2 BuildGimbalJogPayload clamps continuous_360 velocities, handles NaN, and zeroes on stop",
                $"jog={jogObj.ToString(Formatting.None)}");

            // GIMBAL.3: BuildIrNightVisionPayload validates ir_light, ir_night_enhance, and reset_gimbal_travel
            var irOn = JObject.Parse(VResqClient.BuildIrNightVisionPayload("on", true, resetTravel: true));
            var irBad = JObject.Parse(VResqClient.BuildIrNightVisionPayload("invalid_mode", false, resetTravel: false));
            Check((string)irOn["ir_light"] == "on" && (bool)irOn["ir_night_enhance"] && (bool)irOn["reset_gimbal_travel"] &&
                  (string)irBad["ir_light"] == "off" && !(bool)irBad["ir_night_enhance"],
                "GIMBAL.3 BuildIrNightVisionPayload sanitizes 3W IR light modes and CLAHE enhance toggle",
                $"irOn={irOn.ToString(Formatting.None)}");

            // GIMBAL.4: Unified IR System ON/OFF/AUTO payload & live state.ir deserialization
            var irAutoWs = JObject.Parse(VResqClient.BuildIrSystemControlPayload("auto", "green_nvg", autoCoupleEnhance: false, includeWsType: true, dayVisionMode: "natural_vivid"));
            var irSanitized = JObject.Parse(VResqClient.BuildIrSystemControlPayload("BOGUS", "BOGUS_VIS", autoCoupleEnhance: true, includeWsType: false, dayVisionMode: "BOGUS_DAY"));
            string irStateJson = "{\"identity\":{\"node_uid\":\"" + uid + "\"},\"ir\":{\"ir_system_mode\":\"auto\",\"ir_light\":\"auto\",\"ir_light_active\":true,\"ir_night_enhance\":true,\"ir_vision_mode\":\"green_nvg\",\"day_vision_mode\":\"natural_vivid\",\"natural_vivid_enabled\":true,\"natural_vivid_active\":false,\"mean_luma\":24.5,\"ir_continuous_on_s\":42.0,\"ir_thermal_warning\":false,\"esp32_ir_supported\":true},\"telemetry\":{\"temp_c\":32.0,\"humidity\":55.0,\"ultrasonic_cm\":80.0,\"pitch_deg\":0,\"roll_deg\":0,\"yaw_deg\":0,\"servo_deg\":90}}";
            bool okIrState = client.ProcessIncomingJsonWithSource(irStateJson, false, "192.168.1.122", 8000, gen);
            Check(okIrState &&
                  (string)irAutoWs["type"] == "ir_control" &&
                  (string)irAutoWs["mode"] == "auto" &&
                  (string)irAutoWs["ir_vision_mode"] == "green_nvg" &&
                  (string)irAutoWs["day_vision_mode"] == "natural_vivid" &&
                  !(bool)irAutoWs["auto_couple_enhance"] &&
                  (string)irSanitized["mode"] == "off" &&
                  (string)irSanitized["ir_vision_mode"] == "off" &&
                  (string)irSanitized["day_vision_mode"] == "off" &&
                  client.LatestState.ir != null &&
                  client.LatestState.ir.ir_system_mode == "auto" &&
                  client.LatestState.ir.ir_light_active &&
                  client.LatestState.ir.ir_vision_mode == "green_nvg" &&
                  client.LatestState.ir.day_vision_mode == "natural_vivid" &&
                  client.LatestState.ir.natural_vivid_enabled &&
                  !client.LatestState.ir.natural_vivid_active &&
                  Mathf.Abs(client.LatestState.ir.mean_luma - 24.5f) < 0.2f,
                "GIMBAL.4 Unified IR System ON/OFF/AUTO + Natural Vivid day color payload & telemetry roundtrip",
                $"irMode={client.LatestState.ir?.ir_system_mode}, day={client.LatestState.ir?.day_vision_mode}, active={client.LatestState.ir?.ir_light_active}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field == null) throw new MissingFieldException(target.GetType().Name, fieldName);
        field.SetValue(target, value);
    }
}
