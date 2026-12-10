using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.XR;
using VResQ.Core;
using VResQ.Video;
namespace VResQ.Control
{
    /// <summary>
    /// Universal 100% Joystick / Gamepad / XR Controller / Keyboard Teleoperation Controller.
    /// Supports Xbox, PlayStation, Generic USB Joysticks, Flight Sticks, OpenXR Hand Controllers, and Keyboard/Mouse.
    /// Provides full robot driving, 360° surround look, view switching (External World vs Surround Camera), and swarm switching.
    /// </summary>
    public class VResqTeleopController : MonoBehaviour
    {
        public static VResqTeleopController Instance { get; private set; }

        [Header("Drive Dynamics")]
        [Range(0.2f, 1.0f)] public float speedScale = 0.75f;
        public float commandRateHz = 20f;
        public float stickDeadzone = 0.10f;

        [Header("360° Free-Look & Camera Gimbal")]
        public Transform cameraRigTransform;
        public float lookYawSpeed = 95f;
        public float lookPitchSpeed = 65f;
        public int currentServoDeg = 90;
        public int servoStep = 5;

        [Header("Deadman Safety")]
        [Tooltip("When false (default), Joystick/WASD drives immediately")]
        public bool requireDeadmanSwitch = false;
        [SerializeField] private bool isDeadmanActive = true;
        public bool IsDeadmanActive => isDeadmanActive;

        [Header("Live Controller Diagnostics (Read-Only)")]
        [SerializeField] private string activeControllerName = "SCANNING CONTROLLERS...";
        public string ActiveControllerName => activeControllerName;

        [SerializeField] private bool hasPhysicalJoystick = false;
        public bool HasPhysicalJoystick => hasPhysicalJoystick;

        [SerializeField] private Vector2 liveDriveStick = Vector2.zero;
        public Vector2 LiveDriveStick => liveDriveStick;

        [SerializeField] private Vector2 liveLookStick = Vector2.zero;
        public Vector2 LiveLookStick => liveLookStick;

        [SerializeField] private float effectiveSpeedScale = 0.75f;
        public float EffectiveSpeedScale => effectiveSpeedScale;

        [SerializeField] private int simulatedLeftPwm = 0;
        public int SimulatedLeftPwm => simulatedLeftPwm;

        [SerializeField] private int simulatedRightPwm = 0;
        public int SimulatedRightPwm => simulatedRightPwm;

        [SerializeField] private Vector2 simulatedPose = Vector2.zero;
        public Vector2 SimulatedPose => simulatedPose;

        [SerializeField] private float simulatedHeadingDeg = 0f;
        public float SimulatedHeadingDeg => simulatedHeadingDeg;

        private float _lastSendTime = 0f;
        private bool _wasMoving = false;
        public bool DriveArmed { get; private set; }
        public bool PendingArmRequest { get; private set; }
        public bool NeutralRequired { get; private set; }
        public string DriveStatus { get; private set; } = "DISARMED";
        public Vector2 VirtualDriveInput { get; private set; }
        public bool VirtualDriveActive { get; private set; }
        private string armedTarget;
        private float _pendingArmDeadline = 0f;
        private bool _pendingArmSwitchToLive = false;

        private float _nextObstacleHapticAt = 0f;

        /// <summary>
        /// Sets hold-to-drive virtual D-Pad input (from VR pointer / Desktop Web-parity deck).
        /// Strictly requires DriveArmed and rejects non-finite axes; automatically zeroed on release/disarm.
        /// </summary>
        public bool SetVirtualDrive(float linear, float angular)
        {
            if (float.IsNaN(linear) || float.IsInfinity(linear) || float.IsNaN(angular) || float.IsInfinity(angular))
            {
                ClearVirtualDrive();
                return false;
            }
            if (!DriveArmed)
            {
                ClearVirtualDrive();
                DriveStatus = "DISARMED - arm drive before using D-Pad";
                return false;
            }
            VirtualDriveInput = new Vector2(Mathf.Clamp(angular, -1f, 1f), Mathf.Clamp(linear, -1f, 1f));
            VirtualDriveActive = VirtualDriveInput.sqrMagnitude > 0.0001f;
            return true;
        }

        public void ClearVirtualDrive()
        {
            VirtualDriveInput = Vector2.zero;
            VirtualDriveActive = false;
        }

