using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.UI;
using TMPro;
using VResQ.Core;
using VResQ.HMI;
using VResQ.Video;
using VResQ.Control;

public class HUDBuilderEditor : EditorWindow
{
    private Vector2 _scrollPos;

    [MenuItem("V-ResQ/Framework Control Center (UX/UI & Config)", false, 1)]
    public static void ShowControlCenter()
    {
        var win = GetWindow<HUDBuilderEditor>("V-ResQ Framework");
        win.minSize = new Vector2(460, 620);
        win.Show();
    }

    [MenuItem("V-ResQ/Rebuild Open-Visor Surround HUD (Web Dashboard Parity)", false, 2)]
    public static void BuildFullTacticalHUD()
    {
        RebuildSceneCleanly();
    }

    /// <summary>
    /// Rebuilds SampleScene.unity with:
    /// 1. 100% Web Dashboard Data Parity (Ops Strip, 6-Sensor Strip, Drive/Torque, OLED Mirror, Local Map & Trail, IMU Twin, Smart Assist, Mission Assessment)
    /// 2. Open See-Through Center Visor + 360°/220°/180° Surround Camera Dome vs. External 3D World toggle
    /// 3. 100% Joystick / Gamepad / XR Controller integration
    /// </summary>
    public static void RebuildSceneCleanly()
    {
        if (string.IsNullOrEmpty(EditorSceneManager.GetActiveScene().path))
        {
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        }

        // Ensure Unity 6 allows HTTP connections to LAN robots and generate Aether-Titanium MK-VI UI assets
        PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        VResqStyleAssetGenerator.EnsureAllAssetsGenerated();

        // 1. Align Main Camera inside XR Origin so camera is at (0,0,0) local offset
        Camera mainCam = Camera.main;
        if (mainCam == null)
        {
            mainCam = Object.FindFirstObjectByType<Camera>();
        }
        if (mainCam != null)
        {
            mainCam.transform.localPosition = Vector3.zero;
            mainCam.transform.localRotation = Quaternion.identity;
            mainCam.nearClipPlane = 0.05f;
        }

        // 2. Ensure 3D External World Environment exists for "มองเห็นรอบนอก"
        SetupExternal3DWorldEnvironment();

        // 3. Remove all existing Tactical_VR_HUD_Root instances
        var existingHuds = Object.FindObjectsByType<RescueRobotVRHUD>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var oldHud in existingHuds)
        {
            if (oldHud != null && oldHud.gameObject != null)
            {
                DestroyImmediate(oldHud.gameObject);
            }
        }
        GameObject strayRoot = GameObject.Find("Tactical_VR_HUD_Root");
        while (strayRoot != null)
        {
            DestroyImmediate(strayRoot);
            strayRoot = GameObject.Find("Tactical_VR_HUD_Root");
        }
        foreach (var strayClient in Object.FindObjectsByType<VResqClient>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (strayClient != null && strayClient.gameObject != null) DestroyImmediate(strayClient.gameObject);
        }
        foreach (var strayDisc in Object.FindObjectsByType<VResqAutoDiscovery>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (strayDisc != null && strayDisc.gameObject != null) DestroyImmediate(strayDisc.gameObject);
        }
        GameObject staleNetworkManager = GameObject.Find("NetworkManager");
        while (staleNetworkManager != null)
        {
            DestroyImmediate(staleNetworkManager);
            staleNetworkManager = GameObject.Find("NetworkManager");
        }

        // 4. Create Master World-Space Canvas Root
        GameObject hudRoot = new GameObject("Tactical_VR_HUD_Root");
        Canvas canvas = hudRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;

        CanvasScaler scaler = hudRoot.AddComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 10f;
        hudRoot.AddComponent<GraphicRaycaster>();

        var xrRaycasterType = System.Type.GetType("UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster, Unity.XR.Interaction.Toolkit");
        if (xrRaycasterType != null)
        {
            hudRoot.AddComponent(xrRaycasterType);
        }

        RectTransform rootRect = hudRoot.GetComponent<RectTransform>();
        rootRect.sizeDelta = new Vector2(2240f, 1460f);
        rootRect.localScale = new Vector3(0.00078f, 0.00078f, 0.00078f);

        // 5. Attach Core Framework Components
        VResqFrameworkConfig cfg = hudRoot.AddComponent<VResqFrameworkConfig>();
        cfg.Profile.viewMode = SurroundViewMode.ExternalWorld; // Default: VR Environment around, Robot Camera in center
        cfg.Profile.surroundArcAngle = 360f;
        cfg.Profile.defaultNodeIndex = 0; // Default to Node 0 (Commander C2)
        cfg.Profile.autoFallbackToOnlineNode = true;
        cfg.Profile.showCenterMonitorInSurround = true;

        VResqAutoDiscovery autoDiscovery = hudRoot.AddComponent<VResqAutoDiscovery>();

        VResqClient client = hudRoot.AddComponent<VResqClient>();
        client.robotIp = "";
        client.port = 8000;

        VResqCameraReceiver camReceiver = hudRoot.AddComponent<VResqCameraReceiver>();

        VResqSurroundDisplay surround = hudRoot.AddComponent<VResqSurroundDisplay>();
        surround.currentViewMode = SurroundViewMode.ExternalWorld;
        VResqTeleopController teleop = hudRoot.AddComponent<VResqTeleopController>();
        TacticalHUDFollow follow = hudRoot.AddComponent<TacticalHUDFollow>();
        RescueRobotVRHUD ctrl = hudRoot.AddComponent<RescueRobotVRHUD>();
        ctrl.surroundDisplay = surround;

        if (mainCam != null)
        {
            canvas.worldCamera = mainCam;
            follow.targetCamera = mainCam.transform;
            surround.targetCamera = mainCam.transform;
            teleop.cameraRigTransform = mainCam.transform.parent != null ? mainCam.transform.parent : mainCam.transform;
            follow.followDistance = cfg.Profile.hudDistance;
            follow.heightOffset = cfg.Profile.hudHeightOffset;
            follow.ResetHUDOrientation();
        }
        else
        {
            hudRoot.transform.position = new Vector3(0f, 1.2f, 2.25f);
        }

        // Palette — Aether-Titanium MK-VI (Smoked Carbon + Electric Ice + Solar Amber)
        Color cPanelBg = VResqCyberStyle.BgCarbon;
        Color cCardBg = VResqCyberStyle.BgCard;
        Color cCyan = VResqCyberStyle.AccentIce;
        Color cCyanDim = VResqCyberStyle.AccentIceSoft;
        Color cPlasmaTeal = VResqCyberStyle.AccentAmber;
        Color cGreen = VResqCyberStyle.AccentEmerald;
        Color cAmber = VResqCyberStyle.AccentAmber;
        Color cRed = VResqCyberStyle.AccentCrimson;
        Color cTextLight = VResqCyberStyle.TextPrimary;

        // =========================================================================
        // 1. TOP COMMAND BAR + WEB DASHBOARD OPS & SENSOR STRIP (1980 x 112 at Y = +451)
        //    Cleanly separated from UnifiedTabBar (+563..+605), HMI Ribbon (+521..+551), and Wings (+378)
        // =========================================================================
        GameObject topBar = CreatePanel("TopBar", hudRoot.transform, new Vector2(0f, 451f), new Vector2(1980f, 112f), cPanelBg);
        topBar.AddComponent<RectMask2D>();
        ctrl.themePanelBackgrounds.Add(topBar.GetComponent<Image>());
        CreateSciFiFrame(topBar.transform, new Vector2(1980f, 112f), cCyanDim, cCyan, 20f);

        // Top Row (Y = +32, h = 30 -> [+17, +47], zero overlap with Divider at Y = +10)
        ctrl.robotIdText = CreateTMP("RobotID", topBar.transform, "[T1] V-RESQ NODE ZERO  [COMMANDER]  •  AUTO-DISCOVERY",
            new Vector2(-715f, 32f), new Vector2(510f, 30f), 17, cCyan, TextAlignmentOptions.Left, true);
        ctrl.themeAccentGraphics.Add(ctrl.robotIdText);

        ctrl.latencyText = CreateTMP("Latency", topBar.transform, "HYBRID UDP+WS  |  CAM: CONNECTING...",
            new Vector2(-225f, 32f), new Vector2(420f, 30f), 14, cGreen, TextAlignmentOptions.Center, true);

        ctrl.viewModeBadgeText = CreateTMP("ViewModeBadge", topBar.transform, "[VIEW] EXTERNAL WORLD + FPV [Y/V]",
            new Vector2(200f, 32f), new Vector2(390f, 30f), 14, cAmber, TextAlignmentOptions.Center, true);

        ctrl.aiStatusBadgeText = CreateTMP("AIStatusBadge", topBar.transform, "AI: STANDBY (0 LIVE | -- FPS)",
            new Vector2(575f, 32f), new Vector2(320f, 30f), 14, cPlasmaTeal, TextAlignmentOptions.Center, true);

        ctrl.clockText = CreateTMP("Clock", topBar.transform, "MISSION 00:00:00",
            new Vector2(855f, 32f), new Vector2(210f, 30f), 15, Color.white, TextAlignmentOptions.Right, true);

        CreateBox("TopBar_Divider", topBar.transform, new Vector2(0f, 10f), new Vector2(1940f, 1.5f), cCyanDim);

        // Middle Row (Y = -10, h = 24 -> [-22, +2]): Web Dashboard Ops Strip
        ctrl.opsStripText = CreateTMP("OpsStrip", topBar.transform,
            "<b>Robot:</b> discovering...   |   <b>Serial:</b> standby   |   <b>FSM:</b> IDLE   |   <b>Action:</b> <color=#00F0FF>idle</color>",
            new Vector2(-100f, -10f), new Vector2(1720f, 24f), 14, cTextLight, TextAlignmentOptions.Left, false);

