using System;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit.UI;
using VResQ.Core;
using VResQ.Control;
using VResQ.HMI;
using VResQ.Video;

public static class VResqAutoSetup
{
    private static T Ensure<T>(GameObject root) where T : Component
    {
        return root.GetComponent<T>() ?? Undo.AddComponent<T>(root);
    }

    [MenuItem("V-ResQ/Auto Setup Components and Video Controls", false, 3)]
    public static void RepairActiveScene()
    {
        var hud = UnityEngine.Object.FindFirstObjectByType<RescueRobotVRHUD>();
        if (hud == null)
        {
            HUDBuilderEditor.RebuildSceneCleanly();
            hud = UnityEngine.Object.FindFirstObjectByType<RescueRobotVRHUD>();
        }
        GameObject root = hud.gameObject;
        var config = Ensure<VResqFrameworkConfig>(root);
        VResqXRSetup.ConfigureRig(root);
        Ensure<VResqAutoDiscovery>(root);
        Ensure<VResqClient>(root);
        var receiver = Ensure<VResqCameraReceiver>(root);
        var surround = Ensure<VResqSurroundDisplay>(root);
        var controller = Ensure<VResqTeleopController>(root);
        var follow = Ensure<TacticalHUDFollow>(root);
        var canvas = Ensure<Canvas>(root);
        canvas.renderMode = RenderMode.WorldSpace;
        Ensure<CanvasScaler>(root);
        Ensure<GraphicRaycaster>(root);
        Ensure<TrackedDeviceGraphicRaycaster>(root);
        var events = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
        if (events == null)
        {
            var eventRoot = new GameObject("EventSystem");
            Undo.RegisterCreatedObjectUndo(eventRoot, "Create VResQ EventSystem");
            events = eventRoot.AddComponent<EventSystem>();
        }
        if (events.GetComponent<BaseInputModule>() == null) Ensure<XRUIInputModule>(events.gameObject);
        var presentation = Ensure<VResqPresentationControls>(root);
        receiver.targetRawImage = hud.centerVideoScreen;
        if (receiver.targetRawImage == null) throw new InvalidOperationException("Center robot RawImage is missing");
        receiver.targetRawImage.color = Color.white;
        hud.surroundDisplay = surround;
        if (surround.externalWorldRoot == null)
            foreach (var sceneRoot in root.scene.GetRootGameObjects())
                if (sceneRoot.name == "External_3D_World_Environment") surround.externalWorldRoot = sceneRoot;
        if (Camera.main != null)
        {
            canvas.worldCamera = Camera.main;
            follow.targetCamera = Camera.main.transform;
            follow.SyncFromConfig();
            follow.ResetHUDOrientation();
            surround.targetCamera = Camera.main.transform;
            controller.cameraRigTransform = Camera.main.transform.parent ?? Camera.main.transform;
        }
        presentation.cameraShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/VResQ/Video/VResqCameraDisplay.shader");
        Transform old = root.transform.Find("Video_Data_Controls");
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
        VResqStyleAssetGenerator.EnsureAllAssetsGenerated();
        var panel = Rect("Video_Data_Controls", root.transform, new Vector2(0, -590), new Vector2(1980, 76));
        panel.gameObject.AddComponent<RectMask2D>();
        VResqCyberStyle.ApplyPanel(panel.gameObject.AddComponent<Image>(), VResqCyberStyle.BgCarbon);
        var topAccent = Rect("TopAccent", panel, new Vector2(0, 36.5f), new Vector2(1920, 2.5f)).gameObject.AddComponent<Image>();
        topAccent.color = VResqCyberStyle.AccentIceSoft;
        topAccent.raycastTarget = false;
        presentation.backgroundToggle = MakeToggle(panel, "Headset view", -840);
        presentation.monitorToggle = MakeToggle(panel, "Robot monitor", -605);
        Label(panel, "BRIGHTNESS", new Vector2(-385, 0), new Vector2(130, 32)).color = VResqCyberStyle.AccentIce;
        var sliderRect = Rect("Brightness", panel, new Vector2(-200, 0), new Vector2(200, 26));
        var rail = Rect("Rail", sliderRect, Vector2.zero, new Vector2(200, 8));
        VResqCyberStyle.ApplyPill(rail.gameObject.AddComponent<Image>(), VResqCyberStyle.BgCardElevated);
        var handle = Rect("Handle", sliderRect, Vector2.zero, new Vector2(20, 28));
        var handleImage = handle.gameObject.AddComponent<Image>();
        VResqCyberStyle.ApplyButton(handleImage, VResqCyberStyle.AccentIce);
        var slider = sliderRect.gameObject.AddComponent<Slider>();
        slider.minValue = .5f;
        slider.maxValue = 2f;
        slider.handleRect = handle;
        slider.targetGraphic = handleImage;
        slider.value = config.Profile.cameraBrightness;
        presentation.brightnessSlider = slider;
        presentation.nextCameraButton = MakeButton(panel, "Next camera", 10);
        presentation.autoCameraButton = MakeButton(panel, "Auto camera", 176);
        presentation.statusText = Label(panel, "Camera waiting | Headset view waiting", new Vector2(515, 0), new Vector2(470, 50));
        presentation.statusText.fontSize = 14;
        presentation.statusText.color = VResqCyberStyle.TextMuted;
        var reset = Rect("Reset diagnostics", panel, new Vector2(865, 0), new Vector2(166, 40));
        var resetImage = reset.gameObject.AddComponent<Image>();
        VResqCyberStyle.ApplyButton(resetImage, VResqCyberStyle.BtnBase);
        presentation.resetDiagnostics = reset.gameObject.AddComponent<Button>();
        presentation.resetDiagnostics.targetGraphic = resetImage;
        var resetLbl = Label(reset, "Reset counters", Vector2.zero, new Vector2(152, 32));
        resetLbl.fontSize = 14;
        resetLbl.alignment = TextAlignmentOptions.Center;
        presentation.backgroundToggle.SetIsOnWithoutNotify(config.Profile.headsetPassthrough);
        presentation.monitorToggle.SetIsOnWithoutNotify(config.Profile.robotMonitorVisible);
        VResqOperationsBuilder.Configure(hud);
        VResqAttitudeBuilder.Configure(hud);
        VResqHMIBuilder.Configure(hud);
        EditorUtility.SetDirty(presentation);
        EditorUtility.SetDirty(receiver);
        EditorUtility.SetDirty(surround);
        EditorUtility.SetDirty(hud);
        EditorSceneManager.MarkSceneDirty(root.scene);
        EditorSceneManager.SaveScene(root.scene);
        Debug.Log("[VRESQ_SETUP] Components and video controls wired successfully");
    }