        public void SetDriveArmed(bool armed)
        {
            bool wasArmedOrPending = DriveArmed || PendingArmRequest;
            if (!armed)
            {
                PendingArmRequest = false;
                _pendingArmSwitchToLive = false;
            }
            if (armed && Camera.main != null && Camera.main.GetComponent<VResqHeadsetPassthrough>()?.Isolated == true)
            { DriveStatus = "Cannot arm during headset-only test"; return; }
            var client = GetComponent<VResqClient>() != null ? GetComponent<VResqClient>() : VResqClient.Instance;
            if (armed && client != null)
            {
                var regNode = client.ActiveRegistryEntry;
                if (regNode != null && (regNode.hasDuplicateUidConflict || regNode.state == VResqNodeState.IdentityMismatch))
                {
                    PendingArmRequest = false;
                    DriveStatus = "Cannot arm: " + (regNode.hasDuplicateUidConflict ? "duplicate_uid_conflict" : "identity_mismatch");
                    if (Application.isPlaying) VResQ.HMI.VResqHMIFeedback.Instance?.PlayWarningPulse();
                    return;
                }
                if (client.LatestState != null && (client.LatestState.estop || (client.LatestState.safety != null && client.LatestState.safety.estop_latched)))
                {
                    PendingArmRequest = false;
                    DriveStatus = "Cannot arm: E-STOP latched — click RESET ESTOP [G] first";
                    if (Application.isPlaying) VResQ.HMI.VResqHMIFeedback.Instance?.PlayWarningPulse();
                    return;
                }
                bool isSim = client.LatestState != null && (client.LatestState.hw_mode == "SIM" || client.LatestState.hw_mode == "UNITY-SIM");
                if (client.LatestState != null && !client.LatestState.motion_authorized && !client.LatestState.esp32_online && !isSim)
                {
                    PendingArmRequest = false;
                    DriveStatus = "Cannot arm: ESP32 Serial offline — check USB/UART cable";
                    if (Application.isPlaying) VResQ.HMI.VResqHMIFeedback.Instance?.PlayWarningPulse();
                    return;
                }
                if (client.ControlAuthenticated && (!client.ControlLeaseRequested || !client.IsMotionAuthorizedForMe))
                {
                    client.RequestControlLease(takeover: true);
                    if (!client.IsMotionAuthorizedForMe)
                    {
                        PendingArmRequest = true;
                        _pendingArmDeadline = Time.unscaledTime + 2.5f;
                        var ops = GetComponent<VResqOperationsPanel>();
                        _pendingArmSwitchToLive = ops != null && ops.ActiveTab == "Controls";
                        armedTarget = client.robotIp + ":" + client.port;
                        DriveStatus = client.ControlHeldByOtherOperator
                            ? "TAKING OVER LEASE FROM WEB/OTHER OPERATOR..."
                            : "REQUESTING CONTROL LEASE...";
                        return;
                    }
                }
            }
            if (armed && (client == null || !client.ControlAuthenticated || client.LatestState == null || !client.IsMotionAuthorizedForMe || client.StateAgeSeconds > 1.2f))
            {
                PendingArmRequest = false;
                if (client == null || string.IsNullOrEmpty(client.robotIp))
                    DriveStatus = "Cannot arm: no robot selected";
                else if (!client.ControlAuthenticated)
                    DriveStatus = string.IsNullOrEmpty(client.LastWebSocketError)
                        ? "Cannot arm: WebSocket not authenticated"
                        : "Cannot arm: WS error (" + client.LastWebSocketError + ")";
                else if (client.ControlHeldByOtherOperator)
                    DriveStatus = "Cannot arm: another operator is actively moving the robot";
                else if (client.StateAgeSeconds > 1.2f)
                    DriveStatus = "Cannot arm: telemetry stale (>1.2s)";
                else
                    DriveStatus = "Cannot arm: link / lease / safety / telemetry unavailable";
                if (Application.isPlaying) VResQ.HMI.VResqHMIFeedback.Instance?.PlayWarningPulse();
                return;
            }
            PendingArmRequest = false;
            bool changed = DriveArmed != armed;
            DriveArmed = armed;
            NeutralRequired = armed;
            if (!armed) ClearVirtualDrive();
            armedTarget = client != null ? client.robotIp + ":" + client.port : "";
            DriveStatus = armed ? "ARMED - release stick to neutral" : "DISARMED";
            if (armed && _pendingArmSwitchToLive)
            {
                _pendingArmSwitchToLive = false;
                GetComponent<VResqOperationsPanel>()?.Show("Live");
            }
            if (Application.isPlaying && changed)
            {
                if (armed) VResQ.HMI.VResqHMIFeedback.Instance?.PlayArmChime();
                else VResQ.HMI.VResqHMIFeedback.Instance?.PlayDisarmChime();
            }
            if (!armed)
            {
                _wasMoving = false;
                client?.StopOperatorMotion();
                client?.SendDriveCommand(0, 0, currentServoDeg, speedScale);
                if (wasArmedOrPending)
                    client?.ReleaseControlLeaseOnDisarm();
            }
        }

        public bool TryCompletePendingArm(VResqClient activeClient)
        {
            if (!PendingArmRequest) return false;
            if (activeClient == null || armedTarget != activeClient.robotIp + ":" + activeClient.port)
            {
                PendingArmRequest = false;
                DriveStatus = "DISARMED";
                return false;
            }
            if (activeClient.LatestState != null && (activeClient.LatestState.estop || (activeClient.LatestState.safety != null && activeClient.LatestState.safety.estop_latched)))
            {
                PendingArmRequest = false;
                DriveStatus = "Cannot arm: E-STOP latched — click RESET ESTOP [G] first";
                return false;
            }
            if (Time.unscaledTime > _pendingArmDeadline)
            {
                PendingArmRequest = false;
                DriveStatus = activeClient.ControlHeldByOtherOperator
                    ? "Arm blocked — other operator is actively driving"
                    : "Arm timed out — check lease / E-STOP / ESP32 link";
                return false;
            }
            if (activeClient.ControlAuthenticated && activeClient.LatestState != null &&
                activeClient.IsMotionAuthorizedForMe && activeClient.StateAgeSeconds <= 1.2f)
            {
                SetDriveArmed(true);
                return DriveArmed;
            }
            return false;
        }