        // Bottom Row (Y = -38, h = 24 -> [-50, -26]): Web Dashboard 6-Sensor Strip (4px clean gap below OpsStrip)
        ctrl.sensorStripText = CreateTMP("SensorStrip", topBar.transform,
            "<b>Ultrasonic:</b> -- cm   |   <b>BME280:</b> standby   |   <b>MPU6050:</b> standby   |   <b>OLED:</b> Page 0   |   <b>Fused Yaw:</b> <color=#00F0FF>--</color>",
            new Vector2(-100f, -38f), new Vector2(1720f, 24f), 14, cTextLight, TextAlignmentOptions.Left, false);

        CreateButton("BTN_EXT_CAM_TOP", topBar.transform, "[EXT/CAM] [Y]",
            new Vector2(872f, -24f), new Vector2(176f, 48f), new Color(0.0f, 0.44f, 0.48f, 0.96f), 14);

        // =========================================================================
        // 2. LEFT WING PANEL (460 x 800 at X = -785, Y = -22) — 2 SELECTABLE PAGES
        //    Page 0: Tactical Radar, Swarm Fleet & OLED | Page 1: Command Deck
        // =========================================================================
        GameObject leftPanel = CreatePanel("LeftPanel_Map", hudRoot.transform, new Vector2(-785f, -22f), new Vector2(460f, 800f), cPanelBg);
        leftPanel.AddComponent<RectMask2D>();
        ctrl.leftPanelRect = leftPanel.GetComponent<RectTransform>();
        ctrl.leftPanelRect.localScale = new Vector3(0.95f, 0.94f, 1f);
        ctrl.leftPanelRect.localEulerAngles = new Vector3(0f, -cfg.Profile.wingPanelAngle, 0f);
        ctrl.themePanelBackgrounds.Add(leftPanel.GetComponent<Image>());
        CreateSciFiFrame(leftPanel.transform, new Vector2(460f, 800f), cCyanDim, cCyan, 22f);

        // Left Wing Tab Switcher Bar (Y = +368)
        GameObject leftTab0Btn = CreateButton("BTN_LEFT_TAB_0", leftPanel.transform, "RADAR & FLEET",
            new Vector2(-105f, 366f), new Vector2(204f, 38f), VResqCyberStyle.BtnCyan, 13);
        GameObject leftTab1Btn = CreateButton("BTN_LEFT_TAB_1", leftPanel.transform, "COMMAND DECK",
            new Vector2(105f, 366f), new Vector2(204f, 38f), VResqCyberStyle.BtnBase, 13);
        ctrl.leftTabBtn0Img = leftTab0Btn.GetComponent<Image>();
        ctrl.leftTabBtn1Img = leftTab1Btn.GetComponent<Image>();
        CreateBox("Header_Left_Line", leftPanel.transform, new Vector2(0f, 342f), new Vector2(416f, 2f), cPlasmaTeal);

        // --- LEFT PAGE 0: RADAR, SWARM & OLED ---
        GameObject leftPage0 = new GameObject("Left_Page_0_Radar", typeof(RectTransform));
        leftPage0.transform.SetParent(leftPanel.transform, false);
        RectTransform lp0Rt = leftPage0.GetComponent<RectTransform>();
        lp0Rt.anchorMin = Vector2.zero; lp0Rt.anchorMax = Vector2.one; lp0Rt.offsetMin = Vector2.zero; lp0Rt.offsetMax = Vector2.zero;
        ctrl.leftWingPage0 = leftPage0;

        // Local Map & Nav Card (424 x 284 at Y = +190; 11px clean clearance between Radar border and MapCoords)
        GameObject radarCard = CreatePanel("Radar_Card", leftPage0.transform, new Vector2(0f, 190f), new Vector2(424f, 284f), cCardBg);
        radarCard.AddComponent<RectMask2D>();
        GameObject radarScreenObj = new GameObject("Radar_Screen");
        radarScreenObj.transform.SetParent(radarCard.transform, false);
        RectTransform radarRt = radarScreenObj.AddComponent<RectTransform>();
        radarRt.anchoredPosition = new Vector2(0f, 26f);
        radarRt.sizeDelta = new Vector2(204f, 204f);
        RawImage radarRawImg = radarScreenObj.AddComponent<RawImage>();
        radarRawImg.color = Color.white;
        if (VResqCyberStyle.RadarStandby != null) radarRawImg.texture = VResqCyberStyle.RadarStandby;
        CreateBorder(radarScreenObj.transform, new Vector2(208f, 208f), cCyanDim, 1.5f);

        VResqRadarMap radarComp = leftPanel.AddComponent<VResqRadarMap>();
        radarComp.radarRawImage = radarRawImg;
        radarComp.mapCoordsText = CreateTMP("MapCoords", radarCard.transform,
            "POSE: STANDBY\nHDG: ---.- deg  |  SERVO: 90 deg",
            new Vector2(0f, -112f), new Vector2(400f, 44f), 13, cTextLight, TextAlignmentOptions.Center, false);
        ctrl.radarMap = radarComp;

        // Swarm Fleet Node Selector (3 Cards)
        CreateTMP("Header_Swarm", leftPage0.transform, "SWARM ROBOTS ([LB] OR KEY 1-3 TO SWITCH)",
            new Vector2(0f, 28f), new Vector2(412f, 24f), 13, cAmber, TextAlignmentOptions.Left, true);

        ctrl.nodeCardButtons = new Button[3];
        ctrl.nodeCardBgs = new Image[3];
        ctrl.nodeCardDots = new Image[3];
        ctrl.nodeCardTexts = new TextMeshProUGUI[3];

        string[] defaultLabels = {
            "<b>[1] V-RESQ NODE ZERO (COMMANDER)</b> <color=#00F0FF>ACTIVE</color>\n<size=12>DISCOVERING LAN... • <color=#99B8CC>STANDBY</color></size>",
            "<b>[2] V-RESQ NODE ONE (RELAY)</b>\n<size=12>DISCOVERING LAN... • <color=#99B8CC>STANDBY</color></size>",
            "<b>[3] V-RESQ NODE TWO (SCOUT)</b>\n<size=12>DISCOVERING LAN... • <color=#99B8CC>STANDBY</color></size>"
        };

        float[] cardYs = { -20f, -90f, -160f };
        for (int i = 0; i < 3; i++)
        {
            GameObject cardObj = CreatePanel($"BTN_NODE_{i}", leftPage0.transform, new Vector2(0f, cardYs[i]), new Vector2(416f, 62f),
                i == 2 ? new Color(0f, 0.36f, 0.48f, 0.95f) : cCardBg);
            cardObj.AddComponent<RectMask2D>();
            Image cardBg = cardObj.GetComponent<Image>();
            Button cardBtn = cardObj.AddComponent<Button>();
            cardBtn.targetGraphic = cardBg;
            CreateBorder(cardObj.transform, new Vector2(416f, 62f), cCyanDim, 1f);

            GameObject dotObj = CreateBox($"NodeDot_{i}", cardObj.transform, new Vector2(-184f, 0f), new Vector2(14f, 14f), cGreen);
            TextMeshProUGUI cardTxt = CreateTMP($"NodeTxt_{i}", cardObj.transform, defaultLabels[i],
                new Vector2(12f, 0f), new Vector2(362f, 54f), 13, Color.white, TextAlignmentOptions.Left, false);
            cardTxt.raycastTarget = false;

            ctrl.nodeCardButtons[i] = cardBtn;
            ctrl.nodeCardBgs[i] = cardBg;
            ctrl.nodeCardDots[i] = dotObj.GetComponent<Image>();
            ctrl.nodeCardTexts[i] = cardTxt;
        }

        // Web Dashboard OLED Display Mirror Card (Y = -260)
        GameObject oledCard = CreatePanel("OLED_Mirror_Card", leftPage0.transform, new Vector2(0f, -260f), new Vector2(416f, 108f), VResqCyberStyle.BgOled);
        oledCard.AddComponent<RectMask2D>();
        CreateBox("OLED_TopBar", oledCard.transform, new Vector2(0f, 52f), new Vector2(368f, 2.5f), cCyan);
        ctrl.oledPreviewText = CreateTMP("OLED_Preview_Txt", oledCard.transform,
            "<color=#2CE8FF>OLED [PAGE 0: MAIN]</color>\n<b>FSM STANDBY</b>\n<size=12><color=#8AA4C2>Awaiting live telemetry</color></size>",
            new Vector2(-50f, 0f), new Vector2(288f, 92f), 14, Color.white, TextAlignmentOptions.Left, false);
        CreateButton("BTN_OLED_NEXT", oledCard.transform, "OLED\nNEXT >>",
            new Vector2(150f, 0f), new Vector2(92f, 76f), VResqCyberStyle.BtnCyan, 13);

        ctrl.swarmStatusText = CreateTMP("SwarmStatus", leftPage0.transform,
            "P2P-MESH DISCOVERED: ACTIVE  |  SWITCH: [LB] OR [1-3]",
            new Vector2(0f, -352f), new Vector2(412f, 34f), 12, cCyan, TextAlignmentOptions.Center, false);

        // --- LEFT PAGE 1: TACTICAL COMMAND DECK (Selectable Alternate Left UI) ---
        GameObject leftPage1 = new GameObject("Left_Page_1_Commands", typeof(RectTransform));
        leftPage1.transform.SetParent(leftPanel.transform, false);
        RectTransform lp1Rt = leftPage1.GetComponent<RectTransform>();
        lp1Rt.anchorMin = Vector2.zero; lp1Rt.anchorMax = Vector2.one; lp1Rt.offsetMin = Vector2.zero; lp1Rt.offsetMax = Vector2.zero;
        ctrl.leftWingPage1 = leftPage1;

