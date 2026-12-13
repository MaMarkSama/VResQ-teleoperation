using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VResQ.Core;
using VResQ.HMI;

public static class VResqOperationsBuilder
{
    public static void Configure(RescueRobotVRHUD hud)
    {
        var view = hud.GetComponent<VResqOperationsPanel>() ?? hud.gameObject.AddComponent<VResqOperationsPanel>();
        ConfigureSettings(hud);
        if (hud.GetComponent<VResQ.Control.VResqQuestInput>() == null) hud.gameObject.AddComponent<VResQ.Control.VResqQuestInput>();
        foreach (string name in new[] { "Operations_Navigation", "Operations_Data", "Operations_Feedback" })
        {
            var old = hud.transform.Find(name);
            if (old != null) Object.DestroyImmediate(old.gameObject);
        }
        var live = new List<GameObject>();
        foreach (Transform child in hud.transform)
            if (child.name != "Curved_Surround_Screen" && child.name != "Video_Data_Controls" && child.name != "UnifiedOperationV3_Canvas")
                live.Add(child.gameObject);
        view.liveSections = live.ToArray();
        var feedback = hud.GetComponent<VResqUIFeedback>() ?? hud.gameObject.AddComponent<VResqUIFeedback>();
        feedback.output = Text(hud.transform, "", new Vector2(0, -656), new Vector2(1940, 32), 18);
        feedback.output.name = "Operations_Feedback";
        var navigation = Rect("Operations_Navigation", hud.transform, new Vector2(0, 606), new Vector2(1740, 62));
        VResqCyberStyle.ApplyPanel(navigation.gameObject.AddComponent<Image>(), VResqCyberStyle.BgCarbonSolid);
        string[] names = { "Live", "Telemetry", "Protocol", "Swarm", "System", "Controls", "Command" };
        view.tabs = new Button[names.Length];
        for (int i = 0; i < names.Length; i++) view.tabs[i] = Button(navigation, names[i], -750 + i * 214, 0, 200);
        Button(navigation, "Settings", 748, 0, 200);
        // Bind this button persistently because scene reconstruction runs outside Play mode.
        var settingsButton = navigation.Find("Settings").GetComponent<Button>();
        UnityEditor.Events.UnityEventTools.AddPersistentListener(settingsButton.onClick, hud.ToggleSettingsModal);
        var panel = Rect("Operations_Data", hud.transform, Vector2.zero, new Vector2(1740, 1020));
        panel.localPosition = new Vector3(0, 0, -8);
        VResqCyberStyle.ApplyPanel(panel.gameObject.AddComponent<Image>(), VResqCyberStyle.BgCarbonSolid);
        view.panel = panel.gameObject;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SwarmCommandCenterEditor.PrefabPath);
        if (prefab == null) throw new System.InvalidOperationException("Swarm Command Center prefab is missing.");
        view.commandRig = (GameObject)PrefabUtility.InstantiatePrefab(prefab, panel);
        view.commandRig.transform.localPosition = Vector3.zero;
        view.commandRig.transform.localRotation = Quaternion.identity;
        foreach (string name in new[] { "TacticalTable", "TableMarkerRoot" })
        {
            var item = view.commandRig.transform.Find(name);
            if (item != null) item.gameObject.SetActive(false);
        }
        var command = view.commandRig.transform.Find("CommandCenterCanvas").GetComponent<RectTransform>();
        command.localPosition = new Vector3(0, -27, 0);
        command.localRotation = Quaternion.identity;
        command.localScale = Vector3.one * 1.09f;
        // The parent HUD owns both desktop and XR raycasts.
        var commandCanvas = command.GetComponent<Canvas>();
        if (commandCanvas != null)
        {
            PrefabUtility.UnpackPrefabInstance(view.commandRig, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            Object.DestroyImmediate(command.GetComponent<GraphicRaycaster>());
            Object.DestroyImmediate(commandCanvas);
        }
        var shell = Object.FindFirstObjectByType<VResQ.SwarmCommandCenter.UnifiedOperationShellController>();
        if (shell != null)
        {
            navigation.gameObject.SetActive(false);
            if (shell.layoutManager != null && shell.layoutManager.unifiedCanvasRoot != null)
                UnifiedOperationV3Editor.EnsureMapButton(shell.layoutManager.unifiedCanvasRoot.Find("UnifiedTopBar"));
            var ui = command.GetComponent<VResQ.SwarmCommandCenter.SwarmCommandCenterUI>();
            ui.modeManager = shell.modeManager;
            ui.fleetStore = shell.fleetStore;
            ui.apiClient = shell.apiClient;
            ui.safetyGuard = shell.safetyGuard;
            ui.connectionManager = shell.connectionManager;
            ui.fleetRegistry = shell.fleetRegistry;
            ui.missionPlanner = shell.missionPlanner;
            ui.activeVision = shell.activeVision;
            ui.cameraWall = shell.cameraWall;
            ui.digitalTwin = shell.digitalTwin;
            ui.topologyController = shell.topologyController;
            ui.explainableDecisions = shell.explainableDecisions;
            ui.simulationLab = shell.simulationLab;
            ui.benchmarkReplay = shell.benchmarkReplay;
            command.SetParent(panel, false);
            Object.DestroyImmediate(view.commandRig);
            view.commandRig = command.gameObject;
        }
        if (command.Find("AllocateTasks") == null) Button(command, "AllocateTasks", -105, -285, 190)
            .GetComponentInChildren<TMP_Text>().text = "Allocate tasks";
        if (command.Find("PauseMission") == null) Button(command, "PauseMission", 105, -285, 190)
            .GetComponentInChildren<TMP_Text>().text = "Pause mission";
        var stopLabel = command.Find("GlobalEStopButton")?.GetComponentInChildren<TMP_Text>();
        if (stopLabel != null) stopLabel.text = "COORDINATOR E-STOP";
        var report = command.GetComponent<VResQ.SwarmCommandCenter.SwarmCommandCenterUI>().mainContentText;
        if (report != null && report.GetComponentInParent<ScrollRect>() == null)
        {
            var content = report.rectTransform;
            var reportFrame = Rect("Command_Report_Viewport", command, content.anchoredPosition, content.sizeDelta);
            reportFrame.gameObject.AddComponent<Image>().color = new Color(.06f, .09f, .12f, 1);
            reportFrame.gameObject.AddComponent<RectMask2D>();
            content.SetParent(reportFrame, false);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(.5f, 1);
            content.anchoredPosition = new Vector2(0, -12);
            content.sizeDelta = new Vector2(-28, 0);
            report.raycastTarget = false;
            report.overflowMode = TextOverflowModes.Overflow;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var reportScroll = reportFrame.gameObject.AddComponent<ScrollRect>();
            reportScroll.viewport = reportFrame;
            reportScroll.content = content;
            reportScroll.horizontal = false;
            reportScroll.movementType = ScrollRect.MovementType.Clamped;
        }
        var frame = Rect("Swarm_Workspace_Header", panel, new Vector2(0, 468), new Vector2(1600, 68));
        frame.gameObject.AddComponent<Image>().color = new Color(.035f, .12f, .14f, 1);
        view.commandFrame = frame.gameObject;
        view.backToOperationsButton = Button(frame, "< Operations", -638, 0, 270);
        Text(frame, "COMMAND CENTER", new Vector2(-207, 0), new Vector2(368, 46), 26).raycastTarget = false;
        view.commandEndpoint = Text(frame, "NO NODE SELECTED", new Vector2(520, 0), new Vector2(440, 44), 20);
        view.commandEndpoint.raycastTarget = false;
        view.commandEndpoint.overflowMode = TextOverflowModes.Ellipsis;
        var overlays = new List<GameObject>();
        foreach (string name in new[] { "Video_Data_Controls", "Curved_Surround_Screen" })
        {
            var overlay = hud.transform.Find(name);
            if (overlay != null) overlays.Add(overlay.gameObject);
        }
        view.commandHiddenOverlays = overlays.ToArray();
        frame.gameObject.SetActive(false);
        view.commandRig.SetActive(false);
        view.heading = Text(panel, "Telemetry", new Vector2(-570, 450), new Vector2(480, 65), 36);
        view.summary = Text(panel, "Waiting for response", new Vector2(0, 350), new Vector2(1610, 92), 24);
        view.status = Text(panel, "No payload", new Vector2(0, 275), new Vector2(1610, 40), 18);
        var viewport = Rect("Payload_Viewport", panel, new Vector2(-15, -100), new Vector2(1590, 600));
        viewport.gameObject.AddComponent<Image>().color = new Color(.025f, .065f, .075f);
        viewport.gameObject.AddComponent<RectMask2D>();
        view.body = Text(viewport, "", Vector2.zero, new Vector2(1540, 720), 26);
        var body = view.body.rectTransform;
        body.anchorMin = new Vector2(0, 1);
        body.anchorMax = new Vector2(1, 1);
        body.pivot = new Vector2(.5f, 1);
        body.anchoredPosition = Vector2.zero;
        body.sizeDelta = new Vector2(-40, 720);
        view.body.richText = false;
        view.body.overflowMode = TextOverflowModes.Overflow;
        view.body.textWrappingMode = TextWrappingModes.Normal;
        view.body.alignment = TextAlignmentOptions.TopLeft;
        view.scroll = panel.gameObject.AddComponent<ScrollRect>();
        view.scroll.viewport = viewport;
        view.scroll.content = body;
        view.scroll.horizontal = false;
        view.scroll.movementType = ScrollRect.MovementType.Clamped;
        view.scroll.scrollSensitivity = 45;
        view.refreshButton = Button(panel, "Refresh", -650, -460, 210);
        view.exportButton = Button(panel, "Save payload", -380, -460, 240);
        view.pageUpButton = Button(panel, "Page up", 360, -460, 220);
        view.pageDownButton = Button(panel, "Page down", 650, -460, 220);
        view.restartXrButton = Button(panel, "Restart XR", -65, -460, 250);
        view.rawButton = Button(panel, "Raw JSON", -65, -460, 250);
        view.controlsPanel = VResqControlsBuilder.Configure(panel);
        view.controlsPanel.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, -55);
        var tools = Rect("Swarm_Tools", panel, new Vector2(0, 225), new Vector2(1610, 52));
        view.swarmTools = tools.gameObject;
        view.nodeSelector = VResqControlsBuilder.Dropdown(tools, "Node selector", new Vector2(-240, 0), 1010);
        view.connectNodeButton = Button(tools, "Connect node", 400, 0, 240);
        view.connectNodeButton.interactable = false;
        view.scanButton = Button(tools, "Rescan LAN", 675, 0, 240);
        var plotBackground = Rect("Server_Pose_Map", panel, new Vector2(480, 350), new Vector2(600, 170));
        plotBackground.gameObject.AddComponent<Image>().color = new Color(.05f, .13f, .14f);
        var plot = Rect("Positions", plotBackground, Vector2.zero, new Vector2(570, 130));
        plot.gameObject.AddComponent<CanvasRenderer>();
        view.swarmPlot = plot.gameObject.AddComponent<VResqSwarmPlot>();
        view.swarmPlot.raycastTarget = false;
        // Keep the background on the same visibility switch as the plot.
        plotBackground.GetComponent<Image>().enabled = false;
        Text(plot, "Server poses (unvalidated) / green live / amber sim", new Vector2(0, 75), new Vector2(590, 30), 18);
        view.controlsPanel.SetActive(false);
        view.swarmTools.SetActive(false);
        view.swarmPlot.gameObject.SetActive(false);
        view.rawButton.gameObject.SetActive(false);
        panel.gameObject.SetActive(false);
        hud.hudDensity = RescueRobotVRHUD.HudDensityMode.TacticalExpert;
        EditorUtility.SetDirty(view);
        EditorUtility.SetDirty(hud);
    }

    private static void ConfigureSettings(RescueRobotVRHUD hud)
    {
        if (hud.settingsModalRoot == null) return;
        hud.settingsModalRoot.transform.localScale = Vector3.one * 1.45f;
        var labels = new Dictionary<string, string>
        {
            ["CFG_CLOSE"] = "CLOSE",
            ["CFG_EXT_TOGGLE"] = "EXTERNAL / ROBOT VIEW",
            ["CFG_VIEW_CYCLE"] = "CAMERA ARC 360 / 220 / 180",
            ["CFG_THEME_CYCLE"] = "HUD THEME",
            ["CFG_RADIUS_MINUS"] = "DOME -0.2m",
            ["CFG_RADIUS_PLUS"] = "DOME +0.2m",
            ["CFG_RECENTER"] = "RECENTER",
            ["CFG_SAVE"] = "SAVE PROFILE",
            ["CFG_RESET"] = "RESET PROFILE"
        };
        foreach (var button in hud.settingsModalRoot.GetComponentsInChildren<Button>(true))
            if (labels.TryGetValue(button.name, out string text))
                button.GetComponentInChildren<TextMeshProUGUI>().text = text;
        foreach (var label in hud.settingsModalRoot.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (label.name == "Modal_Header") label.text = "V-RESQ OPERATOR SETTINGS";
            if (label.name == "Modal_Footer") label.text = "";
        }
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static TextMeshProUGUI Text(Transform parent, string text, Vector2 position, Vector2 size, float fontSize)
    {
        var label = Rect(text.Length == 0 ? "Payload" : text, parent, position, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = fontSize;
        label.color = new Color(.9f, .96f, .97f);
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.raycastTarget = false;
        return label;
    }

    private static Button Button(Transform parent, string name, float x, float y, float width)
    {
        var root = Rect(name, parent, new Vector2(x, y), new Vector2(width, 52));
        var image = root.gameObject.AddComponent<Image>();
        VResqCyberStyle.ApplyButton(image, VResqCyberStyle.BtnBase);
        var button = root.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var lbl = Text(root, name, Vector2.zero, new Vector2(width - 20, 48), 22);
        lbl.alignment = TextAlignmentOptions.Center;
        lbl.fontStyle = FontStyles.Bold;
        return button;
    }
}