        private void OnApplicationFocus(bool focus) { if (!focus) { ClearVirtualDrive(); SetDriveArmed(false); } }
        private void OnDisable() { ClearVirtualDrive(); if (Application.isPlaying) SetDriveArmed(false); }
        private int _lastSentServoDeg = 90;
        private float _servoFloatDeg = 90f;
        private float _cameraLookYaw = 0f;
        private float _cameraLookPitch = 0f;
        private readonly List<UnityEngine.XR.InputDevice> _xrDevices = new List<UnityEngine.XR.InputDevice>();

        // Edge-trigger states for generic USB joystick buttons
        private readonly bool[] _prevGenericButtons = new bool[16];

        private void Awake()
        {
            Instance = this;
            _servoFloatDeg = currentServoDeg;
        }

        private void Start()
        {
            FindCameraRig();
            SyncFromConfig();
            if (VResqFrameworkConfig.Instance != null)
            {
                VResqFrameworkConfig.Instance.OnConfigChanged.AddListener(SyncFromConfig);
            }
        }

        private void OnDestroy()
        {
            if (VResqFrameworkConfig.Instance != null)
            {
                VResqFrameworkConfig.Instance.OnConfigChanged.RemoveListener(SyncFromConfig);
            }
        }

        private void FindCameraRig()
        {
            if (cameraRigTransform != null) return;
            if (Camera.main != null)
            {
                // Prefer rotating Camera Offset or Main Camera parent if inside XR Origin
                if (Camera.main.transform.parent != null)
                    cameraRigTransform = Camera.main.transform.parent;
                else
                    cameraRigTransform = Camera.main.transform;
            }
        }

        public void SyncFromConfig()
        {
            var cfg = VResqFrameworkConfig.Instance;
            if (cfg != null)
            {
                speedScale = cfg.Profile.speedScale;
                stickDeadzone = cfg.Profile.stickDeadzone;
                lookYawSpeed = cfg.Profile.lookYawSpeedDegPerSec;
                requireDeadmanSwitch = cfg.Profile.requireDeadmanSwitch;
                servoStep = cfg.Profile.servoStepDeg;
            }
        }

        private void Update()
        {
            DetectConnectedControllers();
            ProcessAllInputsAndDrive();
        }

        private void DetectConnectedControllers()
        {
            Gamepad gp = Gamepad.current;
            if (gp != null)
            {
                hasPhysicalJoystick = true;
                activeControllerName = !string.IsNullOrEmpty(gp.displayName) ? gp.displayName.ToUpper() : "GAMEPAD CONTROLLER";
                return;
            }

            Joystick js = Joystick.current;
            if (js != null)
            {
                hasPhysicalJoystick = true;
                activeControllerName = !string.IsNullOrEmpty(js.displayName) ? js.displayName.ToUpper() : "USB JOYSTICK";
                return;
            }

            // Check InputSystem devices for any generic HID controller with axes
            foreach (var dev in InputSystem.devices)
            {
                if (dev is Gamepad || dev is Joystick)
                {
                    hasPhysicalJoystick = true;
                    activeControllerName = dev.displayName.ToUpper();
                    return;
                }
            }

            try
            {
                _xrDevices.Clear();
                InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller, _xrDevices);
                if (_xrDevices.Count > 0)
                {
                    hasPhysicalJoystick = true;
                    activeControllerName = $"VR HAND CONTROLLERS ({_xrDevices.Count})";
                    return;
                }
            }
            catch { }

            hasPhysicalJoystick = false;
            activeControllerName = "KEYBOARD & MOUSE (PLUG IN JOYSTICK ANYTIME)";
        }

