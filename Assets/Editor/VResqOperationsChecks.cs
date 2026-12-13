using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VResQ.Core;
using VResQ.Video;

public static class VResqOperationsChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Debug.Log("[VRESQ_OPERATIONS_CHECK] PASS " + name);
    }

    public static void Run(RescueRobotVRHUD hud)
    {
        var view = hud.GetComponent<VResqOperationsPanel>();
        Check(view != null && view.tabs.Length == 7 && view.commandRig != null, "Seven HUD tabs include the embedded Command Center");
        typeof(VResqOperationsPanel).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, null);
        var controls = view.controlsPanel.GetComponent<VResQ.Control.VResqControlPanel>();
        typeof(VResQ.Control.VResqControlPanel).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controls, null);
        var hidden = view.liveSections.FirstOrDefault(section => !section.activeSelf);
        var shell = UnityEngine.Object.FindFirstObjectByType<VResQ.SwarmCommandCenter.UnifiedOperationShellController>();
        if (shell != null)
        {
            shell.legacyVrHud = hud;
            shell.DockToOperationsHud();
        }
        view.tabs[6].onClick.Invoke();
        Check(view.ActiveTab == "Command" && view.commandRig.activeInHierarchy && !view.scroll.viewport.gameObject.activeSelf,
            "Command shares the HUD without overlapping the Operations payload");
        var command = view.commandRig.GetComponentInChildren<VResQ.SwarmCommandCenter.SwarmCommandCenterUI>();
        Check(command != null, "Embedded Command Center UI is active");
        if (shell != null)
        {
            Check(command.apiClient == shell.apiClient && command.fleetStore == shell.fleetStore &&
                command.modeManager == shell.modeManager, "Command and V3 share the same Fleet, API and Mode services");
            Check(shell.layoutManager.unifiedCanvasRoot.parent == hud.transform &&
                shell.layoutManager.unifiedCanvasRoot.localRotation == Quaternion.identity,
                "V3 navigation moves and rotates with the same HUD");
            shell.SelectTab(VResQ.SwarmCommandCenter.UnifiedOperationTab.Swarm);
            Check(view.ActiveTab == "Command", "V3 Swarm opens the embedded Command page");
            Check(shell.layoutManager.tacticalTableRoot == null || !shell.layoutManager.tacticalTableRoot.activeSelf,
                "The tactical table does not cover the embedded controls");
            Check(!shell.layoutManager.unifiedCanvasRoot.gameObject.activeInHierarchy,
                "The floating V3 Canvas cannot render or capture clicks over Swarm");
        }
        typeof(VResQ.SwarmCommandCenter.SwarmCommandCenterUI).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(command, null);
        var replay = command.transform.Find("Mode_REPLAY_MODE").GetComponent<Button>();
        replay.onClick.Invoke();
        Check(command.modeManager.IsReadOnlyMode && !command.modeManager.AllowsPhysicalTransport, "Serialized Command Center buttons are wired on startup");
        var ack = new VResQ.SwarmCommandCenter.CommandAckRecord();
        VResQ.SwarmCommandCenter.VResqSwarmApiClient.ApplyCommandResponse(ack, "{\"ok\":false,\"reason\":\"blocked\"}");
        Check(ack.state == VResQ.SwarmCommandCenter.CommandAckState.Rejected, "HTTP success with rejected body is not an accepted command");
        command.RenderCurrentSection();
        Check(command.mainContentText.text.Contains("FLEET") && command.mainContentText.text.Contains("MISSION"), "Command overview includes fleet and mission status");
        Check(!command.transform.Find("AllocateTasks").GetComponent<Button>().interactable, "Replay cannot allocate tasks to a physical coordinator");
        CaptureAndCheck(hud, "Command");
        var commandBar = view.commandFrame.transform;
        Check(commandBar.Find("Live") != null && commandBar.Find("Nodes") != null, "Command has Live and Nodes shortcuts beside Back");
        commandBar.Find("Nodes").GetComponent<Button>().onClick.Invoke();
        Check(view.ActiveTab == "Swarm" && view.swarmTools.activeInHierarchy && !view.commandRig.activeSelf,
            "Nodes opens the discovery and connect controls without overlap");
        view.Show("Command");
        commandBar.Find("Live").GetComponent<Button>().onClick.Invoke();
        Check(view.ActiveTab == "Live", "Live shortcut returns directly to the cockpit");
        view.Show("Command");
        view.backToOperationsButton.onClick.Invoke();
        Check(view.ActiveTab == "Live" && !view.commandFrame.activeSelf, "Back restores the Live Operations frame");
        if (shell != null)
            Check(shell.layoutManager.unifiedCanvasRoot.gameObject.activeInHierarchy &&
                !shell.layoutManager.unifiedDrawerPanel.activeSelf, "Back restores V3 navigation without reopening a floating drawer");
        Check(!view.commandRig.activeSelf, "Leaving Command hides and deactivates the embedded rig");
        view.Show("Protocol");
        view.Show("Command");
        view.Show("Command");
        view.backToOperationsButton.onClick.Invoke();
        Check(view.ActiveTab == "Protocol", "Repeated entry keeps the original Operations tab as the back destination");
        if (shell != null)
        {
            foreach (VResQ.SwarmCommandCenter.UnifiedOperationTab tab in Enum.GetValues(typeof(VResQ.SwarmCommandCenter.UnifiedOperationTab)))
            {
                shell.SelectTab(tab);
                string expected = tab.ToString() switch
                {
                    "Swarm" => "Command",
                    "Live" or "Telemetry" or "Protocol" or "System" or "Controls" => tab.ToString(),
                    _ => "Workspace"
                };
                Check(view.ActiveTab == expected && !shell.layoutManager.unifiedDrawerPanel.activeSelf,
                    tab + " has a single content surface");
            }
            shell.SelectTab(VResQ.SwarmCommandCenter.UnifiedOperationTab.Mission);
            shell.SelectTab(VResQ.SwarmCommandCenter.UnifiedOperationTab.Swarm);
            view.backToOperationsButton.onClick.Invoke();
            Check(view.ActiveTab == "Workspace" && shell.ActiveTab == VResQ.SwarmCommandCenter.UnifiedOperationTab.Mission,
                "Command Back restores the exact workspace report");
            shell.SelectLayout(VResQ.SwarmCommandCenter.OperationLayoutMode.HYBRID_LAYOUT);
            Check(view.body.text.Contains("Draft Tasks") && !shell.layoutManager.unifiedDrawerPanel.activeSelf &&
                !shell.layoutManager.tacticalTableRoot.activeSelf, "Layout change cannot reopen a floating drawer or table");
            CaptureAndCheck(hud, "Workspace");
            shell.ToggleTacticalMap();
            Check(view.ActiveTab == "Table" && !view.panel.activeSelf && shell.layoutManager.tacticalTableRoot.activeSelf,
                "Tactical map has exclusive content and no report over it");
            shell.ToggleTacticalMap();
            Check(view.ActiveTab == "Workspace" && !shell.layoutManager.tacticalTableRoot.activeSelf,
                "Closing the map restores the previous workspace page");
            shell.SelectTab(VResQ.SwarmCommandCenter.UnifiedOperationTab.Live);
        }
        var discovered = new List<RobotNodeEndpoint>();
        VResqAutoDiscovery.MergeEndpoint(discovered, new DiscoveredRobot { nodeUid = "node-fixture", ipAddress = "192.0.2.17", port = 8000 });
        VResqAutoDiscovery.MergeEndpoint(discovered, new DiscoveredRobot { nodeUid = "node-fixture", ipAddress = "192.0.2.29", port = 8000 });
        Check(discovered.Count == 1 && discovered[0].ipAddress == "192.0.2.29", "Same node UID can change IP without duplicating the fleet entry");
        foreach (string page in new[] { "Live", "Telemetry", "Protocol", "Swarm", "System", "Controls" })
        {
            view.Show(page);
            if (page == "Controls")
            {
                Check(controls.backToLive != null, "Controls page exposes direct Return to Live button");
                if (shell != null)
                    Check(shell.layoutManager.unifiedCanvasRoot.gameObject.activeInHierarchy, "Controls page keeps V3 navigation visible");
            }
            if (page != "Live" && page != "Controls")
            {
                view.ApplyPayload("{\"fixture_only\":true,\"unknown_nested_field\":{\"retained\":123},\"protocol\":{\"name\":\"TEST FIXTURE\"},\"traffic\":{\"tx_frames\":42,\"rx_frames\":40},\"integrity\":{\"crc_checked\":40,\"crc_errors\":0},\"latency\":{\"telemetry_age_ms\":12}}");
                if (page == "Swarm")
                {
                    var fixture = JObject.Parse(view.LastPayload);
                    fixture["swarm_summary"] = JObject.Parse("{\"alive_nodes\":2,\"total_nodes\":2,\"leader_name\":\"TEST FIXTURE\",\"version_synced\":true,\"formation\":\"relay_chain\"}");
                    fixture["nodes"] = JArray.Parse("[{\"node_name\":\"Fixture scout\",\"node_uid\":\"fixture-scout\",\"ip\":\"192.0.2.1\",\"port\":8000,\"hw_mode\":\"UNITY-SIM\",\"state\":\"ALIVE\"}]");
                    fixture["_map"] = JObject.Parse("{\"arena_bounds\":{\"min_x\":-180,\"max_x\":180,\"min_y\":-180,\"max_y\":180},\"robots\":[{\"pose\":{\"x\":-80,\"y\":-60},\"hw_mode\":\"UNITY-SIM\"},{\"pose\":{\"x\":90,\"y\":70},\"hw_mode\":\"UNITY-SIM\"}],\"arena_walls\":[{\"x1\":-100,\"y1\":-100,\"x2\":-100,\"y2\":100}]}");
                    fixture["_timeline"] = JObject.Parse("{\"events\":[{\"type\":\"fixture_test_only\",\"message\":\"No hardware commands issued\"}]}");
                    view.ApplyPayload(fixture.ToString());
                }
                view.SetRawView(true);
                Check(view.LastPayload.Contains("unknown_nested_field") && view.body.text.Contains("123"), page + " preserves all received fields");
                view.SetRawView(false);
            }
            CaptureAndCheck(hud, page);
            if (page == "Swarm")
            {
                var mesh = view.swarmPlot.canvasRenderer.GetMesh();
                Check(mesh != null && mesh.vertexCount > 0, "Swarm server-pose fixture renders visible geometry");
            }
        }
        controls.backToLive.onClick.Invoke();
        Check(view.ActiveTab == "Live", "Controls Return to Live button switches back to Live even while disarmed");
        view.Show("Live");
        Check(hidden == null || !hidden.activeSelf, "Page navigation preserves hidden Live sections");
        view.Show("Telemetry");
        view.ApplyPayload("{\"retained_on_error\":true}");
        string retained = view.LastPayload;
        bool rejected = false;
        try { view.ApplyPayload("{broken"); } catch (Newtonsoft.Json.JsonException) { rejected = true; }
        Check(rejected && view.LastPayload == retained, "Malformed payload does not replace valid data");
        var longPayload = new JObject();
        for (int i = 0; i < 120; i++) longPayload["field_" + i] = i;
        view.ApplyPayload(longPayload.ToString());
        Canvas.ForceUpdateCanvases();
        view.scroll.verticalNormalizedPosition = 1;
        view.ScrollPage(-1);
        Check(view.scroll.verticalNormalizedPosition < 1 && view.body.text.Contains("field_119"), "Long payload stays complete and page navigation scrolls");
        var instrument = hud.GetComponentInChildren<VResqAttitudeDisplay>(true);
        Check(instrument != null, "Attitude display is wired");
        instrument.Render(new TelemetryData { pitch_deg = 0, roll_deg = 0, yaw_deg = 0 }, true, 1);
        Check(instrument.pitchLabel.text.Contains("0"), "Zero-degree IMU reading is retained");
        instrument.Render(null, false, 1);
        Check(instrument.stateLabel.text.Contains("UNAVAILABLE"), "Missing IMU data is explicit");
        instrument.Render(new TelemetryData { pitch_deg = float.NaN }, true, 1);
        Check(instrument.stateLabel.text.Contains("UNAVAILABLE"), "Non-finite attitude is rejected");
        view.Show("System");
        var payload = JObject.Parse(view.LastPayload);
        Check(payload.SelectToken("operator.xr_diagnostics.passthrough_extension") != null, "System export contains runtime passthrough diagnostics");
        view.Show("Live");
        hud.ToggleSettingsModal();
        CaptureAndCheck(hud, "Settings");
        hud.ToggleSettingsModal();
        SafetyChecks(hud, view);
        var savedFrame = view.commandFrame;
        var savedBack = view.backToOperationsButton;
        var savedEndpoint = view.commandEndpoint;
        view.commandFrame = null;
        view.backToOperationsButton = null;
        view.Show("Command");
        Check(view.commandFrame != null && view.commandFrame != savedFrame && view.backToOperationsButton != null,
            "A stale Scene rebuilds its missing Operations return button at runtime");
        view.backToOperationsButton.onClick.Invoke();
        Check(view.ActiveTab == "Live", "The recreated Operations button restores the cockpit");
        UnityEngine.Object.DestroyImmediate(view.commandFrame);
        view.commandFrame = savedFrame;
        view.backToOperationsButton = savedBack;
        view.commandEndpoint = savedEndpoint;
    }

    private static void SafetyChecks(RescueRobotVRHUD hud, VResqOperationsPanel view)
    {
        var controller = hud.GetComponent<VResQ.Control.VResqTeleopController>();
        Check(hud.GetComponent<VResQ.Control.VResqQuestInput>() != null, "Quest button router is wired");
        controller.SetDriveArmed(true);
        Check(!controller.DriveArmed, "Offline operator cannot arm drive");
        Check(VResQ.Control.VResqQuestInput.ShapeDrive(new Vector2(.01f, .01f), .1f, 1, false, false) == Vector2.zero, "Quest deadzone removes neutral noise");
        var axis = VResQ.Control.VResqQuestInput.ShapeDrive(Vector2.up, .1f, 1, true, false);
        Check(axis.y == -1, "Quest forward inversion works");
        Check(VResQ.Control.VResqQuestInput.ShapeDrive(new Vector2(float.NaN, 0), .1f, 1, false, false) == Vector2.zero, "Invalid stick values are rejected");
        var client = hud.GetComponent<VResqClient>();
        string rawState = client.LastRawState;
        Check(client.HandleCommandAck("{\"type\":\"command_ack\",\"scope\":\"jetson\",\"sequence\":42,\"accepted\":true,\"reason\":\"accepted\"}") && client.LastCommandAck.Contains("ACCEPTED"), "Jetson command ACK is parsed separately");
        Check(client.LastRawState == rawState, "Command ACK cannot replace a telemetry frame");
        Check(client.HandleCommandAck("{\"type\":\"command_ack\",\"scope\":\"jetson\",\"accepted\":\"bad\"}") && client.LastCommandAck.Contains("Malformed"), "Malformed ACK is explicit");
        Check(new ControlPayload().ToJson().Contains("\"request_ack\":true"), "Drive commands request optional backend ACKs");
        int sent = client.OperatorCommandsSent;
        client.SendActionCommand("back_out");
        Check(client.OperatorCommandsSent == sent && client.LastCommandStatus.Contains("authentication"), "Offline action reports rejection without sending motion");
        var contract = JObject.Parse("{\"serial\":{\"protocol\":{\"name\":\"WRAPPED FIXTURE\"},\"traffic\":{\"tx_frames\":0},\"integrity\":{\"crc_checked\":false},\"command_path\":{\"esp32_cmd_rx_ok\":0}}}");
        string report = VResqDashboardReport.Protocol(contract);
        Check(report.Contains("WRAPPED FIXTURE") && report.Contains("COMMAND PATH") && report.Contains("False"), "Protocol supports the same wrapped system schema as the web");
        view.Show("Swarm");
        view.ApplyPayload("{\"nodes\":[{\"node_uid\":\"fixture-only\",\"node_name\":\"Fixture node\",\"ip\":\"192.0.2.1\",\"port\":8000,\"hw_mode\":\"UNITY-SIM\"}]}");
        Check(view.connectNodeButton.interactable && view.nodeSelector.options[0].text.Contains("Fixture node"), "Swarm discovered node becomes selectable without connecting");
        view.Show("Telemetry");
        Check(!view.connectNodeButton.interactable, "Page/source reset removes stale node target");
        view.Show("Live");
        var headset = Camera.main.GetComponent<VResqHeadsetPassthrough>();
        headset.ToggleIsolation(hud.GetComponent<Canvas>());
        Check(headset.Isolated && !hud.GetComponent<Canvas>().enabled, "Headset-only test removes HUD coverage");
        headset.RestoreHud();
        Check(hud.GetComponent<Canvas>().enabled, "Operator menu can restore HUD after headset-only test");
    }

    private static void CaptureAndCheck(RescueRobotVRHUD hud, string page)
    {
        Canvas.ForceUpdateCanvases();
        var camera = Camera.main;
        var target = new RenderTexture(1440, 1100, 24);
        var previous = camera.targetTexture;
        var active = RenderTexture.active;
        var capture = new Texture2D(1440, 1100, TextureFormat.RGB24, false);
        var registered = RaycasterManager.GetRaycasters();
        var editorRaycasters = UnityEngine.Object.FindObjectsByType<BaseRaycaster>(FindObjectsSortMode.None)
            .Where(r => r.isActiveAndEnabled && !registered.Contains(r)).ToArray();
        // Edit-mode checks do not invoke the runtime OnEnable registration.
        registered.AddRange(editorRaycasters);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            capture.ReadPixels(new Rect(0, 0, 1440, 1100), 0, 0);
            capture.Apply();
            System.IO.File.WriteAllBytes("Logs/codex-operations-" + page + ".png", capture.EncodeToPNG());
            var events = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            int checkedButtons = 0;
            foreach (var button in hud.GetComponentsInChildren<Button>())
            {
                if (!button.IsInteractable()) continue;
                bool modal = hud.settingsModalRoot != null && hud.settingsModalRoot.activeSelf;
                if (modal && !button.transform.IsChildOf(hud.settingsModalRoot.transform)) continue;
                var pointer = new PointerEventData(events) { position = RectTransformUtility.WorldToScreenPoint(camera, button.transform.position) };
                var hits = new List<RaycastResult>();
                events.RaycastAll(pointer, hits);
                Check(hits.Count > 0 && hits[0].gameObject.GetComponentInParent<Button>() == button,
                    page + " pointer reaches " + button.name + " (top=" + (hits.Count > 0 ? hits[0].gameObject.name : "none") + ")");
                checkedButtons++;
            }
            Check(checkedButtons > 0, page + " has reachable controls");
        }
        finally
        {
            foreach (var raycaster in editorRaycasters) registered.Remove(raycaster);
            camera.targetTexture = previous;
            RenderTexture.active = active;
            UnityEngine.Object.DestroyImmediate(capture);
            UnityEngine.Object.DestroyImmediate(target);
        }
    }
}