    public static void BuildConfiguredScenes()
    {
        foreach (string path in new[] { "Assets/Scenes/BasicScene.unity", "Assets/Scenes/SampleScene.unity" })
        {
            if (!System.IO.File.Exists(path)) continue;
            EditorSceneManager.OpenScene(path);
            RepairActiveScene();
        }
    }

    public static void RecoverVideoAndBuild()
    {
        BuildConfiguredScenes();
        foreach (string path in new[] { "Assets/Scenes/BasicScene.unity", "Assets/Scenes/SampleScene.unity" })
        {
            if (!System.IO.File.Exists(path)) continue;
            EditorSceneManager.OpenScene(path);
            var config = UnityEngine.Object.FindFirstObjectByType<VResqFrameworkConfig>();
            config.Profile.backgroundVisible = true;
            config.Profile.robotMonitorVisible = true;
            config.Profile.viewMode = SurroundViewMode.Surround360;
            config.NotifyConfigChanged();
            EditorSceneManager.MarkSceneDirty(config.gameObject.scene);
            EditorSceneManager.SaveScene(config.gameObject.scene);
        }
        VResqVideoRecoveryChecks.VerifyLiveCamera();
        BuildWindows();
    }

    [MenuItem("V-ResQ/Rebuild Futuristic HUD + Verify + Build Windows", false, 5)]
    public static void RebuildFuturisticAndBuildWindows()
    {
        if (System.IO.File.Exists("Assets/Scenes/BasicScene.unity"))
        {
            EditorSceneManager.OpenScene("Assets/Scenes/BasicScene.unity");
            HUDBuilderEditor.RebuildSceneCleanly();
        }
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        HUDBuilderEditor.RebuildSceneCleanly();
        UnifiedOperationV3Editor.IntegrateIntoSampleScene();
        BuildConfiguredScenes();
        VResqParityAndGasTests.RunAll();
        BuildWindows();
    }

    [MenuItem("V-ResQ/Auto Build Windows Operator", false, 4)]
    public static void BuildWindows()
    {
        BuildConfiguredScenes();
        VResqRegressionChecks.VerifyScene();
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var target = UnityEditor.Build.NamedBuildTarget.Standalone;
        var previousBackend = PlayerSettings.GetScriptingBackend(target);
        try
        {
            PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.Mono2x);
            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/SampleScene.unity" },
                locationPathName = "Builds/Windows/VResQ-Operator.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            if (result.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidOperationException("Windows build failed");
        }
        finally { PlayerSettings.SetScriptingBackend(target, previousBackend); }
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static TextMeshProUGUI Label(Transform parent, string text, Vector2 position, Vector2 size)
    {
        var label = Rect(text, parent, position, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = 18;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.raycastTarget = false;
        return label;
    }

    private static Toggle MakeToggle(Transform parent, string name, float x)
    {
        var root = Rect(name, parent, new Vector2(x, 0), new Vector2(215, 38));
        var box = Rect("Box", root, new Vector2(-92, 0), new Vector2(26, 26)).gameObject.AddComponent<Image>();
        VResqCyberStyle.ApplyCard(box, VResqCyberStyle.BgCardElevated);
        var mark = Rect("Check", box.transform, Vector2.zero, new Vector2(16, 16)).gameObject.AddComponent<Image>();
        mark.color = VResqCyberStyle.AccentEmerald;
        mark.raycastTarget = false;
        Label(root, name, new Vector2(18, 0), new Vector2(178, 36)).fontSize = 16;
        var toggle = root.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = box;
        toggle.graphic = mark;
        return toggle;
    }

    private static Button MakeButton(Transform parent, string name, float x)
    {
        var rect = Rect(name, parent, new Vector2(x, 0), new Vector2(138, 40));
        var image = rect.gameObject.AddComponent<Image>();
        VResqCyberStyle.ApplyButton(image, VResqCyberStyle.BtnBase);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var lbl = Label(rect, name, Vector2.zero, new Vector2(128, 32));
        lbl.fontSize = 14;
        lbl.alignment = TextAlignmentOptions.Center;
        return button;
    }
}