        private void ProcessAllInputsAndDrive()
        {
            float linear = 0f;
            float angular = 0f;
            float lookX = 0f;
            float lookY = 0f;
            bool buzzer = false;
            bool estop = false;
            bool gripOrShift = false;
            float speedModifier = 1.0f;
            var quest = GetComponent<VResqQuestInput>();
            VResqQuestInput.Frame xrInput = default;
            bool questActive = quest != null && quest.Sample(this, out xrInput);

            // =====================================================================
            // 1. STANDARD GAMEPAD (Xbox / PlayStation / Switch Pro / XInput / 8BitDo)
            // =====================================================================
            var profile = VResqFrameworkConfig.Instance != null ? VResqFrameworkConfig.Instance.Profile : null;
            float cfgSteering = profile != null ? profile.steeringSensitivity : 1.0f;
            bool cfgInvDrive = profile != null && profile.invertDrive;
            bool cfgInvSteer = profile != null && profile.invertSteering;

            Gamepad gp = Gamepad.current;
            if (gp != null && !questActive)
            {
                Vector2 shapedL = VResqQuestInput.ShapeDrive(gp.leftStick.ReadValue(), stickDeadzone, cfgSteering, cfgInvDrive, cfgInvSteer);
                linear += shapedL.y;
                angular += shapedL.x;

                Vector2 rStick = gp.rightStick.ReadValue();
                if (rStick.magnitude > stickDeadzone)
                {
                    lookX += rStick.x;
                    lookY += rStick.y;
                }

                // Triggers: RT = Turbo Boost (100%), LT = Precision Crawl (45%) & Special Combo Modifier
                float rt = gp.rightTrigger.ReadValue();
                float lt = gp.leftTrigger.ReadValue();
                bool ltHeld = lt > 0.35f;
                if (rt > 0.15f)
                {
                    gripOrShift = true;
                    speedModifier = Mathf.Lerp(1.0f, 1.35f, rt);
                }
                else if (lt > 0.15f)
                {
                    gripOrShift = true;
                    speedModifier = Mathf.Lerp(1.0f, 0.45f, lt);
                }

                // Bumpers: RB = Cycle View Mode (360/220/180/External), LB = Switch Robot Node
                if (gp.rightShoulder.wasPressedThisFrame)
                {
                    VResqSurroundDisplay.Instance?.CycleNextViewMode();
                }
                if (gp.leftShoulder.wasPressedThisFrame)
                {
                    SetDriveArmed(false);
                    CycleNextFleetNode();
                }

                // Face Buttons (Hold LT for Special Ops Shortcuts!):
                if (gp.buttonNorth.wasPressedThisFrame)
                {
                    if (ltHeld) VResQ.HMI.VResqSpecialCommandsPanel.Instance?.ToggleDrawer();
                    else VResqSurroundDisplay.Instance?.ToggleExternalVsCamera();
                }
                // B / Circle (Button East): Emergency Stop + Disarm
                if (gp.buttonEast.wasPressedThisFrame)
                {
                    estop = true;
                    SetDriveArmed(false);
                    VResQ.HMI.VResqHMIFeedback.Instance?.PlayWarningPulse();
                    VResQ.HMI.VResqHMIFeedback.Instance?.ShowToast("GAMEPAD E-STOP", "Emergency halt triggered [B]", new Color(1f, 0.22f, 0.28f), 2.8f);
                }
                // X / Square (Button West): LT+X = Radar Sweep, X hold = Horn/Buzzer
                if (ltHeld && gp.buttonWest.wasPressedThisFrame)
                {
                    VResqClient.Instance?.SendActionCommand("radar_sweep");
                    VResQ.HMI.VResqHMIFeedback.Instance?.ShowToast("GAMEPAD SPECIAL: RADAR SWEEP", "LT + X triggered sonar scan", new Color(0f, 0.92f, 1f), 2.2f);
                }
                else if (!ltHeld && gp.buttonWest.isPressed)
                {
                    buzzer = true;
                }
                // A / Cross (Button South): LT+A = Reset E-STOP, A = Autonomous Area Scan
                if (gp.buttonSouth.wasPressedThisFrame)
                {
                    if (ltHeld)
                    {
                        VResqClient.Instance?.ResetEstop();
                        VResQ.HMI.VResqHMIFeedback.Instance?.PlayArmChime();
                        VResQ.HMI.VResqHMIFeedback.Instance?.ShowToast("RESET E-STOP", "LT + A cleared E-STOP latch", new Color(0.1f, 1f, 0.55f), 2.2f);
                    }
                    else
                    {
                        ActionScan();
                    }
                }

                // D-Pad: Up/Down = Adjust Speed Limit, Left/Right = Gimbal Servo Pan
                if (gp.dpad.up.wasPressedThisFrame) AdjustSpeedScale(+0.10f);
                if (gp.dpad.down.wasPressedThisFrame) AdjustSpeedScale(-0.10f);
                if (gp.dpad.left.isPressed) _servoFloatDeg = Mathf.Clamp(_servoFloatDeg - 60f * Time.deltaTime, 20f, 160f);
                if (gp.dpad.right.isPressed) _servoFloatDeg = Mathf.Clamp(_servoFloatDeg + 60f * Time.deltaTime, 20f, 160f);

                // Stick Clicks & Menu/Start/Select:
                // L3 (Left Stick Click): ARM / DISARM DRIVE (matches Quest LClick!)
                if (gp.leftStickButton.wasPressedThisFrame)
                {
                    SetDriveArmed(!DriveArmed);
                    VResQ.HMI.VResqHMIFeedback.Instance?.ShowToast(
                        DriveArmed ? "JOYSTICK ARMED [L3]" : "JOYSTICK DISARMED [L3]",
                        DriveStatus,
                        DriveArmed ? new Color(0.1f, 1f, 0.55f) : new Color(1f, 0.78f, 0.18f), 2.4f);
                }
                if (gp.rightStickButton.wasPressedThisFrame)
                {
                    ActionCenter();
                    ResetLookOrientation();
                }
                if (gp.selectButton.wasPressedThisFrame)
                {
                    var hud = FindFirstObjectByType<RescueRobotVRHUD>();
                    if (hud != null) hud.ToggleHudDensity();
                }
                if (gp.startButton.wasPressedThisFrame)
                {
                    var specialPanel = VResQ.HMI.VResqSpecialCommandsPanel.Instance;
                    if (specialPanel != null) specialPanel.ToggleDrawer();
                    else
                    {
                        var hud = FindFirstObjectByType<RescueRobotVRHUD>();
                        if (hud != null) hud.ToggleSettingsModal();
                    }
                }
            }

            // =====================================================================
            // 2. GENERIC USB JOYSTICK / FLIGHT STICK / DIRECTINPUT CONTROLLER
            // =====================================================================
            Joystick js = Joystick.current;
            if (js != null && gp == null && !questActive)
            {
                Vector2 shapedJs = VResqQuestInput.ShapeDrive(js.stick.ReadValue(), stickDeadzone, cfgSteering, cfgInvDrive, cfgInvSteer);
                linear += shapedJs.y;
                angular += shapedJs.x;

                // Read secondary axes (twist / rx / ry / z) if available
                float twist = js.twist != null ? js.twist.ReadValue() : 0f;
                if (Mathf.Abs(twist) > stickDeadzone)
                {
                    lookX += twist;
                }
                else
                {
                    float rx = TryReadAxis(js, "rx") + TryReadAxis(js, "z");
                    float ry = TryReadAxis(js, "ry") + TryReadAxis(js, "rz");
                    if (Mathf.Abs(rx) > stickDeadzone) lookX += rx;
                    if (Mathf.Abs(ry) > stickDeadzone) lookY += ry;
                }

                if (js.trigger != null && js.trigger.isPressed)
                {
                    gripOrShift = true;
                }

                // Read numbered buttons on Generic USB Joystick (Buttons 0..11)
                int btnIdx = 0;
                foreach (var ctrl in js.allControls)
                {
                    if (ctrl is ButtonControl btn && btn != js.trigger && btnIdx < _prevGenericButtons.Length)
                    {
                        bool pressed = btn.isPressed;
                        bool justPressed = pressed && !_prevGenericButtons[btnIdx];
                        _prevGenericButtons[btnIdx] = pressed;

                        if (btnIdx == 0 && justPressed) ActionScan(); // Button 1: Scan
                        else if (btnIdx == 1 && justPressed) { estop = true; SetDriveArmed(false); } // Button 2: E-Stop
                        else if (btnIdx == 2 && pressed) buzzer = true; // Button 3: Buzzer
                        else if (btnIdx == 3 && justPressed) VResqSurroundDisplay.Instance?.ToggleExternalVsCamera(); // Button 4: Toggle External vs Surround Camera
                        else if (btnIdx == 4 && justPressed) { SetDriveArmed(false); CycleNextFleetNode(); } // Button 5 (L1): Switch Robot
                        else if (btnIdx == 5 && justPressed) VResqSurroundDisplay.Instance?.CycleNextViewMode(); // Button 6 (R1): Cycle Surround Mode
                        else if (btnIdx == 6 && justPressed) SetDriveArmed(!DriveArmed); // Button 7: ARM / DISARM Drive
                        else if (btnIdx == 7 && justPressed)
                        {
                            var specialPanel = VResQ.HMI.VResqSpecialCommandsPanel.Instance;
                            if (specialPanel != null) specialPanel.ToggleDrawer();
                        }
                        btnIdx++;
                    }
                }
            }

            // =====================================================================
            // 3. VR / XR HAND CONTROLLERS (OpenXR / Meta Quest) + HAND-DRIVE MERGE
            // =====================================================================
            if (questActive)
            {
                hasPhysicalJoystick = true;
                activeControllerName = quest.Status;
                linear = xrInput.drive.y;
                angular = xrInput.drive.x;
                lookX = xrInput.look.x;
                lookY = xrInput.look.y;
                gripOrShift = xrInput.grip;
                buzzer = xrInput.horn;
                estop |= xrInput.estop;
            }

            var handGestures = VResqHandGestureController.Instance != null ? VResqHandGestureController.Instance : GetComponent<VResqHandGestureController>();
            if (handGestures != null && handGestures.HasActiveHandDrive)
            {
                linear = Mathf.Clamp(linear + handGestures.HandDriveInput.y, -1f, 1f);
                angular = Mathf.Clamp(angular + handGestures.HandDriveInput.x, -1f, 1f);
                gripOrShift = true;
            }
            if (DriveArmed && !NeutralRequired && handGestures != null && Mathf.Abs(handGestures.HandServoDeltaDegPerSec) > 0.5f)
            {
                _servoFloatDeg = Mathf.Clamp(_servoFloatDeg + handGestures.HandServoDeltaDegPerSec * Time.deltaTime, 20f, 160f);
            }

            // =====================================================================
            // 4. KEYBOARD & MOUSE FALLBACK (PC Testing)
            // =====================================================================
            Keyboard kb = Keyboard.current;
            if (kb != null && !questActive)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) linear += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) linear -= 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) angular -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) angular += 1f;

                if (kb.qKey.isPressed) _servoFloatDeg = Mathf.Clamp(_servoFloatDeg - 55f * Time.deltaTime, 20f, 160f);
                if (kb.eKey.isPressed) _servoFloatDeg = Mathf.Clamp(_servoFloatDeg + 55f * Time.deltaTime, 20f, 160f);

                if (kb.bKey.isPressed) buzzer = true;
                // Spacebar = Safe Brake & Disarm (matches Web Dashboard [SPC] brake without latching persistent hardware E-STOP)
                if (kb.spaceKey.wasPressedThisFrame)
                {
                    ClearVirtualDrive();
                    SetDriveArmed(false);
                    VResqClient.Instance?.StopOperatorMotion();
                }
                // End or Backspace = Explicit Latched Emergency Stop
                if (kb.endKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame)
                {
                    estop = true;
                    SetDriveArmed(false);
                }
                if (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed) gripOrShift = true;

                // Enter or L: ARM / DISARM Drive
                if (kb.enterKey.wasPressedThisFrame || kb.lKey.wasPressedThisFrame)
                {
                    SetDriveArmed(!DriveArmed);
                    VResQ.HMI.VResqHMIFeedback.Instance?.ShowToast(
                        DriveArmed ? "DRIVE ARMED [KEYBOARD]" : "DRIVE DISARMED [KEYBOARD]",
                        DriveStatus,
                        DriveArmed ? new Color(0.1f, 1f, 0.55f) : new Color(1f, 0.78f, 0.18f), 2.4f);
                }
                // G: Reset E-STOP
                if (kb.gKey.wasPressedThisFrame)
                {
                    VResqClient.Instance?.ResetEstop();
                    VResQ.HMI.VResqHMIFeedback.Instance?.PlayArmChime();
                    VResQ.HMI.VResqHMIFeedback.Instance?.ShowToast("RESET E-STOP [G]", "Clearing E-STOP latch on active robot", new Color(0.1f, 1f, 0.55f), 2.2f);
                }
                // I: Cycle CSI Infrared + 3W IR Illuminator System (OFF -> ON -> AUTO)
                if (kb.iKey.wasPressedThisFrame && VResqClient.Instance != null)
                {
                    string nextIr = VResqClient.Instance.CycleIrSystemMode();
                    Color irColor = nextIr == "on" ? new Color(1f, 0.25f, 0.4f)
                        : (nextIr == "auto" ? new Color(1f, 0.78f, 0.18f) : new Color(0.75f, 0.85f, 0.92f));
                    VResQ.HMI.VResqHMIFeedback.Instance?.ShowToast(
                        $"INFRARED SYSTEM: {nextIr.ToUpperInvariant()} [I]",
                        "CSI IR Camera + 2x 3W IR Illuminator (ESP32 GPIO2)",
                        irColor, 2.2f);
                }
                // O: Toggle Special Ops & Hand Gesture Command Drawer
                if (kb.oKey.wasPressedThisFrame)
                {
                    VResQ.HMI.VResqSpecialCommandsPanel.Instance?.ToggleDrawer();
                }

                // F: Instant Toggle มองเห็นรอบนอก (External World) <-> ภาพจากกล้องรอบตัว (Surround Camera)
                if (kb.fKey.wasPressedThisFrame)
                {
                    VResqSurroundDisplay.Instance?.ToggleExternalVsCamera();
                }
                // V: Cycle Surround Modes (360° -> 220° -> 180° -> External World)
                if (kb.vKey.wasPressedThisFrame)
                {
                    VResqSurroundDisplay.Instance?.CycleNextViewMode();
                }

                // 1, 2, 3: Switch Swarm Fleet Nodes
                if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) VResqClient.Instance?.SwitchToNodeIndex(0);
                if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) VResqClient.Instance?.SwitchToNodeIndex(1);
                if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) VResqClient.Instance?.SwitchToNodeIndex(2);

                // Tab: Config Modal, H: Toggle HUD Mode, R: Recenter, C: Center Servo
                if (kb.tabKey.wasPressedThisFrame)
                {
                    var hud = FindFirstObjectByType<RescueRobotVRHUD>();
                    if (hud != null) hud.ToggleSettingsModal();
                }
                if (kb.hKey.wasPressedThisFrame)
                {
                    var hud = FindFirstObjectByType<RescueRobotVRHUD>();
                    if (hud != null) hud.ToggleHudDensity();
                }
                if (kb.rKey.wasPressedThisFrame) ResetLookOrientation();
                if (kb.cKey.wasPressedThisFrame) ActionCenter();

                if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) AdjustSpeedScale(-0.10f);
                if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame) AdjustSpeedScale(+0.10f);
            }

            // Mouse Right-Click Drag for 360° Free-Look on PC
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed && !questActive)
            {
                Vector2 delta = mouse.delta.ReadValue();
                lookX += Mathf.Clamp(delta.x * 0.15f, -2.5f, 2.5f);
                lookY += Mathf.Clamp(delta.y * 0.15f, -2.5f, 2.5f);
            }

            // =====================================================================
            // 5. APPLY 360° LOOK & SERVO GIMBAL PANNING
            // =====================================================================
            linear = Mathf.Clamp(linear, -1f, 1f);
            angular = Mathf.Clamp(angular, -1f, 1f);
            liveDriveStick = new Vector2(angular, linear);
            liveLookStick = new Vector2(Mathf.Clamp(lookX, -1f, 1f), Mathf.Clamp(lookY, -1f, 1f));

            if (Mathf.Abs(lookX) > 0.01f || Mathf.Abs(lookY) > 0.01f)
            {
                // Pan robot camera servo smoothly with Right Stick X
                _servoFloatDeg = Mathf.Clamp(_servoFloatDeg + lookX * 55f * Time.deltaTime, 20f, 160f);

                // Rotate user camera rig 360° so user can look around the outside world or 360° surround camera!
                FindCameraRig();
                if (cameraRigTransform != null && !questActive)
                {
                    _cameraLookYaw = (_cameraLookYaw + lookX * lookYawSpeed * Time.deltaTime) % 360f;
                    _cameraLookPitch = Mathf.Clamp(_cameraLookPitch - lookY * lookPitchSpeed * Time.deltaTime, -55f, 55f);
                    cameraRigTransform.localRotation = Quaternion.Euler(_cameraLookPitch, _cameraLookYaw, 0f);
                }
            }

            currentServoDeg = Mathf.RoundToInt(_servoFloatDeg);
            var activeClient = VResqClient.Instance != null ? VResqClient.Instance : GetComponent<VResqClient>();
            if (PendingArmRequest) TryCompletePendingArm(activeClient);
            var operations = GetComponent<VResqOperationsPanel>();
            bool handMode = handGestures != null && handGestures.isActiveAndEnabled &&
                handGestures.handGesturesEnabled && handGestures.handDriveEnabled;
            if (handMode)
            {
                linear = handGestures.HandDriveInput.y;
                angular = handGestures.HandDriveInput.x;
                gripOrShift = handGestures.HasActiveHandDrive;
            }
            if (VirtualDriveActive && Mathf.Abs(linear) < 0.01f && Mathf.Abs(angular) < 0.01f)
            {
                linear = VirtualDriveInput.y;
                angular = VirtualDriveInput.x;
                gripOrShift = true;
            }
            var operatorHud = GetComponent<RescueRobotVRHUD>();
            bool menuOpen = (operations != null && operations.ActiveTab != "Live") ||
                            (operatorHud != null && operatorHud.settingsModalRoot != null && operatorHud.settingsModalRoot.activeSelf);
            if (DriveArmed && (menuOpen || !Application.isFocused || activeClient == null || !activeClient.ControlAuthenticated ||
                activeClient.StateAgeSeconds > 1.2f || activeClient.LatestState == null || !activeClient.IsMotionAuthorizedForMe ||
                armedTarget != activeClient.robotIp + ":" + activeClient.port ||
                (handMode ? !handGestures.LeftTracked : quest != null && quest.LostControllers))) SetDriveArmed(false);
            bool handsReleased = !handMode || (handGestures.LeftTracked &&
                handGestures.LeftPose != HandGesturePose.None && handGestures.LeftPose != HandGesturePose.Fist &&
                handGestures.RightPose != HandGesturePose.Pinch);
            if (NeutralRequired && handsReleased && Mathf.Abs(linear) < .01f && Mathf.Abs(angular) < .01f) NeutralRequired = false;
            bool attemptedStickWhileArmed = DriveArmed && !NeutralRequired && (Mathf.Abs(linear) > 0.05f || Mathf.Abs(angular) > 0.05f);
            if (!DriveArmed || NeutralRequired || menuOpen) { linear = 0; angular = 0; buzzer = false; }
            if (DriveArmed) DriveStatus = NeutralRequired ? "ARMED - release stick to neutral" : "ARMED";

            // =====================================================================
            // 6. EVALUATE DEADMAN, LOCAL SIMULATION, AND 20HZ WEBSOCKET TRANSMISSION
            // =====================================================================
            bool questGripReq = VResqFrameworkConfig.Instance != null &&
                                VResqFrameworkConfig.Instance.Profile != null &&
                                VResqFrameworkConfig.Instance.Profile.questGripRequired;
            isDeadmanActive = (!requireDeadmanSwitch && !(questActive && questGripReq)) || gripOrShift;
            if (!isDeadmanActive)
            {
                if (attemptedStickWhileArmed && questActive && questGripReq)
                    DriveStatus = "ARMED — HOLD LEFT GRIP + STICK TO DRIVE";
                linear = 0f;
                angular = 0f;
            }

            effectiveSpeedScale = Mathf.Clamp(speedScale * speedModifier, 0.2f, 1.0f);

            // Calculate differential drive PWM & local odometry so joystick works 100% visually even when offline!
            float leftTrack = Mathf.Clamp(linear + angular * 0.75f, -1f, 1f) * effectiveSpeedScale;
            float rightTrack = Mathf.Clamp(linear - angular * 0.75f, -1f, 1f) * effectiveSpeedScale;
            simulatedLeftPwm = estop ? 0 : Mathf.RoundToInt(leftTrack * 255f);
            simulatedRightPwm = estop ? 0 : Mathf.RoundToInt(rightTrack * 255f);

            if (Mathf.Abs(linear) > 0.01f || Mathf.Abs(angular) > 0.01f)
            {
                simulatedHeadingDeg = (simulatedHeadingDeg + angular * 65f * effectiveSpeedScale * Time.deltaTime + 360f) % 360f;
                float rad = simulatedHeadingDeg * Mathf.Deg2Rad;
                simulatedPose += new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * (linear * 0.85f * effectiveSpeedScale * Time.deltaTime);
            }

            // Send over WebSocket when connected to a live robot node (always allow E-STOP through!)
            if (activeClient != null && (activeClient.IsConnected || estop))
            {
                bool isMoving = (Mathf.Abs(linear) > 0.01f || Mathf.Abs(angular) > 0.01f || buzzer || estop);
                bool servoChanged = Mathf.Abs(currentServoDeg - _lastSentServoDeg) >= 2;
                bool macroActive = activeClient.LatestState != null &&
                                   !string.IsNullOrEmpty(activeClient.LatestState.active_action);

                // Do not spam zero commands over an active macro unless the operator moves the stick or triggers E-STOP
                if (!macroActive || isMoving || estop)
                {
                    float now = Time.realtimeSinceStartup;
                    bool shouldSendActive = (isMoving || servoChanged) && (now - _lastSendTime >= (1.0f / commandRateHz));
                    bool shouldSendStopOnce = (_wasMoving && !isMoving);
                    if (shouldSendActive || shouldSendStopOnce || estop)
                    {
                        _lastSendTime = now;
                        _wasMoving = isMoving;
                        _lastSentServoDeg = currentServoDeg;

                        activeClient.SendDriveCommand(
                            linear: shouldSendStopOnce ? 0f : linear,
                            angular: shouldSendStopOnce ? 0f : -angular,
                            servo: currentServoDeg,
                            speed: effectiveSpeedScale,
                            estop: estop,
                            buzzer: buzzer
                        );
                    }
                }

                // Human-Machine tactile proximity feedback when driving toward a close obstacle
                if (DriveArmed && linear > 0.05f && activeClient.LatestState != null && activeClient.LatestState.telemetry != null)
                {
                    float distCm = activeClient.LatestState.telemetry.ultrasonic_cm;
                    float alertCm = profile != null ? profile.collisionAlertCm : 25f;
                    if (distCm > 2f && distCm < alertCm && Time.unscaledTime >= _nextObstacleHapticAt)
                    {
                        _nextObstacleHapticAt = Time.unscaledTime + 0.65f;
                        VResQ.HMI.VResqHMIFeedback.Instance?.PulseHaptics(0.45f, 0.09f);
                    }
                }
            }
        }

        private static float TryReadAxis(UnityEngine.InputSystem.InputDevice dev, string axisName)
        {
            if (dev == null) return 0f;
            var ctrl = dev.TryGetChildControl<AxisControl>(axisName);
            return ctrl != null ? ctrl.ReadValue() : 0f;
        }

        public void CycleNextFleetNode()
        {
            if (VResqClient.Instance == null) return;
            var cfg = VResqFrameworkConfig.Instance;
            int count = (cfg != null && cfg.Profile != null && cfg.Profile.fleetNodes != null && cfg.Profile.fleetNodes.Length > 0)
                ? cfg.Profile.fleetNodes.Length
                : 3;
            int next = (VResqClient.Instance.ActiveNodeIndex + 1) % count;
            VResqClient.Instance.SwitchToNodeIndex(next);
        }

        public void ResetLookOrientation()
        {
            _cameraLookYaw = 0f;
            _cameraLookPitch = 0f;
            FindCameraRig();
            if (cameraRigTransform != null)
            {
                cameraRigTransform.localRotation = Quaternion.identity;
            }
            var follow = FindFirstObjectByType<TacticalHUDFollow>();
            if (follow != null) follow.ResetHUDOrientation();
        }

        public void AdjustSpeedScale(float delta)
        {
            speedScale = Mathf.Clamp(Mathf.Round((speedScale + delta) * 100f) / 100f, 0.2f, 1.0f);
            if (VResqFrameworkConfig.Instance != null)
            {
                VResqFrameworkConfig.Instance.Profile.speedScale = speedScale;
                VResqFrameworkConfig.Instance.NotifyConfigChanged();
            }
        }

        public void ActionScan() => VResqClient.Instance?.SendActionCommand("scan");
        public void SetServo(int degrees)
        {
            _servoFloatDeg = Mathf.Clamp(degrees, 20, 160);
            currentServoDeg = Mathf.RoundToInt(_servoFloatDeg);
            GetComponent<VResqClient>()?.SendDriveCommand(0, 0, currentServoDeg, speedScale);
        }
        public void ActionBeacon() => VResqClient.Instance?.SendActionCommand("beacon");
        public void ActionCenter()
        {
            _servoFloatDeg = 90f;
            currentServoDeg = 90;
            VResqClient.Instance?.SendActionCommand("center");
        }
        public void ActionApproach() => VResqClient.Instance?.SendActionCommand("approach");
        public void ActionBackOut() => VResqClient.Instance?.SendActionCommand("backout");
        public void ActionEmergencyStop()
        {
            SetDriveArmed(false);
            simulatedLeftPwm = 0;
            simulatedRightPwm = 0;
            VResqClient.Instance?.SendDriveCommand(0, 0, 90, 0.7f, estop: true);
        }
        public void ActionToggleSurroundView() => VResqSurroundDisplay.Instance?.CycleNextViewMode();
        public void ActionToggleExternalVsCamera() => VResqSurroundDisplay.Instance?.ToggleExternalVsCamera();
    }
}
