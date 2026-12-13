using System;
using System.IO;
using UnityEngine;
using UnityEngine.Events;
using VResQ.Video;

namespace VResQ.Core
{
    public enum CockpitTheme
    {
        CyberCyan = 0,
        EmeraldRescue = 1,
        AmberHazard = 2,
        CrimsonOps = 3
    }

    [Serializable]
    public class RobotNodeEndpoint
    {
        public string displayName = "NODE ZERO";
        public string roleLabel = "LEADER";
        public string ipAddress = "";
        public string nodeUid = "";
        public int port = 8000;

        [NonSerialized] public bool isOnline = false;
        [NonSerialized] public float lastRttMs = 0f;
        [NonSerialized] public string remoteNodeName = "";
        [NonSerialized] public string remoteRole = "";
        [NonSerialized] public float detectorFps = 0f;
    }

    [Serializable]
    public class VResqProfileData
    {
        // 1. Network & Swarm Fleet
        public RobotNodeEndpoint[] fleetNodes = Array.Empty<RobotNodeEndpoint>();
        public int defaultNodeIndex = 0;
        public bool autoFallbackToOnlineNode = true;
        public float fleetProbeIntervalSec = 2.5f;

        // 2. Surround Panoramic Camera vs External World View + Center Robot Monitor
        public SurroundViewMode viewMode = SurroundViewMode.ExternalWorld;
        public float surroundRadius = 1.95f;
        public float surroundHeight = 2.4f;
        public float surroundArcAngle = 360f;
        public float surroundVerticalOffset = 0.0f;
        public bool showCenterMonitorInSurround = true;
        public bool backgroundVisible = true;
        public bool headsetPassthrough = true;
        public bool robotMonitorVisible = true;
        public float cameraBrightness = 1.2f;
        public float centerMonitorOpacityInSurround = 1.0f;

        // 3. HUD Ergonomics & Visual Theme
        public int profileSchemaVersion = 7;
        public CockpitTheme theme = CockpitTheme.CyberCyan;
        public float hudDistance = 1.06f;
        public float hudHeightOffset = -0.02f;
        public float hudScale = 0.00084f;
        public float wingPanelAngle = 26f;
        public float panelOpacity = 0.93f;
        public bool smoothFollowHead = true;
        public float followDeadzoneAngle = 18f;
        public bool headTurnFollowsHud = true;
        public float headTurnGain = 0.85f;

        // 4. Joystick / Gamepad & Teleoperation Control
        public bool enableJoystickControl = true;
        public float speedScale = 0.80f;
        public float stickDeadzone = 0.06f;
        public bool questGripRequired = false;
        public bool invertDrive = false;
        public bool invertSteering = false;
        public float steeringSensitivity = 1.15f;
        public QuestButtonAction questA = QuestButtonAction.HeadsetView;
        public QuestButtonAction questX = QuestButtonAction.NextCamera;
        public QuestButtonAction questY = QuestButtonAction.OperatorMenu;
        public QuestButtonAction questRightClick = QuestButtonAction.CenterServo;
        public bool rightStickControlsLookAndGimbal = false;
        public float lookYawSpeedDegPerSec = 95f;
        public bool requireDeadmanSwitch = false;
        public int servoStepDeg = 5;
        public float collisionAlertCm = 25f;
        public float collisionCautionCm = 55f;
    }

    /// <summary>
    /// Central Framework Configuration Manager for V-ResQ Unity Teleoperation.
    /// Allows real-time customization in Inspector, Editor Window, and In-VR Settings UI with JSON persistence.
    /// </summary>
    [ExecuteAlways]
    public class VResqFrameworkConfig : MonoBehaviour
    {
        public static VResqFrameworkConfig Instance { get; private set; }

        [Header("--- Active Framework Profile ---")]
        public VResqProfileData Profile = new VResqProfileData();

        [Header("--- Events ---")]
        public UnityEvent OnConfigChanged = new UnityEvent();

        private string ConfigFilePath => Path.Combine(Application.persistentDataPath, "vresq_framework_config.json");

        private void OnEnable()
        {
            Instance = this;
        }