        CreateTMP("CmdDeck_Sec1", leftPage1.transform, "// INSTANT DRIVE, SAFETY & HEAD-TURN",
            new Vector2(0f, 314f), new Vector2(412f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);
        Color cCmdTeal = new Color(0.0f, 0.40f, 0.48f, 0.95f);
        Color cCmdGreen = new Color(0.04f, 0.44f, 0.28f, 0.95f);
        Color cCmdSlate = new Color(0.08f, 0.17f, 0.28f, 0.95f);
        Color cCmdAmber = new Color(0.45f, 0.28f, 0.04f, 0.95f);

        CreateButton("BTN_CMD_RESET_ESTOP", leftPage1.transform, "RESET ESTOP [G]", new Vector2(-104f, 272f), new Vector2(200f, 46f), cCmdGreen, 13);
        CreateButton("BTN_CMD_HEAD_TURN", leftPage1.transform, "HEAD-TURN [T]", new Vector2(104f, 272f), new Vector2(200f, 46f), cCmdTeal, 13);
        CreateButton("BTN_CMD_HORN", leftPage1.transform, "HORN PULSE", new Vector2(-104f, 218f), new Vector2(200f, 44f), cCmdSlate, 13);
        CreateButton("BTN_CMD_CANCEL", leftPage1.transform, "STOP ACTION", new Vector2(104f, 218f), new Vector2(200f, 44f), cCmdAmber, 13);

        CreateButton("BTN_CMD_SPD_45", leftPage1.transform, "SPEED 45%", new Vector2(-138f, 166f), new Vector2(132f, 40f), cCmdSlate, 12);
        CreateButton("BTN_CMD_SPD_75", leftPage1.transform, "SPEED 75%", new Vector2(0f, 166f), new Vector2(132f, 40f), cCmdTeal, 12);
        CreateButton("BTN_CMD_SPD_100", leftPage1.transform, "SPEED 100%", new Vector2(138f, 166f), new Vector2(132f, 40f), cCmdAmber, 12);

        CreateTMP("CmdDeck_Sec2", leftPage1.transform, "// AUTONOMOUS MACROS & VISION",
            new Vector2(0f, 124f), new Vector2(412f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);
        CreateButton("BTN_CMD_APPROACH", leftPage1.transform, "APPROACH", new Vector2(-104f, 84f), new Vector2(200f, 44f), cCmdSlate, 13);
        CreateButton("BTN_CMD_BACKOUT", leftPage1.transform, "BACK OUT", new Vector2(104f, 84f), new Vector2(200f, 44f), cCmdSlate, 13);
        CreateButton("BTN_CMD_PATROL", leftPage1.transform, "AUTO PATROL", new Vector2(-104f, 32f), new Vector2(200f, 44f), cCmdSlate, 13);
        CreateButton("BTN_CMD_RTH", leftPage1.transform, "RETURN HOME", new Vector2(104f, 32f), new Vector2(200f, 44f), cCmdSlate, 13);
        CreateButton("BTN_CMD_RADAR", leftPage1.transform, "RADAR SWEEP", new Vector2(-104f, -20f), new Vector2(200f, 44f), cCmdTeal, 13);
        CreateButton("BTN_CMD_IR_CYCLE", leftPage1.transform, "IR SYSTEM [I]", new Vector2(104f, -20f), new Vector2(200f, 44f), cCmdTeal, 13);
        CreateButton("BTN_CMD_VIVID", leftPage1.transform, "DAY VIVID [N]", new Vector2(-104f, -72f), new Vector2(200f, 44f), cCmdSlate, 13);
        CreateButton("BTN_CMD_AISNAP", leftPage1.transform, "AI SNAPSHOT", new Vector2(104f, -72f), new Vector2(200f, 44f), cCmdSlate, 13);

        CreateTMP("CmdDeck_Sec3", leftPage1.transform, "// CALIBRATION & MOTOR BENCH",
            new Vector2(0f, -114f), new Vector2(412f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);
        CreateButton("BTN_CMD_CAL_GAS", leftPage1.transform, "CAL GAS R0", new Vector2(-104f, -154f), new Vector2(200f, 42f), cCmdSlate, 12);
        CreateButton("BTN_CMD_CAL_IMU", leftPage1.transform, "ZERO IMU", new Vector2(104f, -154f), new Vector2(200f, 42f), cCmdSlate, 12);
        CreateButton("BTN_CMD_MTEST_L", leftPage1.transform, "TEST LEFT", new Vector2(-104f, -204f), new Vector2(200f, 42f), cCmdAmber, 12);
        CreateButton("BTN_CMD_MTEST_R", leftPage1.transform, "TEST RIGHT", new Vector2(104f, -204f), new Vector2(200f, 42f), cCmdAmber, 12);

        GameObject cmdStatusCard = CreatePanel("CmdDeck_Status_Card", leftPage1.transform, new Vector2(0f, -304f), new Vector2(416f, 126f), cCardBg);
        cmdStatusCard.AddComponent<RectMask2D>();
        CreateBorder(cmdStatusCard.transform, new Vector2(416f, 126f), cCyanDim, 1f);
        ctrl.leftCmdStatusText = CreateTMP("CmdDeck_Status_Txt", cmdStatusCard.transform,
            "<b>LINK:</b> HYBRID UDP+WS STANDBY\n<b>DRIVE:</b> ALWAYS-READY ON LIVE\n<b>HEAD-TURN:</b> FOLLOW HUD SHIFT ON",
            Vector2.zero, new Vector2(392f, 108f), 13, cTextLight, TextAlignmentOptions.Left, false);
        leftPage1.SetActive(false);

        // =========================================================================
        // 3. OPEN SEE-THROUGH CENTER VISOR (920 x 800 at X = 0, Y = -22)
        // =========================================================================
        GameObject centerHUD = new GameObject("Center_HUD");
        centerHUD.transform.SetParent(hudRoot.transform, false);
        RectTransform centerRect = centerHUD.AddComponent<RectTransform>();
        centerRect.anchoredPosition = new Vector2(0f, -22f);
        centerRect.sizeDelta = new Vector2(920f, 800f);

        // Top Compass & Pose Tape Card (Y = +376, h = 36 -> [+358, +394] inside Center_HUD [+400])
        GameObject compassCard = CreatePanel("Compass_Card", centerHUD.transform, new Vector2(0f, 376f), new Vector2(780f, 36f), cPanelBg);
        compassCard.AddComponent<RectMask2D>();
        CreateSciFiFrame(compassCard.transform, new Vector2(780f, 36f), cCyanDim, cCyan, 12f);
        ctrl.compassHeadingText = CreateTMP("Compass_Heading", compassCard.transform, "HDG ---.- deg  |  POSE (--, --)",
            Vector2.zero, new Vector2(740f, 30f), 17, cCyan, TextAlignmentOptions.Center, true);
        ctrl.themeAccentGraphics.Add(ctrl.compassHeadingText);

        // Transparent Open Visor Area (900x490 at Y = +100 -> [-145, +345], 13px clear gap below Compass_Card)
        GameObject openVisorArea = new GameObject("Open_Visor_Reticle");
        openVisorArea.transform.SetParent(centerHUD.transform, false);
        RectTransform visorRt = openVisorArea.AddComponent<RectTransform>();
        visorRt.anchoredPosition = new Vector2(0f, 100f);
        visorRt.sizeDelta = new Vector2(900f, 490f);

        // 1. Center FPV Robot Camera Screen
        GameObject videoScreenObj = new GameObject("Center_Robot_Camera_Screen");
        videoScreenObj.transform.SetParent(openVisorArea.transform, false);
        RectTransform videoRt = videoScreenObj.AddComponent<RectTransform>();
        videoRt.anchorMin = Vector2.zero;
        videoRt.anchorMax = Vector2.one;
        videoRt.offsetMin = Vector2.zero;
        videoRt.offsetMax = Vector2.zero;
        RawImage videoRawImg = videoScreenObj.AddComponent<RawImage>();
        videoRawImg.color = new Color(0.04f, 0.065f, 0.11f, 0.96f);
        ctrl.centerVideoScreen = videoRawImg;
        camReceiver.targetRawImage = videoRawImg;
        CreateSciFiFrame(videoScreenObj.transform, new Vector2(900f, 490f), cCyanDim, cCyan, 34f);

        // Holographic Circular MK-VI HUD Reticle (Crisp transparent PNG sprite, non-raycast)
        if (VResqCyberStyle.VisorReticle != null)
        {
            var retObj = new GameObject("Aether_Holo_Reticle", typeof(RectTransform), typeof(Image));
            retObj.transform.SetParent(openVisorArea.transform, false);
            var retRt = retObj.GetComponent<RectTransform>();
            retRt.anchoredPosition = Vector2.zero;
            retRt.sizeDelta = new Vector2(360f, 360f);
            var retImg = retObj.GetComponent<Image>();
            retImg.sprite = VResqCyberStyle.VisorReticle;
            retImg.color = new Color(1f, 1f, 1f, 0.72f);
            retImg.raycastTarget = false;
        }
        else
        {
            CreateBox("Reticle_H_Left", openVisorArea.transform, new Vector2(-26f, 0f), new Vector2(26f, 2f), cCyan);
            CreateBox("Reticle_H_Right", openVisorArea.transform, new Vector2(26f, 0f), new Vector2(26f, 2f), cCyan);
        }

        // Inset visor tags 38px from edges so they NEVER touch the CornerBrackets at +-438
        CreateTMP("Visor_Tag_TL", openVisorArea.transform, "AETHER MK-VI // HYBRID UDP+WS + CAS-GPU", new Vector2(-235f, 224f), new Vector2(340f, 20f), 11, cCyan, TextAlignmentOptions.Left, true);
        CreateTMP("Visor_Tag_TR", openVisorArea.transform, "[LS] DRIVE  |  [HEAD] TURN  |  [T] TOGGLE  |  [B] ESTOP", new Vector2(215f, 224f), new Vector2(380f, 20f), 11, cAmber, TextAlignmentOptions.Right, true);

        CreateCornerBracket(openVisorArea.transform, new Vector2(-438f, 234f), new Vector2(1f, -1f), cAmber, 22f);
        CreateCornerBracket(openVisorArea.transform, new Vector2(438f, 234f), new Vector2(-1f, -1f), cAmber, 22f);
        CreateCornerBracket(openVisorArea.transform, new Vector2(-438f, -234f), new Vector2(1f, 1f), cCyan, 22f);
        CreateCornerBracket(openVisorArea.transform, new Vector2(438f, -234f), new Vector2(-1f, 1f), cCyan, 22f);

        GameObject bboxContainerObj = new GameObject("AI_BBox_Container");
        bboxContainerObj.transform.SetParent(openVisorArea.transform, false);
        RectTransform bboxRt = bboxContainerObj.AddComponent<RectTransform>();
        bboxRt.anchorMin = Vector2.zero;
        bboxRt.anchorMax = Vector2.one;
        bboxRt.offsetMin = Vector2.zero;
        bboxRt.offsetMax = Vector2.zero;
        ctrl.aiBboxContainer = bboxRt;

        // Gimbal & Live Controller Status Bar (Y = -178, h = 40 -> [-198, -158], 13px clear gap below visor)
        GameObject gimbalBar = CreatePanel("Gimbal_And_Controller_Bar", centerHUD.transform, new Vector2(0f, -178f), new Vector2(900f, 40f), cPanelBg);
        gimbalBar.AddComponent<RectMask2D>();
        CreateSciFiFrame(gimbalBar.transform, new Vector2(900f, 40f), cCyanDim, cPlasmaTeal, 10f);

        ctrl.controllerStatusText = CreateTMP("ControllerStatusTxt", gimbalBar.transform,
            "[JOY] ALWAYS-READY  |  L-STICK DRIVE  |  VR HEAD-TURN ON",
            new Vector2(-175f, 0f), new Vector2(500f, 32f), 13, cGreen, TextAlignmentOptions.Left, true);

        ctrl.servoPanText = CreateTMP("ServoPanText", gimbalBar.transform, "HEAD-TURN: 0 deg",
            new Vector2(165f, 0f), new Vector2(150f, 32f), 13, cCyan, TextAlignmentOptions.Right, true);

        GameObject servoTrack = CreateBox("Servo_Track", gimbalBar.transform, new Vector2(345f, 0f), new Vector2(144f, 8f), new Color(0.08f, 0.22f, 0.34f, 0.95f));
        GameObject servoTick = CreateBox("Servo_Tick", servoTrack.transform, Vector2.zero, new Vector2(12f, 20f), cAmber);
        ctrl.servoTickIndicator = servoTick.GetComponent<RectTransform>();

        // Drive & Propulsion Deck (Y = -296, h = 166 -> [-379, -213], 15px gap below GimbalBar, 21px inside bottom)
        // 4 strictly non-overlapping columns: Col1 [-424..-346] | Col2 [-330..-120] | Col3 [-100..+160] | Col4 [+180..+430]
        GameObject driveDeck = CreatePanel("Drive_Telemetry_Deck", centerHUD.transform, new Vector2(0f, -296f), new Vector2(900f, 166f), cPanelBg);
        driveDeck.AddComponent<RectMask2D>();
        ctrl.themePanelBackgrounds.Add(driveDeck.GetComponent<Image>());
        CreateSciFiFrame(driveDeck.transform, new Vector2(900f, 166f), cCyanDim, cCyan, 18f);

        // Col 1: Live 2D Joystick Deflection Scope (X = -385, w = 78 -> [-424, -346])
        GameObject joyScope = CreatePanel("Joystick_Scope", driveDeck.transform, new Vector2(-385f, 14f), new Vector2(76f, 76f), cCardBg);
        CreateBorder(joyScope.transform, new Vector2(76f, 76f), cCyan, 1.2f);
        CreateBox("Joy_Cross_H", joyScope.transform, Vector2.zero, new Vector2(68f, 1f), cCyanDim);
        CreateBox("Joy_Cross_V", joyScope.transform, Vector2.zero, new Vector2(1f, 68f), cCyanDim);
        GameObject joyDot = CreateBox("Joystick_Dot", joyScope.transform, Vector2.zero, new Vector2(14f, 14f), cGreen);
        ctrl.joystickDotIndicator = joyDot.GetComponent<RectTransform>();
        CreateTMP("Joy_Lbl", driveDeck.transform, "L-STICK", new Vector2(-385f, -44f), new Vector2(82f, 24f), 12, cCyan, TextAlignmentOptions.Center, true);

        // Col 2: Left Motor Track Column (X = -225, w = 210 -> [-330, -120], 16px clear gap from Col 1)
        ctrl.motorLeftText = CreateTMP("Motor_L_Txt", driveDeck.transform, "L-MOTOR: 0 PWM",
            new Vector2(-225f, 44f), new Vector2(204f, 28f), 15, cGreen, TextAlignmentOptions.Center, true);
        ctrl.motorLeftBarFill = CreateProgressBar("Motor_L_Bar", driveDeck.transform, new Vector2(-225f, 6f), new Vector2(184f, 16f), cGreen, 0f);
        ctrl.ultrasonicDistanceText = CreateTMP("Ultrasonic_Txt", driveDeck.transform, "DISTANCE: -- cm",
            new Vector2(-225f, -44f), new Vector2(204f, 28f), 14, cCyan, TextAlignmentOptions.Center, true);

        // Col 3: Center Speed Limit & FSM Mode Column (X = +30, w = 260 -> [-100, +160], 20px clear gap from Col 2)
        ctrl.speedPercentText = CreateTMP("Speed_Txt", driveDeck.transform, "SPEED: 75% (ECO 65%)",
            new Vector2(30f, 44f), new Vector2(256f, 28f), 15, Color.white, TextAlignmentOptions.Center, true);
        ctrl.speedBarFill = CreateProgressBar("Speed_Bar", driveDeck.transform, new Vector2(30f, 6f), new Vector2(236f, 16f), cCyan, 0.75f);
        ctrl.fsmActionText = CreateTMP("FSM_Action_Txt", driveDeck.transform, "DRIVE: L 0 / R 0  •  ACTION: IDLE",
            new Vector2(30f, -44f), new Vector2(256f, 28f), 13, cAmber, TextAlignmentOptions.Center, true);

        // Col 4: Right Motor Track Column (X = +305, w = 250 -> [+180, +430], 20px clear gap from Col 3)
        ctrl.motorRightText = CreateTMP("Motor_R_Txt", driveDeck.transform, "R-MOTOR: 0 PWM",
            new Vector2(305f, 44f), new Vector2(220f, 28f), 15, cGreen, TextAlignmentOptions.Center, true);
        ctrl.motorRightBarFill = CreateProgressBar("Motor_R_Bar", driveDeck.transform, new Vector2(305f, 6f), new Vector2(184f, 16f), cGreen, 0f);
        CreateTMP("Drive_Hint_Txt", driveDeck.transform, "[LS] DRIVE | [HEAD] TURN | [B] ESTOP",
            new Vector2(305f, -44f), new Vector2(246f, 28f), 12, cTextLight, TextAlignmentOptions.Center, false);

        ctrl.obstacleAlertPanel = CreatePanel("Obstacle_Alert_Modal", centerHUD.transform, new Vector2(0f, 210f), new Vector2(680f, 84f), new Color(0.55f, 0.02f, 0.05f, 0.94f));
        ctrl.obstacleAlertPanel.AddComponent<RectMask2D>();
        CreateBorder(ctrl.obstacleAlertPanel.transform, new Vector2(680f, 84f), cRed, 3f);
        ctrl.obstacleDistanceText = CreateTMP("Alert_Label", ctrl.obstacleAlertPanel.transform,
            "⚠ PROXIMITY HAZARD — OBSTACLE AHEAD  |  AUTO-BRAKE",
            Vector2.zero, new Vector2(650f, 70f), 20, Color.white, TextAlignmentOptions.Center, true);
        ctrl.obstacleAlertPanel.SetActive(false);

        // =========================================================================
        // 4. RIGHT WING PANEL (460 x 800 at X = +785, Y = -22) — 2 SELECTABLE PAGES
        //    Page 0: IMU, Smart Assist & Assessment | Page 1: Sensor Forecast AI
        // =========================================================================
        GameObject rightPanel = CreatePanel("RightPanel_Diagnostics", hudRoot.transform, new Vector2(785f, -22f), new Vector2(460f, 800f), cPanelBg);
        rightPanel.AddComponent<RectMask2D>();
        ctrl.rightPanelRect = rightPanel.GetComponent<RectTransform>();
        ctrl.rightPanelRect.localScale = new Vector3(0.95f, 0.94f, 1f);
        ctrl.rightPanelRect.localEulerAngles = new Vector3(0f, cfg.Profile.wingPanelAngle, 0f);
        ctrl.themePanelBackgrounds.Add(rightPanel.GetComponent<Image>());
        CreateSciFiFrame(rightPanel.transform, new Vector2(460f, 800f), cCyanDim, cCyan, 22f);

        // Right Wing Tab Switcher Bar (Y = +366)
        GameObject rightTab0Btn = CreateButton("BTN_RIGHT_TAB_0", rightPanel.transform, "TELEMETRY",
            new Vector2(-105f, 366f), new Vector2(204f, 38f), VResqCyberStyle.BtnCyan, 13);
        GameObject rightTab1Btn = CreateButton("BTN_RIGHT_TAB_1", rightPanel.transform, "FORECAST AI",
            new Vector2(105f, 366f), new Vector2(204f, 38f), VResqCyberStyle.BtnBase, 13);
        ctrl.rightTabBtn0Img = rightTab0Btn.GetComponent<Image>();
        ctrl.rightTabBtn1Img = rightTab1Btn.GetComponent<Image>();
        CreateBox("Header_Right_Line", rightPanel.transform, new Vector2(0f, 342f), new Vector2(416f, 2f), cPlasmaTeal);

        // --- RIGHT PAGE 0: TELEMETRY, SMART ASSIST & ASSESSMENT ---
        GameObject rightPage0 = new GameObject("Right_Page_0_Telemetry", typeof(RectTransform));
        rightPage0.transform.SetParent(rightPanel.transform, false);
        RectTransform rp0Rt = rightPage0.GetComponent<RectTransform>();
        rp0Rt.anchorMin = Vector2.zero; rp0Rt.anchorMax = Vector2.one; rp0Rt.offsetMin = Vector2.zero; rp0Rt.offsetMax = Vector2.zero;
        ctrl.rightWingPage0 = rightPage0;

        // --- CARD 1: IMU & RADAR TWIN + 8-METRIC GRID (416 x 248 at Y = +206) ---
        GameObject gyroCard = CreatePanel("Card_Attitude", rightPage0.transform, new Vector2(0f, 206f), new Vector2(416f, 248f), cCardBg);
        gyroCard.AddComponent<RectMask2D>();
        CreateBorder(gyroCard.transform, new Vector2(416f, 248f), cCyanDim, 1f);
        CreateTMP("Gyro_Title", gyroCard.transform, "IMU & RADAR TWIN (8-METRIC TELEMETRY)",
            new Vector2(0f, 105f), new Vector2(388f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);

        GameObject horizonMaskObj = CreatePanel("Horizon_Mask", gyroCard.transform, new Vector2(-106f, 24f), new Vector2(122f, 122f), new Color(0.02f, 0.14f, 0.24f, 1f));
        horizonMaskObj.AddComponent<RectMask2D>();
        CreateBorder(horizonMaskObj.transform, new Vector2(122f, 122f), cCyan, 1.5f);

        GameObject horizonBallObj = new GameObject("IMU_Horizon");
        horizonBallObj.transform.SetParent(horizonMaskObj.transform, false);
        ctrl.imuHorizonBall = horizonBallObj.AddComponent<RectTransform>();
        ctrl.imuHorizonBall.anchoredPosition = Vector2.zero;
        ctrl.imuHorizonBall.sizeDelta = new Vector2(200f, 200f);

        CreateBox("Sky_Half", ctrl.imuHorizonBall, new Vector2(0f, 50f), new Vector2(200f, 100f), new Color(0.04f, 0.28f, 0.48f, 0.85f));
        CreateBox("Ground_Half", ctrl.imuHorizonBall, new Vector2(0f, -50f), new Vector2(200f, 100f), new Color(0.28f, 0.18f, 0.08f, 0.85f));
        CreateBox("Horizon_Line", ctrl.imuHorizonBall, Vector2.zero, new Vector2(160f, 3f), cGreen);

        ctrl.pitchText = CreateTMP("Pitch_Val", gyroCard.transform, "PITCH: +0.0°",
            new Vector2(96f, 54f), new Vector2(190f, 26f), 16, Color.white, TextAlignmentOptions.Left, true);
        ctrl.rollText = CreateTMP("Roll_Val", gyroCard.transform, "ROLL:  +0.0°",
            new Vector2(96f, 22f), new Vector2(190f, 26f), 16, Color.white, TextAlignmentOptions.Left, true);
        ctrl.yawText = CreateTMP("Yaw_Val", gyroCard.transform, "YAW:   078.6°",
            new Vector2(96f, -10f), new Vector2(190f, 26f), 16, cCyan, TextAlignmentOptions.Left, true);

        // 8-Metric Grid at bottom of Card 1
        ctrl.envMetricsText = CreateTMP("Env_Metrics_Txt", gyroCard.transform,
            "<b>Pitch:</b> 0.0°  <b>Roll:</b> 0.0°  <b>Yaw:</b> 78.6°  <b>Alt:</b> 0.0m\n" +
            "<b>Temp:</b> --°C  <b>Hum:</b> --%  <b>Pres:</b> --hPa",
            new Vector2(0f, -80f), new Vector2(390f, 66f), 13, cTextLight, TextAlignmentOptions.Left, false);

        // --- CARD 2: SMART ASSIST PANEL (416 x 164 at Y = -14) ---
        GameObject assistCard = CreatePanel("Card_SmartAssist", rightPage0.transform, new Vector2(0f, -14f), new Vector2(416f, 164f), cCardBg);
        assistCard.AddComponent<RectMask2D>();
        CreateBorder(assistCard.transform, new Vector2(416f, 164f), cCyanDim, 1f);
        CreateTMP("Assist_Title", assistCard.transform, "SMART ASSIST & DIAGNOSTICS",
            new Vector2(0f, 62f), new Vector2(388f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);

        ctrl.smartAssistText = CreateTMP("Smart_Assist_Txt", assistCard.transform,
            "<b>Sensor/bus coverage:</b> <color=#FFD166>0/4</color>   |   <b>Link:</b> standby\n" +
            "<b>Suggestion:</b> <color=#00F0FF>System nominal — Ready for Teleop / Survey</color>",
            new Vector2(0f, -14f), new Vector2(390f, 112f), 13, cTextLight, TextAlignmentOptions.Left, false);

        // --- CARD 3: MISSION ASSESSMENT & INTELLIGENCE (416 x 256 at Y = -238) ---
        GameObject hwCard = CreatePanel("Card_Hardware", rightPage0.transform, new Vector2(0f, -238f), new Vector2(416f, 256f), cCardBg);
        hwCard.AddComponent<RectMask2D>();
        CreateBorder(hwCard.transform, new Vector2(416f, 256f), cCyanDim, 1f);
        CreateTMP("Hw_Title", hwCard.transform, "MISSION ASSESSMENT & INTELLIGENCE",
            new Vector2(0f, 106f), new Vector2(388f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);

        ctrl.hardwareHealthText = CreateTMP("Hardware_Health_Txt", hwCard.transform,
            "<b>SURVIVABILITY SCORE: <color=#00FF88>--</color></b>\n" +
            "• <b>Traction:</b> Waiting for live telemetry\n" +
            "• <b>Gas/Air:</b> MQ-2 / MQ-135 standby",
            new Vector2(0f, 16f), new Vector2(390f, 138f), 13, cTextLight, TextAlignmentOptions.Left, false);

        ctrl.healthText = ctrl.hardwareHealthText;
        ctrl.sensorListText = ctrl.hardwareHealthText;

        CreateTMP("Batt_Label", hwCard.transform, "MAIN BATTERY:",
            new Vector2(-120f, -84f), new Vector2(150f, 26f), 13, cCyan, TextAlignmentOptions.Left, true);
        ctrl.batteryText = CreateTMP("Battery_Val", hwCard.transform, "12.4 V  [92%]",
            new Vector2(115f, -84f), new Vector2(160f, 26f), 14, cGreen, TextAlignmentOptions.Right, true);
        ctrl.batteryBarFill = CreateProgressBar("Battery_Bar", hwCard.transform, new Vector2(0f, -108f), new Vector2(388f, 12f), cGreen, 0.92f);

        // --- RIGHT PAGE 1: SENSOR FORECAST & HYBRID LINK AI (Selectable Alternate Right UI) ---
        GameObject rightPage1 = new GameObject("Right_Page_1_Forecast", typeof(RectTransform));
        rightPage1.transform.SetParent(rightPanel.transform, false);
        RectTransform rp1Rt = rightPage1.GetComponent<RectTransform>();
        rp1Rt.anchorMin = Vector2.zero; rp1Rt.anchorMax = Vector2.one; rp1Rt.offsetMin = Vector2.zero; rp1Rt.offsetMax = Vector2.zero;
        ctrl.rightWingPage1 = rightPage1;

        GameObject fcEnvCard = CreatePanel("Card_Forecast_Env", rightPage1.transform, new Vector2(0f, 206f), new Vector2(416f, 248f), cCardBg);
        fcEnvCard.AddComponent<RectMask2D>();
        CreateBorder(fcEnvCard.transform, new Vector2(416f, 248f), cCyanDim, 1f);
        CreateTMP("FcEnv_Title", fcEnvCard.transform, "ENVIRONMENTAL & GAS FORECAST (+5 MIN)",
            new Vector2(0f, 104f), new Vector2(388f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);
        ctrl.forecastEnvText = CreateTMP("FcEnv_Txt", fcEnvCard.transform,
            "<b>THERMAL (+5m):</b> Waiting for live BME280...\n<b>BARO TREND:</b> --\n<b>GAS TREND:</b> MQ-2 / MQ-135 standby",
            new Vector2(0f, -12f), new Vector2(390f, 194f), 13, cTextLight, TextAlignmentOptions.Left, false);

        GameObject fcTerCard = CreatePanel("Card_Forecast_Terrain", rightPage1.transform, new Vector2(0f, -14f), new Vector2(416f, 168f), cCardBg);
        fcTerCard.AddComponent<RectMask2D>();
        CreateBorder(fcTerCard.transform, new Vector2(416f, 168f), cCyanDim, 1f);
        CreateTMP("FcTer_Title", fcTerCard.transform, "HAZARD, OBSTACLE TTC & TERRAIN FORECAST",
            new Vector2(0f, 64f), new Vector2(388f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);
        ctrl.forecastTerrainText = CreateTMP("FcTer_Txt", fcTerCard.transform,
            "<b>SURVIVABILITY:</b> --\n<b>OBSTACLE TTC:</b> --\n<b>TRACTION / SLOPE:</b> --",
            new Vector2(0f, -14f), new Vector2(390f, 118f), 13, cTextLight, TextAlignmentOptions.Left, false);

        GameObject fcLinkCard = CreatePanel("Card_Forecast_Link", rightPage1.transform, new Vector2(0f, -238f), new Vector2(416f, 250f), cCardBg);
        fcLinkCard.AddComponent<RectMask2D>();
        CreateBorder(fcLinkCard.transform, new Vector2(416f, 250f), cCyanDim, 1f);
        CreateTMP("FcLink_Title", fcLinkCard.transform, "HYBRID REALTIME LINK & GIMBAL TELEMETRY",
            new Vector2(0f, 104f), new Vector2(388f, 22f), 13, cAmber, TextAlignmentOptions.Left, true);
        ctrl.forecastLinkText = CreateTMP("FcLink_Txt", fcLinkCard.transform,
            "<b>TRANSPORT:</b> HYBRID UDP+WS STANDBY\n<b>VIDEO:</b> 480x320 CAS-GPU\n<b>ESP32 UART:</b> --",
            new Vector2(0f, -12f), new Vector2(390f, 194f), 13, cTextLight, TextAlignmentOptions.Left, false);
        rightPage1.SetActive(false);

        // =========================================================================
        // 5. BOTTOM COMMAND DECK: AUTONOMOUS MISSIONS & SPECIAL COMMANDS (2040 x 98 at Y = -486)
        //    12 buttons across [-1020..+1020] with uniform 10px gaps (ZERO HMI/BTN_SURVEY overlap!)
        // =========================================================================
        GameObject bottomPanel = CreatePanel("BottomPanel_Controls", hudRoot.transform, new Vector2(0f, -486f), new Vector2(2040f, 98f), cPanelBg);
        bottomPanel.AddComponent<RectMask2D>();
        ctrl.themePanelBackgrounds.Add(bottomPanel.GetComponent<Image>());
        CreateSciFiFrame(bottomPanel.transform, new Vector2(2040f, 98f), cCyanDim, cCyan, 20f);

        GameObject deadmanPill = CreatePanel("Deadman_Pill", bottomPanel.transform, new Vector2(-827f, 0f), new Vector2(330f, 64f), cCardBg);
        deadmanPill.AddComponent<RectMask2D>();
        CreateBorder(deadmanPill.transform, new Vector2(330f, 64f), cCyanDim, 1f);
        GameObject dmDot = CreateBox("Deadman_Dot", deadmanPill.transform, new Vector2(-144f, 0f), new Vector2(18f, 18f), cGreen);
        ctrl.deadmanIndicatorDot = dmDot.GetComponent<Image>();
        ctrl.deadmanStatusText = CreateTMP("Deadman_Txt", deadmanPill.transform,
            "ALWAYS-READY DRIVE (L-STICK + HEAD-TURN)",
            new Vector2(12f, 0f), new Vector2(280f, 52f), 13, Color.white, TextAlignmentOptions.Left, true);

        string[] btnCodes = { "BTN_SURVEY", "BTN_RTH", "BTN_RADAR_SWEEP", "BTN_SCAN", "BTN_BEACON", "BTN_CENTER", "BTN_EXT_CAM", "BTN_VIEW", "BTN_CONFIG", "BTN_ESTOP" };
        string[] btnTitles = { "AUTO-SURVEY", "RETURN HOME", "RADAR SWEEP", "SCAN [A]", "BEACON [X]", "CENTER [R3]", "[CAM] EXT/INT [Y]", "360/220 [RB]", "[CFG] CONFIG", "[!] E-STOP [B]" };
        float startX = -576f;
        float spacingX = 164f;

        for (int i = 0; i < btnCodes.Length; i++)
        {
            bool isEstop = (i == btnCodes.Length - 1);
            bool isCfg = (i == btnCodes.Length - 2);
            bool isExtToggle = (i == 6);
            Color btnColor = isEstop
                ? new Color(0.75f, 0.08f, 0.14f, 0.95f)
                : (isExtToggle ? new Color(0.0f, 0.48f, 0.38f, 0.95f)
                : (isCfg ? new Color(0.0f, 0.42f, 0.62f, 0.95f) : new Color(0.06f, 0.18f, 0.30f, 0.92f)));

            CreateButton(btnCodes[i], bottomPanel.transform, btnTitles[i],
                new Vector2(startX + i * spacingX, 0f), new Vector2(152f, 62f), btnColor, 13);
        }

        // =========================================================================
        // 6. INTERACTIVE IN-VR FRAMEWORK SETTINGS MODAL (940 x 640, Pop-up Drawer)
        // =========================================================================
        GameObject modal = CreatePanel("Framework_Settings_Modal", hudRoot.transform, new Vector2(0f, 20f), new Vector2(940f, 640f), new Color(0.01f, 0.04f, 0.09f, 0.97f));
        RectTransform modalRt = modal.GetComponent<RectTransform>();
        modalRt.localPosition = new Vector3(0f, 20f, -25f);
        CreateBorder(modal.transform, new Vector2(940f, 640f), cCyan, 2.5f);

        CreateTMP("Modal_Header", modal.transform, "[CFG] V-RESQ FRAMEWORK CONTROL & JOYSTICK CENTER",
            new Vector2(-40f, 280f), new Vector2(780f, 40f), 22, cCyan, TextAlignmentOptions.Left, true);
        CreateButton("CFG_CLOSE", modal.transform, "✖ CLOSE [START]",
            new Vector2(385f, 280f), new Vector2(140f, 40f), new Color(0.6f, 0.12f, 0.18f, 0.95f), 14);
        CreateBox("Modal_Divider", modal.transform, new Vector2(0f, 252f), new Vector2(890f, 2f), cCyanDim);

        GameObject summaryCard = CreatePanel("Summary_Card", modal.transform, new Vector2(0f, 165f), new Vector2(890f, 140f), cCardBg);
        CreateBorder(summaryCard.transform, new Vector2(890f, 140f), cCyanDim, 1f);
        ctrl.cfgSummaryText = CreateTMP("Cfg_Summary_Txt", summaryCard.transform,
            "<b>ACTIVE VIEW:</b> SURROUND CAMERA 360° (ภาพจากกล้องรอบตัว)\n" +
            "<b>JOYSTICK / CONTROLLER:</b> READY (100% FULL CONTROL)\n" +
            "<b>SURROUND RADIUS:</b> 2.8 m   |   <b>HUD DISTANCE:</b> 1.45 m   |   <b>WING ANGLE:</b> 24°\n" +
            "<b>MAX SPEED LIMIT:</b> 75%   |   <b>DRIVE MODE:</b> 100% IMMEDIATE JOYSTICK DRIVE",
            Vector2.zero, new Vector2(850f, 124f), 17, Color.white, TextAlignmentOptions.Left, false);

        Color cBtnTune = new Color(0.05f, 0.22f, 0.36f, 0.95f);
        Color cBtnAct = new Color(0.0f, 0.48f, 0.38f, 0.95f);

        CreateButton("CFG_EXT_TOGGLE", modal.transform, "[EXT] TOGGLE WORLD / CAM [Y]", new Vector2(-295f, 45f), new Vector2(285f, 52f), cBtnAct, 14);
        CreateButton("CFG_VIEW_CYCLE", modal.transform, "[CAM] CYCLE SURROUND (360/220/180)", new Vector2(0f, 45f), new Vector2(285f, 52f), cBtnTune, 14);
        CreateButton("CFG_THEME_CYCLE", modal.transform, "[THEME] CYCLE COCKPIT COLOR", new Vector2(295f, 45f), new Vector2(285f, 52f), cBtnTune, 14);

        CreateButton("CFG_RADIUS_MINUS", modal.transform, "DOME RADIUS -0.2m", new Vector2(-368f, -25f), new Vector2(140f, 50f), cBtnTune, 14);
        CreateButton("CFG_RADIUS_PLUS", modal.transform, "DOME RADIUS +0.2m", new Vector2(-222f, -25f), new Vector2(140f, 50f), cBtnTune, 14);

        CreateButton("CFG_HUDDIST_MINUS", modal.transform, "HUD DIST -0.1m", new Vector2(-72f, -25f), new Vector2(140f, 50f), cBtnTune, 14);
        CreateButton("CFG_HUDDIST_PLUS", modal.transform, "HUD DIST +0.1m", new Vector2(72f, -25f), new Vector2(140f, 50f), cBtnTune, 14);

        CreateButton("CFG_WING_MINUS", modal.transform, "WING ANGLE -4°", new Vector2(222f, -25f), new Vector2(140f, 50f), cBtnTune, 14);
        CreateButton("CFG_WING_PLUS", modal.transform, "WING ANGLE +4°", new Vector2(368f, -25f), new Vector2(140f, 50f), cBtnTune, 14);

        CreateButton("CFG_SPEED_MINUS", modal.transform, "MAX SPEED -10%", new Vector2(-368f, -95f), new Vector2(140f, 50f), cBtnTune, 14);
        CreateButton("CFG_SPEED_PLUS", modal.transform, "MAX SPEED +10%", new Vector2(-222f, -95f), new Vector2(140f, 50f), cBtnTune, 14);

        CreateButton("CFG_DEADMAN_TOGGLE", modal.transform, "TOGGLE DEADMAN REQUIREMENT", new Vector2(0f, -95f), new Vector2(285f, 50f), cBtnTune, 14);
        CreateButton("CFG_FAILOVER_TOGGLE", modal.transform, "TOGGLE MULTI-NODE FAILOVER", new Vector2(295f, -95f), new Vector2(285f, 50f), cBtnTune, 14);

        CreateButton("CFG_RECENTER", modal.transform, "[REC] RECENTER VIEW & HUD [R]", new Vector2(-295f, -175f), new Vector2(285f, 54f), cBtnAct, 15);
        CreateButton("CFG_SAVE", modal.transform, "[SAVE] SAVE PROFILE TO DISK", new Vector2(0f, -175f), new Vector2(285f, 54f), cBtnAct, 15);
        CreateButton("CFG_RESET", modal.transform, "[RESET] DEFAULT PROFILE", new Vector2(295f, -175f), new Vector2(285f, 54f), new Color(0.45f, 0.22f, 0.1f, 0.95f), 15);

        CreateTMP("Modal_Footer", modal.transform,
            "JOYSTICK CONTROLS: [L-Stick] ขับหุ่นยนต์  |  [R-Stick] หันมองรอบตัว 360° & หันกล้อง  |  [Y] สลับมองรอบนอก/กล้องรอบตัว  |  [LB] สลับหุ่นยนต์",
            new Vector2(0f, -265f), new Vector2(900f, 30f), 13, cCyan, TextAlignmentOptions.Center, false);

        ctrl.settingsModalRoot = modal;
        modal.SetActive(false);

        ctrl.WireAllInteractiveButtons();
        ctrl.ApplyFrameworkVisuals();
        surround.EnsureSurroundScreenReady(forceRebuildMesh: true);
        VResqAutoSetup.RepairActiveScene();

        EditorUtility.SetDirty(hudRoot);
        var activeScene = EditorSceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(activeScene);
        EditorSceneManager.SaveScene(activeScene);

        Selection.activeGameObject = hudRoot;
        Debug.Log($"<color=cyan>[V-ResQ Framework]</color> Rebuilt Open-Visor Surround HUD in {activeScene.path}!");
    }

    public static void RebuildAndVerifyRuntime()
    {
        // 1. Rebuild BasicScene.unity if it exists
        if (System.IO.File.Exists("Assets/Scenes/BasicScene.unity"))
        {
            EditorSceneManager.OpenScene("Assets/Scenes/BasicScene.unity");
            RebuildSceneCleanly();
            VResqAutoSetup.RepairActiveScene();
        }

        // 2. Rebuild SampleScene.unity and keep it as the active scene
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        RebuildSceneCleanly();
        VResqAutoSetup.RepairActiveScene();

        // 3. Live Runtime Verification Test inside Unity's Mono Runtime
        var client = Object.FindFirstObjectByType<VResqClient>();
        var cam = Object.FindFirstObjectByType<VResqCameraReceiver>();
        var surround = Object.FindFirstObjectByType<VResqSurroundDisplay>();

        if (client != null && cam != null && surround != null)
        {
            client.Connect();
            cam.StartStream();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 2800)
            {
                System.Threading.Thread.Sleep(40);
                client.PumpMainThreadQueue();
                cam.PumpFrameUpdate();
            }

            string nodeName = client.LatestState != null && client.LatestState.identity != null
                ? client.LatestState.identity.node_name
                : "none";
            int texW = cam.VideoTexture != null ? cam.VideoTexture.width : 0;
            int texH = cam.VideoTexture != null ? cam.VideoTexture.height : 0;

            Debug.Log($"[VRESQ_VERIFY] Connected={client.IsConnected}, ActiveRobot={client.robotIp}, NodeName={nodeName}, CamFramesDecoded={cam.FramesReceived}, HasLiveFrame={cam.HasReceivedLiveFrame}, TexSize={texW}x{texH}");

            cam.StopStream();
            client.Disconnect();
        }
    }

    private static void SetupExternal3DWorldEnvironment()
    {
        GameObject oldEnv = GameObject.Find("External_3D_World_Environment");
        if (oldEnv != null) DestroyImmediate(oldEnv);

        GameObject envRoot = new GameObject("External_3D_World_Environment");
        Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
        if (litShader == null) litShader = Shader.Find("Standard");
        Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? litShader;

        // Sleek glowing Aether Holodeck cyber-grid floor
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Tactical_Rescue_Floor";
        floor.transform.SetParent(envRoot.transform, false);
        floor.transform.position = new Vector3(0f, -0.05f, 0f);
        floor.transform.localScale = new Vector3(4.5f, 1f, 4.5f);
        Material floorMat = new Material(unlitShader);
        if (VResqCyberStyle.HoloGridFloor != null)
        {
            floorMat.mainTexture = VResqCyberStyle.HoloGridFloor;
            floorMat.mainTextureScale = new Vector2(18f, 18f);
            floorMat.color = Color.white;
        }
        else
        {
            floorMat.color = new Color(0.025f, 0.052f, 0.092f, 1f);
        }
        floor.GetComponent<Renderer>().sharedMaterial = floorMat;

        // Glowing concentric cyber-tactical radar rings around the operator seat
        float[] ringRadii = { 1.85f, 3.30f, 5.20f };
        for (int r = 0; r < ringRadii.Length; r++)
        {
            var ringObj = new GameObject("Holodeck_Ring_" + r);
            ringObj.transform.SetParent(envRoot.transform, false);
            var lr = ringObj.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            int segs = 64;
            lr.positionCount = segs;
            lr.startWidth = r == 0 ? 0.022f : 0.015f;
            lr.endWidth = lr.startWidth;
            Material ringMat = new Material(unlitShader);
            ringMat.color = r == 0 ? new Color(0f, 0.92f, 1f, 0.65f) : new Color(0f, 0.65f, 0.85f, 0.35f);
            lr.sharedMaterial = ringMat;
            for (int s = 0; s < segs; s++)
            {
                float ang = (s / (float)segs) * Mathf.PI * 2f;
                lr.SetPosition(s, new Vector3(Mathf.Cos(ang) * ringRadii[r], -0.02f, Mathf.Sin(ang) * ringRadii[r]));
            }
        }

        Vector3[] positions = {
            new Vector3(0f, 1.0f, 6.0f),
            new Vector3(6.0f, 1.0f, 0f),
            new Vector3(0f, 1.0f, -6.0f),
            new Vector3(-6.0f, 1.0f, 0f)
        };
        Color[] colors = {
            new Color(0f, 0.95f, 1f, 1f),
            new Color(0.05f, 1f, 0.62f, 1f),
            new Color(1f, 0.72f, 0.14f, 1f),
            new Color(0.55f, 0.45f, 1f, 1f)
        };
        string[] names = { "Beacon_North_Front", "Beacon_East_Right", "Beacon_South_Rear", "Beacon_West_Left" };

        for (int i = 0; i < 4; i++)
        {
            GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillar.name = names[i];
            pillar.transform.SetParent(envRoot.transform, false);
            pillar.transform.position = positions[i];
            pillar.transform.localScale = new Vector3(0.14f, 1.35f, 0.14f);
            Material m = new Material(unlitShader);
            m.color = colors[i];
            pillar.GetComponent<Renderer>().sharedMaterial = m;
        }
    }

    private static void CreateSciFiFrame(Transform parent, Vector2 size, Color borderColor, Color accentColor, float bracketLen)
    {
        CreateBorder(parent, size, borderColor, 1.5f);
        float halfW = size.x * 0.5f;
        float halfH = size.y * 0.5f;
        CreateBox("SciFi_TopGlow", parent, new Vector2(0f, halfH - 1.5f), new Vector2(size.x * 0.52f, 3f), accentColor);
        CreateBox("SciFi_BotAccent", parent, new Vector2(0f, -halfH + 1.5f), new Vector2(size.x * 0.24f, 2f), new Color(accentColor.r, accentColor.g, accentColor.b, 0.65f));
        CreateCornerBracket(parent, new Vector2(-halfW + 1f, halfH - 1f), new Vector2(1f, -1f), accentColor, bracketLen);
        CreateCornerBracket(parent, new Vector2(halfW - 1f, halfH - 1f), new Vector2(-1f, -1f), accentColor, bracketLen);
        CreateCornerBracket(parent, new Vector2(-halfW + 1f, -halfH + 1f), new Vector2(1f, 1f), accentColor, bracketLen);
        CreateCornerBracket(parent, new Vector2(halfW - 1f, -halfH + 1f), new Vector2(-1f, 1f), accentColor, bracketLen);
    }

    private static void CreateCornerBracket(Transform parent, Vector2 cornerPos, Vector2 dir, Color color, float len = 28f)
    {
        float thick = 2.5f;
        CreateBox("Bracket_H", parent, cornerPos + new Vector2(dir.x * len * 0.5f, 0f), new Vector2(len, thick), color);
        CreateBox("Bracket_V", parent, cornerPos + new Vector2(0f, dir.y * len * 0.5f), new Vector2(thick, len), color);
    }

    private void OnGUI()
    {
        var cfg = Object.FindFirstObjectByType<VResqFrameworkConfig>();
        if (cfg == null)
        {
            EditorGUILayout.HelpBox("No VResqFrameworkConfig found in the current scene. Click below to build the Open-Visor Surround HUD.", MessageType.Info);
            if (GUILayout.Button("Build Open-Visor Surround HUD Now", GUILayout.Height(42)))
            {
                RebuildSceneCleanly();
            }
            return;
        }

        _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);
        var p = cfg.Profile;

        GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("1. Surround Camera vs. External World (ไม่มีจอกลางบังสายตา)", headerStyle);
        EditorGUILayout.BeginVertical("box");
        p.viewMode = (SurroundViewMode)EditorGUILayout.EnumPopup("Active View Mode", p.viewMode);
        p.surroundRadius = EditorGUILayout.Slider("Surround Dome Radius (m)", p.surroundRadius, 1.6f, 5.0f);
        p.surroundHeight = EditorGUILayout.Slider("Surround Dome Height (m)", p.surroundHeight, 1.4f, 4.5f);
        p.surroundArcAngle = EditorGUILayout.Slider("Surround Arc Angle (°)", p.surroundArcAngle, 120f, 360f);

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("🌐 มองเห็นรอบนอก (External 3D World)", GUILayout.Height(28)))
        {
            var sur = Object.FindFirstObjectByType<VResqSurroundDisplay>();
            if (sur != null) sur.SetViewMode(SurroundViewMode.ExternalWorld);
        }
        if (GUILayout.Button("🎥 ภาพกล้องรอบตัว 360° (Surround 360°)", GUILayout.Height(28)))
        {
            var sur = Object.FindFirstObjectByType<VResqSurroundDisplay>();
            if (sur != null) sur.SetViewMode(SurroundViewMode.Surround360);
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.EndVertical();

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("2. Joystick / Gamepad & Teleoperation (100% Controller)", headerStyle);
        EditorGUILayout.BeginVertical("box");
        p.enableJoystickControl = EditorGUILayout.Toggle("Enable Full Joystick Control", p.enableJoystickControl);
        p.speedScale = EditorGUILayout.Slider("Default Speed Limit", p.speedScale, 0.2f, 1.0f);
        p.stickDeadzone = EditorGUILayout.Slider("Joystick Deadzone", p.stickDeadzone, 0.02f, 0.30f);
        p.lookYawSpeedDegPerSec = EditorGUILayout.Slider("360° Look Speed (°/s)", p.lookYawSpeedDegPerSec, 30f, 180f);
        p.requireDeadmanSwitch = EditorGUILayout.Toggle("Require Deadman Hold", p.requireDeadmanSwitch);
        p.collisionAlertCm = EditorGUILayout.Slider("Proximity Alert Distance (cm)", p.collisionAlertCm, 10f, 60f);
        EditorGUILayout.EndVertical();

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("3. Swarm Fleet Endpoints (Node 0, Node 1, Node 2)", headerStyle);
        EditorGUILayout.BeginVertical("box");
        p.defaultNodeIndex = EditorGUILayout.IntSlider("Default Active Node", p.defaultNodeIndex, 0, 2);
        p.autoFallbackToOnlineNode = EditorGUILayout.Toggle("Seamless Auto-Failover", p.autoFallbackToOnlineNode);

        if (p.fleetNodes != null)
        {
            for (int i = 0; i < p.fleetNodes.Length; i++)
            {
                EditorGUILayout.BeginHorizontal();
                p.fleetNodes[i].displayName = EditorGUILayout.TextField(p.fleetNodes[i].displayName, GUILayout.Width(90));
                p.fleetNodes[i].roleLabel = EditorGUILayout.TextField(p.fleetNodes[i].roleLabel, GUILayout.Width(80));
                p.fleetNodes[i].ipAddress = EditorGUILayout.TextField(p.fleetNodes[i].ipAddress);
                p.fleetNodes[i].port = EditorGUILayout.IntField(p.fleetNodes[i].port, GUILayout.Width(55));
                if (Application.isPlaying && GUILayout.Button("Switch", GUILayout.Width(60)))
                {
                    VResqClient.Instance?.SwitchToNodeIndex(i);
                }
                EditorGUILayout.EndHorizontal();
            }
        }
        EditorGUILayout.EndVertical();

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("4. Cockpit UX/UI Ergonomics & Theme", headerStyle);
        EditorGUILayout.BeginVertical("box");
        p.theme = (CockpitTheme)EditorGUILayout.EnumPopup("Cockpit Color Theme", p.theme);
        p.hudDistance = EditorGUILayout.Slider("HUD Distance from Eyes (m)", p.hudDistance, 0.85f, 2.5f);
        p.wingPanelAngle = EditorGUILayout.Slider("Left/Right Wing Angle (°)", p.wingPanelAngle, 0f, 42f);
        p.panelOpacity = EditorGUILayout.Slider("Glass Panel Opacity", p.panelOpacity, 0.4f, 0.98f);
        p.smoothFollowHead = EditorGUILayout.Toggle("Smooth Follow Head Gaze", p.smoothFollowHead);
        p.followDeadzoneAngle = EditorGUILayout.Slider("Free-Look Deadzone (°)", p.followDeadzoneAngle, 10f, 180f);
        EditorGUILayout.EndVertical();

        EditorGUILayout.Space(10);
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Apply Live to Scene", GUILayout.Height(34)))
        {
            cfg.NotifyConfigChanged();
            var hud = Object.FindFirstObjectByType<RescueRobotVRHUD>();
            if (hud != null) hud.ApplyFrameworkVisuals();
            var follow = Object.FindFirstObjectByType<TacticalHUDFollow>();
            if (follow != null) follow.SyncFromConfig();
            var sur = Object.FindFirstObjectByType<VResqSurroundDisplay>();
            if (sur != null) sur.SyncFromFrameworkConfig();
            EditorUtility.SetDirty(cfg);
        }
        if (GUILayout.Button("Save JSON Profile", GUILayout.Height(34)))
        {
            cfg.SaveProfile();
        }
        EditorGUILayout.EndHorizontal();

        if (GUILayout.Button("🔄 Clean Rebuild Open-Visor Surround HUD & Save Scene", GUILayout.Height(38)))
        {
            RebuildSceneCleanly();
        }

        EditorGUILayout.EndScrollView();
    }

    private static GameObject CreatePanel(string name, Transform parent, Vector2 pos, Vector2 size, Color color)
    {
        GameObject panel = new GameObject(name);
        panel.transform.SetParent(parent, false);
        RectTransform rect = panel.AddComponent<RectTransform>();
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;
        Image img = panel.AddComponent<Image>();
        bool largePanel = size.x >= 400f || size.y >= 400f;
        VResqCyberStyle.ApplySliced(img, largePanel ? VResqCyberStyle.PanelChamfer : VResqCyberStyle.CardBevel, color);
        return panel;
    }

    private static GameObject CreateBox(string name, Transform parent, Vector2 pos, Vector2 size, Color color)
    {
        GameObject box = new GameObject(name);
        box.transform.SetParent(parent, false);
        RectTransform rect = box.AddComponent<RectTransform>();
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;
        Image img = box.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return box;
    }

    private static void CreateBorder(Transform parent, Vector2 size, Color borderColor, float thickness)
    {
        float halfW = size.x * 0.5f;
        float halfH = size.y * 0.5f;
        CreateBox("Border_Top", parent, new Vector2(0f, halfH), new Vector2(size.x, thickness), borderColor);
        CreateBox("Border_Bottom", parent, new Vector2(0f, -halfH), new Vector2(size.x, thickness), borderColor);
        CreateBox("Border_Left", parent, new Vector2(-halfW, 0f), new Vector2(thickness, size.y), borderColor);
        CreateBox("Border_Right", parent, new Vector2(halfW, 0f), new Vector2(thickness, size.y), borderColor);
    }

    private static Image CreateProgressBar(string name, Transform parent, Vector2 pos, Vector2 size, Color fillColor, float initialFill)
    {
        GameObject bg = new GameObject(name + "_Bg");
        bg.transform.SetParent(parent, false);
        RectTransform bgRt = bg.AddComponent<RectTransform>();
        bgRt.anchoredPosition = pos;
        bgRt.sizeDelta = size;
        Image bgImg = bg.AddComponent<Image>();
        VResqCyberStyle.ApplyPill(bgImg, new Color(0.05f, 0.09f, 0.16f, 0.96f));
        bgImg.raycastTarget = false;

        GameObject fillObj = new GameObject(name + "_Fill");
        fillObj.transform.SetParent(bg.transform, false);
        RectTransform rt = fillObj.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(2f, 2f);
        rt.offsetMax = new Vector2(-2f, -2f);

        Image fillImg = fillObj.AddComponent<Image>();
        fillImg.color = fillColor;
        fillImg.type = Image.Type.Filled;
        fillImg.fillMethod = Image.FillMethod.Horizontal;
        fillImg.fillAmount = Mathf.Clamp01(initialFill);
        fillImg.raycastTarget = false;
        return fillImg;
    }

    private static TextMeshProUGUI CreateTMP(string name, Transform parent, string content, Vector2 pos, Vector2 size, int fontSize, Color color, TextAlignmentOptions align, bool bold)
    {
        GameObject txtObj = new GameObject(name);
        txtObj.transform.SetParent(parent, false);
        RectTransform rect = txtObj.AddComponent<RectTransform>();
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;

        TextMeshProUGUI tmp = txtObj.AddComponent<TextMeshProUGUI>();
        tmp.text = content;
        tmp.fontSize = fontSize;
        tmp.fontSizeMax = fontSize;
        tmp.fontSizeMin = Mathf.Max(9.5f, fontSize * 0.68f);
        tmp.enableAutoSizing = true;
        tmp.color = color;
        tmp.alignment = align;
        tmp.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        tmp.textWrappingMode = size.y >= 42f ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static GameObject CreateButton(string name, Transform parent, string label, Vector2 pos, Vector2 size, Color bgColor, int fontSize)
    {
        GameObject btnObj = new GameObject(name);
        btnObj.transform.SetParent(parent, false);
        RectTransform rect = btnObj.AddComponent<RectTransform>();
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;
        Image img = btnObj.AddComponent<Image>();
        VResqCyberStyle.ApplyButton(img, bgColor);

        Button btn = btnObj.AddComponent<Button>();
        btn.targetGraphic = img;
        ColorBlock cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1.22f, 1.24f, 1.28f, 1f);
        cb.pressedColor = new Color(0.70f, 0.95f, 1f, 1f);
        btn.colors = cb;

        Color topStripCol = bgColor.r > 0.5f && bgColor.b < 0.25f
            ? VResqCyberStyle.AccentCrimson
            : (bgColor.g > 0.4f ? VResqCyberStyle.AccentEmerald : VResqCyberStyle.AccentIce);
        CreateBox("Btn_Accent", btnObj.transform, new Vector2(0f, size.y * 0.5f - 2f), new Vector2(size.x * 0.65f, 2.2f), topStripCol);
        CreateTMP("Label", btnObj.transform, label, Vector2.zero, size, fontSize, VResqCyberStyle.TextPrimary, TextAlignmentOptions.Center, true);
        return btnObj;
    }
}
