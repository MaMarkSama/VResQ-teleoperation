using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using VResQ.Control;
using VResQ.Core;
using VResQ.SwarmCommandCenter.Networking;
using VResQ.Video;

/// <summary>
/// Phase P1 Automated Verification Suite:
/// Canonical UID-keyed Node Registry, 6-state lifecycle, DHCP IP migration,
/// duplicate-UID conflict lockout (no silent merge), IP reassignment identity_mismatch fencing,
/// stale-generation packet/ACK/frame fencing, strict role separation, and explicit capabilities.
/// Also preserves existing VResqRegressionChecks (including UpdateVR20 VResqOperationsChecks).
/// </summary>
public static class VResqP1NodeRegistryTests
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
        public string suite = "VResQ_P1_NodeRegistry_Fencing";
        public string timestamp_utc;
        public int total;
        public int passed;
        public int failed;
        public List<CheckResult> results = new List<CheckResult>();
    }

    private const string NodeZeroUid = "vresq-node-zero-primary";
    private const string NodeOneUid = "vresq-node-one-secondary";
    private const string NodeTwoUid = "vresq-node-two-scout";

    [MenuItem("V-ResQ/Run P1 Node Registry & Fencing Tests")]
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
                Debug.Log("[P1_TEST] PASS: " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            }
            else
            {
                report.failed++;
                report.results.Add(new CheckResult { name = name, passed = false, detail = detail });
                Debug.LogError("[P1_TEST] FAIL: " + name + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            }
        }

        try
        {
            RunRegistryUnitScenarios(Check);
            RunComponentIntegrationScenarios(Check);
        }
        catch (Exception ex)
        {
            Check(false, "Unhandled exception during P1 test suite", ex.ToString());
        }
        finally
        {
            VResqNodeRegistry.Shared.Clear();
        }

        // Preserve existing regression suite (including UpdateVR20 VResqOperationsChecks)
        try
        {
            VResqRegressionChecks.VerifyScene();
            Check(true, "Existing VResqRegressionChecks.VerifyScene() + VResqOperationsChecks preserved");
        }
        catch (Exception ex)
        {
            Check(false, "Existing VResqRegressionChecks.VerifyScene() regression", ex.Message);
        }
        finally
        {
            VResqNodeRegistry.Shared.Clear();
        }

        string outPath = Path.Combine(Application.dataPath, "..", "Logs", "p1_node_registry_results.json");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, JsonConvert.SerializeObject(report, Formatting.Indented));
        Debug.Log($"[P1_TEST] SUMMARY: {report.passed}/{report.total} passed, {report.failed} failed -> {outPath}");

        if (report.failed > 0)
        {
            throw new InvalidOperationException($"VResqP1NodeRegistryTests failed ({report.failed}/{report.total} failures). See {outPath}");
        }
    }

    private static void RunRegistryUnitScenarios(Action<bool, string, string> Check)
    {
        var reg = new VResqNodeRegistry();
        double t = 100.0;

        // 1. 3-node canonical fleet registration (distinct UIDs, initial state Discovered, capabilities unknown)
        bool r0 = reg.ReportDiscovery(NodeZeroUid, "HD Camera Encoder Level5 Zero", 1, 0, "t2-dashboard", "192.168.1.138", 8000, "udp_beacon", t);
        bool r1 = reg.ReportDiscovery(NodeOneUid, "Node One Follower", 2, 0, "t2-follower", "192.168.1.122", 8000, "mdns", t);
        bool r2 = reg.ReportDiscovery(NodeTwoUid, "Node Two Scout", 3, 0, "t2-scout", "192.168.1.149", 8000, "subnet_sweep", t);
        Check(r0 && r1 && r2 && reg.Count == 3,
            "P1.1 Three canonical fleet nodes registered by node_uid",
            $"count={reg.Count}");

        var n0 = reg.GetNode(NodeZeroUid);
        Check(n0 != null && n0.state == VResqNodeState.Discovered && !n0.capabilities.known && !n0.capabilities.hasCamera && !n0.capabilities.hasEncoders,
            "P1.2 Unverified node starts Discovered with capabilities unknown (never guessed from name)",
            $"state={n0?.state}, capKnown={n0?.capabilities.known}, hasCam={n0?.capabilities.hasCamera}");

        // 2. Explicit view selection (view-only, does not acquire control or change coordinator)
        reg.SetVerifiedCoordinator(NodeZeroUid);
        bool viewOk = reg.SelectViewNode(NodeZeroUid, out int genAfterView, out string viewReason);
        Check(viewOk && reg.ViewNodeUid == NodeZeroUid && string.IsNullOrEmpty(reg.ControlNodeUid) &&
              reg.CoordinatorUid == NodeZeroUid && n0.state == VResqNodeState.Verifying,
            "P1.3 SelectViewNode enters Verifying view-only without acquiring control_node_uid",
            $"gen={genAfterView}, reason={viewReason}, state={n0.state}");

        // Cannot ARM before read-only identity verification
        Check(!reg.CanArmControl(NodeZeroUid, t, out string preVerifyBlock) && preVerifyBlock == "identity_not_verified",
            "P1.4 ARM blocked before read-only identity verification",
            $"block={preVerifyBlock}");

        // 3. Read-only identity verification -> Connected (view-only) with explicit capabilities
        var explicitCaps = new VResqNodeCapabilities
        {
            hasCamera = false,
            hasEncoders = false,
            hasEsp32 = true,
            hasBme280 = true,
            hasMpu6050 = true,
            hasLevel5 = true,
            protocolVersion = 6
        };
        bool verified = reg.VerifyReadOnlyIdentity(NodeZeroUid, "192.168.1.138", 8000, NodeZeroUid, genAfterView, t + 0.5, explicitCaps, out string verifyReason);
        Check(verified && n0.state == VResqNodeState.Connected && n0.IsIdentityVerified &&
              n0.capabilities.known && !n0.capabilities.hasCamera && n0.capabilities.hasEsp32 &&
              string.IsNullOrEmpty(reg.ControlNodeUid),
            "P1.5 VerifyReadOnlyIdentity transitions to Connected (view-only) with explicit capabilities",
            $"reason={verifyReason}, hasCam={n0.capabilities.hasCamera}, hasEsp32={n0.capabilities.hasEsp32}");

        // Still cannot ARM until backend grants control lease
        Check(!reg.CanArmControl(NodeZeroUid, t + 0.6, out string noLeaseBlock) && noLeaseBlock == "no_backend_control_lease",
            "P1.6 ARM blocked while view-only without backend control lease",
            $"block={noLeaseBlock}");

        // Grant backend control lease -> ARM permitted
        bool leaseGranted = reg.GrantBackendControlLease(NodeZeroUid, out string leaseErr);
        Check(leaseGranted && reg.ControlNodeUid == NodeZeroUid && reg.CanArmControl(NodeZeroUid, t + 0.7, out _),
            "P1.7 Backend control lease enables ARM only on verified active viewed node",
            $"control={reg.ControlNodeUid}, err={leaseErr}");

        // 4. Stale & Offline freshness transitions revoke control lease
        reg.EvaluateFreshness(t + 5.0); // > 3.5s StaleTelemetrySeconds
        bool canArmStale = reg.CanArmControl(NodeZeroUid, t + 5.0, out string staleBlock);
        Check(n0.state == VResqNodeState.Stale && string.IsNullOrEmpty(reg.ControlNodeUid) &&
              !canArmStale && staleBlock == "node_stale",
            "P1.8 Stale telemetry transitions node to Stale, revokes control lease, and blocks ARM",
            $"state={n0.state}, block={staleBlock}");

        reg.EvaluateFreshness(t + 12.0); // > 10.0s OfflineTimeoutSeconds
        bool canArmOffline = reg.CanArmControl(NodeZeroUid, t + 12.0, out string offlineBlock);
        Check(n0.state == VResqNodeState.Offline && !canArmOffline && offlineBlock == "node_offline",
            "P1.9 Offline timeout transitions node to Offline and blocks ARM",
            $"state={n0.state}, block={offlineBlock}");

        // 5. Legitimate DHCP IP change after Offline (192.168.1.138 -> 172.20.10.4)
        int genBeforeDhcp = reg.ActiveEndpointGeneration;
        bool dhcpAccepted = reg.ReportDiscovery(NodeZeroUid, "Node Zero", 1, 0, "t2-dashboard", "172.20.10.4", 8000, "udp_beacon", t + 13.0);
        Check(dhcpAccepted && reg.Count == 3 && n0.host == "172.20.10.4" && n0.dhcpChangeCount == 1 &&
              n0.state == VResqNodeState.Verifying && !n0.IsIdentityVerified &&
              reg.ActiveEndpointGeneration > genBeforeDhcp && string.IsNullOrEmpty(reg.ControlNodeUid),
            "P1.10 DHCP IP change preserves single node_uid, bumps generation, revokes lease, requires re-verify",
            $"host={n0.host}, dhcpChanges={n0.dhcpChangeCount}, gen={genBeforeDhcp}->{reg.ActiveEndpointGeneration}");

        // Late packet from old IP / old generation is fenced out
        int dropsBefore = reg.FencedDropCount;
        bool staleAccepted = reg.AcceptIncomingSource("192.168.1.138", 8000, NodeZeroUid, genBeforeDhcp, t + 13.1, out string staleReason);
        Check(!staleAccepted && staleReason == "stale_generation" && reg.FencedDropCount == dropsBefore + 1,
            "P1.11 Late packet from pre-DHCP generation is strictly fenced out",
            $"reason={staleReason}, drops={reg.FencedDropCount}");

        // Re-verify at new DHCP IP and re-acquire lease
        int genAfterDhcp = reg.ActiveEndpointGeneration;
        bool reVerified = reg.VerifyReadOnlyIdentity(NodeZeroUid, "172.20.10.4", 8000, NodeZeroUid, genAfterDhcp, t + 13.2, explicitCaps, out _);
        bool reLeased = reg.GrantBackendControlLease(NodeZeroUid, out _);
        Check(reVerified && reLeased && n0.state == VResqNodeState.Connected && reg.ControlNodeUid == NodeZeroUid,
            "P1.12 Re-verification on new DHCP IP restores Connected state and permits new control lease",
            $"host={n0.host}, gen={genAfterDhcp}");

        // 6. Duplicate UID conflict (two active hosts concurrently advertise NodeZeroUid -> NO silent merge)
        int genBeforeConflict = reg.ActiveEndpointGeneration;
        bool conflictEventFired = false;
        reg.OnConflictDetected += (_, __) => conflictEventFired = true;
        bool dupMerged = reg.ReportDiscovery(NodeZeroUid, "Impostor Zero", 1, 0, "t2-dashboard", "172.20.10.99", 8000, "udp_beacon", t + 14.0);
        bool canArmConflict = reg.CanArmControl(NodeZeroUid, t + 14.1, out string conflictBlock);
        Check(!dupMerged && conflictEventFired && n0.hasDuplicateUidConflict &&
              n0.host == "172.20.10.4" && n0.conflictingEndpoint == "172.20.10.99:8000" &&
              string.IsNullOrEmpty(reg.ControlNodeUid) && reg.ActiveEndpointGeneration > genBeforeConflict &&
              !canArmConflict && conflictBlock == "duplicate_uid_conflict",
            "P1.13 Concurrent duplicate UID blocks silent merge, revokes control lease, and locks out ARM",
            $"host={n0.host}, conflict={n0.conflictingEndpoint}, block={conflictBlock}");

        // Explicit operator conflict resolution clears conflict -> Verifying -> Connected
        bool resolved = reg.ResolveDuplicateUidConflict(NodeZeroUid, "172.20.10.4", 8000, t + 15.0);
        bool verifiedAfterResolve = reg.VerifyReadOnlyIdentity(NodeZeroUid, "172.20.10.4", 8000, NodeZeroUid, reg.ActiveEndpointGeneration, t + 15.1, explicitCaps, out _);
        Check(resolved && verifiedAfterResolve && !n0.hasDuplicateUidConflict && n0.state == VResqNodeState.Connected,
            "P1.14 Explicit conflict resolution transitions through Verifying back to Connected",
            $"state={n0.state}");

        // 7. Old IP reassigned to a different robot (IdentityMismatch!)
        reg.GrantBackendControlLease(NodeZeroUid, out _);
        int genBeforeMismatch = reg.ActiveEndpointGeneration;
        bool mismatchEventFired = false;
        reg.OnIdentityMismatch += (_, __) => mismatchEventFired = true;
        bool acceptedWrongRobot = reg.AcceptIncomingSource("172.20.10.4", 8000, NodeTwoUid, genBeforeMismatch, t + 16.0, out string mismatchReason);
        bool canArmMismatch = reg.CanArmControl(NodeZeroUid, t + 16.1, out string mismatchBlock);
        Check(!acceptedWrongRobot && mismatchReason == "identity_mismatch" && mismatchEventFired &&
              n0.state == VResqNodeState.IdentityMismatch && n0.mismatchedReportedUid == NodeTwoUid &&
              string.IsNullOrEmpty(reg.ControlNodeUid) && reg.ActiveEndpointGeneration > genBeforeMismatch &&
              !canArmMismatch && mismatchBlock == "identity_mismatch",
            "P1.15 IP reassigned to another robot triggers IdentityMismatch, fences data, revokes lease, blocks ARM",
            $"reported={n0.mismatchedReportedUid}, block={mismatchBlock}");

        // 8. Role separation: switching ViewNodeUid from Zero -> Two keeps CoordinatorUid == Zero & revokes control
        reg.MarkNodeDisconnected(NodeZeroUid, "reset_for_role_test");
        reg.ReportDiscovery(NodeZeroUid, "Node Zero", 1, 0, "t2-dashboard", "172.20.10.10", 8000, "udp_beacon", t + 20.0);
        reg.SelectViewNode(NodeZeroUid, out int g0, out _);
        reg.VerifyReadOnlyIdentity(NodeZeroUid, "172.20.10.10", 8000, NodeZeroUid, g0, t + 20.1, explicitCaps, out _);
        reg.GrantBackendControlLease(NodeZeroUid, out _);
        reg.SelectViewNode(NodeTwoUid, out int g2, out _);
        Check(reg.ViewNodeUid == NodeTwoUid && string.IsNullOrEmpty(reg.ControlNodeUid) && reg.CoordinatorUid == NodeZeroUid && g2 > g0,
            "P1.16 Switching view_node_uid revokes control_node_uid and preserves coordinator_uid",
            $"view={reg.ViewNodeUid}, control='{reg.ControlNodeUid}', coord={reg.CoordinatorUid}");

        // 9. MarkAllOffline (network switch Wi-Fi -> Hotspot) enables rapid DHCP migration without false duplicate conflict
        reg.VerifyReadOnlyIdentity(NodeTwoUid, "192.168.1.149", 8000, NodeTwoUid, g2, t + 20.2, explicitCaps, out _);
        reg.MarkAllOffline("wifi_to_hotspot");
        bool fastHotspotMove = reg.ReportDiscovery(NodeTwoUid, "Node Two Scout", 3, 0, "t2-scout", "172.20.10.22", 8000, "udp_beacon", t + 21.0);
        var n2 = reg.GetNode(NodeTwoUid);
        Check(fastHotspotMove && !n2.hasDuplicateUidConflict && n2.host == "172.20.10.22" && n2.state == VResqNodeState.Verifying,
            "P1.17 Network switch MarkAllOffline avoids false duplicate-UID conflict on rapid hotspot migration",
            $"host={n2.host}, conflict={n2.hasDuplicateUidConflict}, state={n2.state}");
    }

    private static void RunComponentIntegrationScenarios(Action<bool, string, string> Check)
    {
        VResqNodeRegistry.Shared.Clear();
        var root = new GameObject("P1_Integration_Fixture");
        try
        {
            var client = root.AddComponent<VResqClient>();
            client.connectOnStart = false;
            client.autoReconnect = false;
            var teleop = root.AddComponent<VResqTeleopController>();
            var camera = root.AddComponent<VResqCameraReceiver>();
            var connMgr = root.AddComponent<VResqConnectionManager>();
            connMgr.legacyTeleopClient = client;
            connMgr.legacyCameraReceiver = camera;

            double now = VResqNodeRegistry.NowRealtime();
            VResqNodeRegistry.Shared.ReportDiscovery(NodeZeroUid, "Node Zero", 1, 0, "t2-dashboard", "172.20.10.4", 8000, "udp_beacon", now);
            VResqNodeRegistry.Shared.ReportDiscovery(NodeTwoUid, "Node Two", 3, 0, "t2-scout", "172.20.10.14", 8000, "udp_beacon", now);
            VResqNodeRegistry.Shared.SelectViewNode(NodeZeroUid, out int gen1, out _);
            client.robotIp = "172.20.10.4";
            client.port = 8000;
            SetPrivateField(client, "selectedNodeUid", NodeZeroUid);

            // 1. Valid state JSON verifies identity & populates explicit capabilities
            string validZeroJson = "{\"identity\":{\"node_uid\":\"" + NodeZeroUid + "\",\"node_name\":\"Node Zero\",\"robot_id\":1,\"role\":\"t2-dashboard\"},\"camera_ready\":true,\"esp32_online\":true,\"motion_authorized\":true,\"telemetry\":{\"temp_c\":30.5,\"humidity\":50.0,\"ultrasonic_cm\":85.0,\"pitch_deg\":0.2,\"roll_deg\":-0.1,\"yaw_deg\":12.0,\"servo_deg\":90,\"encoder_enabled\":false,\"sensors\":{\"bme280\":true,\"mpu6050\":true,\"ultrasonic\":true,\"oled\":true}}}";
            bool acceptedValid = client.ProcessIncomingJsonWithSource(validZeroJson, false, "172.20.10.4", 8000, gen1);
            var n0 = VResqNodeRegistry.Shared.GetNode(NodeZeroUid);
            Check(acceptedValid && n0.state == VResqNodeState.Connected && n0.capabilities.hasCamera && !n0.capabilities.hasEncoders,
                "P1.18 VResqClient verifies read-only identity & explicit capabilities from /api/state JSON",
                $"state={n0.state}, hasCam={n0.capabilities.hasCamera}, hasEnc={n0.capabilities.hasEncoders}");

            // 2. Stale-generation state snapshot & ACK are dropped by VResqClient
            string retainedRaw = client.LastRawState;
            bool rejectedStaleState = !client.ProcessIncomingJsonWithSource(validZeroJson, false, "172.20.10.4", 8000, gen1 - 1);
            bool fencedAck = client.HandleCommandAckFromSource("{\"type\":\"command_ack\",\"scope\":\"jetson\",\"sequence\":99,\"accepted\":true,\"reason\":\"stale\"}", "172.20.10.4", 8000, gen1 - 1);
            Check(rejectedStaleState && client.LastRawState == retainedRaw && fencedAck && client.LastCommandAck.Contains("Fenced ACK"),
                "P1.19 VResqClient fences stale-generation telemetry snapshots and command ACKs",
                $"err={client.LastTelemetryError}, ack={client.LastCommandAck}");

            // 3. Camera receiver fences mismatched-UID & stale-generation frames
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            byte[] jpeg = tex.EncodeToJPG();
            UnityEngine.Object.DestroyImmediate(tex);
            string wrongRobotMeta = "{\"schema_version\":1,\"robot_id\":\"3\",\"camera_id\":\"front\",\"source_session_id\":\"s-mismatch\",\"frame_id\":\"f-1\",\"sequence\":1,\"capture_timestamp_ns\":9999,\"valid\":true,\"telemetry\":{\"identity\":{\"node_uid\":\"" + NodeTwoUid + "\"},\"telemetry\":{\"temp_c\":28}}}";
            SetPrivateField(camera, "_streamRegistryGeneration", gen1);
            SetPrivateField(camera, "_preferredPort", 8000);
            SetPrivateField(camera, "_latestFrameBytes", jpeg);
            SetPrivateField(camera, "_latestMetadataJson", wrongRobotMeta);
            SetPrivateField(camera, "_latestSourceIp", "172.20.10.4");
            SetPrivateField(camera, "_hasNewFrame", true);
            bool camRejectedMismatch = !camera.PumpFrameUpdate() &&
                                       camera.RejectedFrames >= 1 &&
                                       camera.LastDataError.Contains("identity_mismatch") &&
                                       n0.state == VResqNodeState.IdentityMismatch;
            Check(camRejectedMismatch,
                "P1.20 VResqCameraReceiver fences frames when old IP responds with a different node_uid",
                $"rejected={camera.RejectedFrames}, err={camera.LastDataError}, nodeState={n0.state}");

            // 4. Teleop ARM & drive blocked during IdentityMismatch
            SetPrivateField(client, "_authenticated", true);
            teleop.SetDriveArmed(true);
            Check(!teleop.DriveArmed && teleop.DriveStatus.Contains("identity_mismatch"),
                "P1.21 VResqTeleopController blocks ARM on IdentityMismatch",
                $"armed={teleop.DriveArmed}, status={teleop.DriveStatus}");

            // 5. Duplicate UID blocks VResqAutoDiscovery.MergeEndpoint AND VResqConnectionManager.ConnectManualEndpoint
            VResqNodeRegistry.Shared.ResolveDuplicateUidConflict(NodeZeroUid, "172.20.10.4", 8000, VResqNodeRegistry.NowRealtime());
            VResqNodeRegistry.Shared.VerifyReadOnlyIdentity(NodeZeroUid, "172.20.10.4", 8000, NodeZeroUid, VResqNodeRegistry.Shared.ActiveEndpointGeneration, VResqNodeRegistry.NowRealtime(), null, out _);
            var endpoints = new List<RobotNodeEndpoint>
            {
                new RobotNodeEndpoint { nodeUid = NodeZeroUid, displayName = "Node Zero", ipAddress = "172.20.10.4", port = 8000, isOnline = true }
            };
            VResqNodeRegistry.Shared.ReportDiscovery(NodeZeroUid, "Rogue Duplicate", 1, 0, "t2-dashboard", "172.20.10.88", 8000, "udp_beacon", VResqNodeRegistry.NowRealtime());
            VResqAutoDiscovery.MergeEndpoint(endpoints, new DiscoveredRobot { nodeUid = NodeZeroUid, nodeName = "Rogue Duplicate", ipAddress = "172.20.10.88", port = 8000 });
            bool connBlocked = !connMgr.ConnectManualEndpoint("172.20.10.88:8000", NodeZeroUid, false, out string connErr);
            Check(endpoints.Count == 1 && endpoints[0].ipAddress == "172.20.10.4" &&
                  connBlocked && connMgr.CurrentState == ConnectionState.QUARANTINED && connErr.Contains("Duplicate UID"),
                "P1.22 Duplicate UID conflict blocks VResqAutoDiscovery.MergeEndpoint silent overwrite & ConnectionManager",
                $"endpointIp={endpoints[0].ipAddress}, connState={connMgr.CurrentState}");

            // 6. Teleop ARM also blocked during Duplicate UID conflict
            teleop.SetDriveArmed(true);
            Check(!teleop.DriveArmed && teleop.DriveStatus.Contains("duplicate_uid_conflict"),
                "P1.23 VResqTeleopController blocks ARM on duplicate_uid_conflict",
                $"armed={teleop.DriveArmed}, status={teleop.DriveStatus}");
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