        private void Awake()
        {
            Instance = this;
            if (Application.isPlaying)
            {
                LoadProfile();
            }
        }

        public void NotifyConfigChanged()
        {
            Profile.speedScale = FiniteClamp(Profile.speedScale, .75f, .2f, 1f);
            Profile.stickDeadzone = FiniteClamp(Profile.stickDeadzone, .1f, .05f, .5f);
            Profile.steeringSensitivity = FiniteClamp(Profile.steeringSensitivity, 1f, .2f, 1.5f);
            Profile.cameraBrightness = float.IsNaN(Profile.cameraBrightness) || float.IsInfinity(Profile.cameraBrightness)
                ? 1.2f : Mathf.Clamp(Profile.cameraBrightness, 0.5f, 2f);
            OnConfigChanged?.Invoke();
        }

        private static float FiniteClamp(float value, float fallback, float min, float max) =>
            float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);

        public void SaveProfile()
        {
            try
            {
                string json = JsonUtility.ToJson(Profile, true);
                File.WriteAllText(ConfigFilePath, json);
                Debug.Log($"<color=cyan>[VResqConfig]</color> Saved profile to {ConfigFilePath}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VResqConfig] Could not save profile: {ex.Message}");
            }
            NotifyConfigChanged();
        }

        public void LoadProfile()
        {
            try
            {
                if (File.Exists(ConfigFilePath))
                {
                    string json = File.ReadAllText(ConfigFilePath);
                    JsonUtility.FromJsonOverwrite(json, Profile);
                    if (Profile.profileSchemaVersion < 5)
                    {
                        Profile.profileSchemaVersion = 5;
                        if (Profile.hudDistance > 1.06f) Profile.hudDistance = 1.04f;
                        Profile.hudHeightOffset = -0.02f;
                        if (Profile.hudScale < 0.00088f) Profile.hudScale = 0.00088f;
                        if (Profile.wingPanelAngle < 30f) Profile.wingPanelAngle = 32f;
                        if (Profile.surroundRadius > 2.05f) Profile.surroundRadius = 1.95f;
                        Profile.panelOpacity = Mathf.Max(Profile.panelOpacity, 0.93f);
                        Profile.questGripRequired = false;
                        if (Profile.stickDeadzone > 0.07f) Profile.stickDeadzone = 0.06f;
                        if (Profile.steeringSensitivity < 1.1f) Profile.steeringSensitivity = 1.15f;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VResqConfig] Could not load profile: {ex.Message}");
            }

            if (Profile.fleetNodes == null) Profile.fleetNodes = Array.Empty<RobotNodeEndpoint>();

            NotifyConfigChanged();
        }

        public void ResetToDefaults()
        {
            Profile = new VResqProfileData();
            SaveProfile();
        }

        public Color GetPrimaryThemeColor()
        {
            return Profile.theme switch
            {
                CockpitTheme.CyberCyan => new Color(0.17f, 0.91f, 1.00f, 1f),
                CockpitTheme.EmeraldRescue => new Color(0.04f, 0.96f, 0.62f, 1f),
                CockpitTheme.AmberHazard => new Color(1.00f, 0.62f, 0.16f, 1f),
                CockpitTheme.CrimsonOps => new Color(1.00f, 0.22f, 0.34f, 1f),
                _ => new Color(0.17f, 0.91f, 1.00f, 1f)
            };
        }

        public Color GetPanelBackgroundColor()
        {
            float a = Mathf.Clamp(Profile.panelOpacity, 0.5f, 0.98f);
            return Profile.theme switch
            {
                CockpitTheme.CyberCyan => new Color(0.024f, 0.036f, 0.068f, a),
                CockpitTheme.EmeraldRescue => new Color(0.018f, 0.048f, 0.052f, a),
                CockpitTheme.AmberHazard => new Color(0.055f, 0.038f, 0.022f, a),
                CockpitTheme.CrimsonOps => new Color(0.062f, 0.022f, 0.034f, a),
                _ => new Color(0.024f, 0.036f, 0.068f, a)
            };
        }
    }
}
