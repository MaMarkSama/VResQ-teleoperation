using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VResQ.Control;
using VResQ.Core;

namespace VResQ.HMI
{
    /// <summary>
    /// Interactive VR / Desktop Web-Dashboard Control Parity Deck.
    /// Hidden by default so default Live HUD layout and raycast coverage stay untouched;
    /// toggled ON at runtime (hotkey [K] or from Controls / Special Ops) while staying on ActiveTab == "Live"
    /// so the operator sees live robot camera video while driving with ray-clickable hold-to-drive D-Pad,
    /// Request/Release Control lease, ARM/DISARM/E-STOP, Speed/Servo presets, OLED Page/FX/Auto,
    /// AI Toggle + Forensic Snapshot, and Special Commands.
    /// </summary>
    public class VResqWebControlDeck : MonoBehaviour
    {
        public GameObject deckRoot;
        public TextMeshProUGUI statusText;
        public TextMeshProUGUI gasStatusText;
        public TMP_InputField manualEndpointInput;
        public bool IsOpen => deckRoot != null && deckRoot.activeSelf;

        private VResqClient _client;
        private VResqTeleopController _teleop;
        private int _oledPage = 0;
        private int _oledFx = 0;
        private bool _oledAuto = false;
        private bool _aiEnabled = true;
        private string _irMode = "off";
        private string _irVisionMode = "off";
        private string _dayVisionMode = "off";
        private bool _gimbalHoldActive = false;
        private float _gimbalHoldPan = 0f;
        private float _gimbalHoldTilt = 0f;
        private float _nextGimbalJogSend = 0f;
        private TextMeshProUGUI _irLightLabel;
        private TextMeshProUGUI _irEnhanceLabel;
        private TextMeshProUGUI _dayVividLabel;
        private TextMeshProUGUI _gripToggleLabel;
        private float _nextRefresh;

        private void Awake()
        {
            _client = GetComponent<VResqClient>();
            _teleop = GetComponent<VResqTeleopController>();
        }

        private void Update()
        {
            if (UnityEngine.InputSystem.Keyboard.current?.kKey.wasPressedThisFrame == true)
            {
                var ops = GetComponent<VResqOperationsPanel>();
                if (ops == null || ops.ActiveTab == "Live")
                    SetOpen(!IsOpen);
            }

            if (_gimbalHoldActive && Time.unscaledTime >= _nextGimbalJogSend)
            {
                _nextGimbalJogSend = Time.unscaledTime + 0.08f;
                _client?.SendGimbalJogCommand(_gimbalHoldPan, _gimbalHoldTilt, stop: false, dtSec: 0.08f);
            }

            if (!IsOpen || Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.15f;
            RefreshStatus();
        }

        private void OnDisable()
        {
            StopGimbalHold(sendStop: true);
        }

        public void Toggle() => SetOpen(!IsOpen);

        public void SetOpen(bool open)
        {
            if (open)
            {
                EnsureBuilt();
                var ops = GetComponent<VResqOperationsPanel>();
                if (ops != null && ops.ActiveTab != "Live") ops.Show("Live");
            }
            if (deckRoot != null)
            {
                deckRoot.SetActive(open);
                if (open)
                {
                    deckRoot.transform.SetAsLastSibling();
                    RefreshStatus();
                }
                else
                {
                    _teleop?.ClearVirtualDrive();
                    StopGimbalHold(sendStop: true);
                }
            }
        }

        public void EnsureBuilt()
        {
            if (deckRoot != null) return;
            if (_client == null) _client = GetComponent<VResqClient>();
            if (_teleop == null) _teleop = GetComponent<VResqTeleopController>();

            var root = CreateRect("VR_WebControl_Deck", transform, new Vector2(0f, -205f), new Vector2(1260f, 640f));
            root.localPosition = new Vector3(0f, -205f, -12f);
            VResqCyberStyle.ApplyPanel(root.gameObject.AddComponent<Image>(), VResqCyberStyle.BgCarbonSolid);
            deckRoot = root.gameObject;

            // Header + Close
            CreateLabel(root, "VR WEB-DASHBOARD CONTROL DECK  [KEY: K]", new Vector2(-210f, 260f), new Vector2(800f, 38f), 22, new Color(0f, 0.95f, 1f), TextAlignmentOptions.MidlineLeft);
            CreateButton(root, "WEB_CLOSE", "CLOSE", new Vector2(540f, 260f), new Vector2(140f, 38f), new Color(0.45f, 0.12f, 0.16f), () => SetOpen(false));

            // Live Authority & Telemetry Line + Gas Sensor Line
            statusText = CreateLabel(root, "VIEW ONLY | DISARMED", new Vector2(0f, 220f), new Vector2(1210f, 34f), 17, Color.white, TextAlignmentOptions.MidlineLeft);
            gasStatusText = CreateLabel(root, "MQ-2: NOT INSTALLED | MQ-135: NOT INSTALLED", new Vector2(0f, 188f), new Vector2(1210f, 28f), 15, new Color(0.75f, 0.92f, 0.96f), TextAlignmentOptions.MidlineLeft);

            // Column 1 (Left): Authority + Hold-to-Drive D-Pad
            CreateButton(root, "WEB_REQ_CTRL", "REQ CTRL", new Vector2(-530f, 114f), new Vector2(150f, 40f), new Color(0.05f, 0.36f, 0.44f), () => _client?.RequestControlLease());
            CreateButton(root, "WEB_REL_CTRL", "VIEW ONLY", new Vector2(-370f, 114f), new Vector2(150f, 40f), new Color(0.18f, 0.24f, 0.30f), () => _client?.ReleaseControlLease());

            CreateButton(root, "WEB_ARM", "TAKE & ARM", new Vector2(-530f, 66f), new Vector2(150f, 40f), new Color(0.06f, 0.48f, 0.28f), () => _teleop?.SetDriveArmed(true));
            CreateButton(root, "WEB_DISARM", "DISARM", new Vector2(-370f, 66f), new Vector2(150f, 40f), new Color(0.46f, 0.32f, 0.08f), () => _teleop?.SetDriveArmed(false));

            CreateHoldDriveButton(root, "WEB_DPAD_FWD", "FWD", new Vector2(-450f, 4f), new Vector2(110f, 52f), 1f, 0f);
            CreateHoldDriveButton(root, "WEB_DPAD_LEFT", "LEFT", new Vector2(-568f, -56f), new Vector2(110f, 52f), 0f, -1f);
            CreateButton(root, "WEB_DPAD_STOP", "STOP", new Vector2(-450f, -56f), new Vector2(110f, 52f), new Color(0.68f, 0.08f, 0.14f), () =>
            {
                _teleop?.ClearVirtualDrive();
                _teleop?.SetDriveArmed(false);
                _client?.StopOperatorMotion();
            });
            CreateHoldDriveButton(root, "WEB_DPAD_RIGHT", "RIGHT", new Vector2(-332f, -56f), new Vector2(110f, 52f), 0f, 1f);
            CreateHoldDriveButton(root, "WEB_DPAD_BACK", "BACK", new Vector2(-450f, -116f), new Vector2(110f, 52f), -1f, 0f);

            CreateButton(root, "WEB_ESTOP", "E-STOP", new Vector2(-530f, -184f), new Vector2(150f, 44f), new Color(0.75f, 0.06f, 0.12f), () =>
            {
                _teleop?.ClearVirtualDrive();
                _teleop?.SetDriveArmed(false);
                _teleop?.ActionEmergencyStop();
            });
            CreateButton(root, "WEB_RESET_ESTOP", "RESET ESTOP", new Vector2(-370f, -184f), new Vector2(150f, 44f), new Color(0.08f, 0.42f, 0.30f), () => _client?.ResetEstop());

            // Column 2 (Center): Speed, Servo, OLED, AI & Horn
            CreateLabel(root, "SPEED & SERVO", new Vector2(-30f, 114f), new Vector2(390f, 28f), 15, new Color(0f, 0.9f, 1f), TextAlignmentOptions.MidlineLeft);
            CreateButton(root, "WEB_SPD_ECO", "ECO 45%", new Vector2(-160f, 74f), new Vector2(124f, 38f), new Color(0.06f, 0.25f, 0.34f), () => SetSpeed(0.45f));
            CreateButton(root, "WEB_SPD_NORM", "NORM 75%", new Vector2(-30f, 74f), new Vector2(124f, 38f), new Color(0.06f, 0.25f, 0.34f), () => SetSpeed(0.75f));
            CreateButton(root, "WEB_SPD_TURBO", "TURBO 100%", new Vector2(100f, 74f), new Vector2(124f, 38f), new Color(0.06f, 0.25f, 0.34f), () => SetSpeed(1.00f));

            CreateButton(root, "WEB_SRV_L", "SRV 35", new Vector2(-160f, 28f), new Vector2(124f, 38f), new Color(0.05f, 0.28f, 0.30f), () => _teleop?.SetServo(35));
            CreateButton(root, "WEB_SRV_C", "SRV 90", new Vector2(-30f, 28f), new Vector2(124f, 38f), new Color(0.05f, 0.28f, 0.30f), () => _teleop?.SetServo(90));
            CreateButton(root, "WEB_SRV_R", "SRV 145", new Vector2(100f, 28f), new Vector2(124f, 38f), new Color(0.05f, 0.28f, 0.30f), () => _teleop?.SetServo(145));

            CreateLabel(root, "OLED DISPLAY (PAGE / FX / AUTO)", new Vector2(-30f, -18f), new Vector2(390f, 28f), 15, new Color(0f, 0.9f, 1f), TextAlignmentOptions.MidlineLeft);
            CreateButton(root, "WEB_OLED_0", "P0 MAIN", new Vector2(-176f, -56f), new Vector2(92f, 36f), new Color(0.05f, 0.22f, 0.32f), () => SetOledPage(0));
            CreateButton(root, "WEB_OLED_1", "P1 SENS", new Vector2(-78f, -56f), new Vector2(92f, 36f), new Color(0.05f, 0.22f, 0.32f), () => SetOledPage(1));
            CreateButton(root, "WEB_OLED_2", "P2 MOT", new Vector2(20f, -56f), new Vector2(92f, 36f), new Color(0.05f, 0.22f, 0.32f), () => SetOledPage(2));
            CreateButton(root, "WEB_OLED_3", "P3 LINK", new Vector2(118f, -56f), new Vector2(92f, 36f), new Color(0.05f, 0.22f, 0.32f), () => SetOledPage(3));

            CreateButton(root, "WEB_OLED_FX", "FX NEXT", new Vector2(-128f, -102f), new Vector2(188f, 36f), new Color(0.08f, 0.25f, 0.36f), CycleOledFx);
            CreateButton(root, "WEB_OLED_AUTO", "AUTO SHOW", new Vector2(68f, -102f), new Vector2(188f, 36f), new Color(0.08f, 0.25f, 0.36f), ToggleOledAuto);

            CreateLabel(root, "AI, BEACON & MOTOR BENCH (ARMED)", new Vector2(-30f, -144f), new Vector2(390f, 28f), 15, new Color(0f, 0.9f, 1f), TextAlignmentOptions.MidlineLeft);
            CreateButton(root, "WEB_HORN", "HORN", new Vector2(-160f, -184f), new Vector2(124f, 44f), new Color(0.42f, 0.30f, 0.06f), () => _client?.SendBuzzerPulse(0.45f));
            CreateButton(root, "WEB_AI_TOGGLE", "AI ON/OFF", new Vector2(-30f, -184f), new Vector2(124f, 44f), new Color(0.08f, 0.34f, 0.24f), ToggleAi);
            CreateButton(root, "WEB_AI_SNAP", "SNAP AI", new Vector2(100f, -184f), new Vector2(124f, 44f), new Color(0.38f, 0.22f, 0.06f), () => _client?.SendAiSnapshotCommand());

            // Column 3 (Right): Special Commands + Motor Test (Armed) + Manual Endpoint
            CreateLabel(root, "SPECIAL COMMANDS", new Vector2(415f, 114f), new Vector2(390f, 28f), 15, new Color(0f, 0.9f, 1f), TextAlignmentOptions.MidlineLeft);
            CreateButton(root, "WEB_ACT_SCAN", "SCAN", new Vector2(290f, 74f), new Vector2(124f, 38f), new Color(0.05f, 0.26f, 0.34f), () => _client?.SendActionCommand("scan"));
            CreateButton(root, "WEB_ACT_RADAR", "RADAR", new Vector2(420f, 74f), new Vector2(124f, 38f), new Color(0.05f, 0.26f, 0.34f), () => _client?.SendActionCommand("radar_sweep"));
            CreateButton(root, "WEB_ACT_BEACON", "BEACON", new Vector2(550f, 74f), new Vector2(124f, 38f), new Color(0.05f, 0.26f, 0.34f), () => _client?.SendActionCommand("beacon"));

            CreateButton(root, "WEB_ACT_APPROACH", "APPROACH", new Vector2(290f, 28f), new Vector2(124f, 38f), new Color(0.08f, 0.24f, 0.36f), () => _client?.SendActionCommand("approach"));
            CreateButton(root, "WEB_ACT_BACKOUT", "BACKOUT", new Vector2(420f, 28f), new Vector2(124f, 38f), new Color(0.08f, 0.24f, 0.36f), () => _client?.SendActionCommand("backout"));
            CreateButton(root, "WEB_ACT_WIGGLE", "WIGGLE", new Vector2(550f, 28f), new Vector2(124f, 38f), new Color(0.08f, 0.24f, 0.36f), () => _client?.SendActionCommand("wiggle"));

            CreateButton(root, "WEB_ACT_PATROL", "PATROL", new Vector2(290f, -18f), new Vector2(124f, 38f), new Color(0.10f, 0.28f, 0.38f), () => _client?.SendActionCommand("patrol"));
            CreateButton(root, "WEB_ACT_RTH", "RTH", new Vector2(420f, -18f), new Vector2(124f, 38f), new Color(0.32f, 0.24f, 0.08f), () => _client?.SendActionCommand("return_home"));
            CreateButton(root, "WEB_ACT_SAFESTOP", "SAFE STOP", new Vector2(550f, -18f), new Vector2(124f, 38f), new Color(0.55f, 0.10f, 0.16f), () => { _client?.StopOperatorMotion(); _client?.SendActionCommand("safe_stop"); });

            CreateButton(root, "WEB_MOT_L", "TEST L", new Vector2(290f, -66f), new Vector2(124f, 36f), new Color(0.30f, 0.22f, 0.10f), () => _client?.SendMotorTestCommand("left", 150, 0.30f));
            CreateButton(root, "WEB_MOT_B", "TEST BOTH", new Vector2(420f, -66f), new Vector2(124f, 36f), new Color(0.30f, 0.22f, 0.10f), () => _client?.SendMotorTestCommand("both", 150, 0.30f));
            CreateButton(root, "WEB_MOT_R", "TEST R", new Vector2(550f, -66f), new Vector2(124f, 36f), new Color(0.30f, 0.22f, 0.10f), () => _client?.SendMotorTestCommand("right", 150, 0.30f));

            CreateButton(root, "WEB_FORM_RELAY", "RELAY", new Vector2(290f, -112f), new Vector2(124f, 36f), new Color(0.10f, 0.22f, 0.36f), () => _client?.SendSwarmMissionCommand("set_formation", "relay_chain"));
            CreateButton(root, "WEB_FORM_WEDGE", "WEDGE", new Vector2(420f, -112f), new Vector2(124f, 36f), new Color(0.10f, 0.22f, 0.36f), () => _client?.SendSwarmMissionCommand("set_formation", "wedge"));
            CreateButton(root, "WEB_FORM_HOLD", "HOLD", new Vector2(550f, -112f), new Vector2(124f, 36f), new Color(0.10f, 0.22f, 0.36f), () => _client?.SendSwarmMissionCommand("set_formation", "hold"));

            CreateButton(root, "WEB_RESCAN", "RESCAN LAN", new Vector2(290f, -184f), new Vector2(124f, 44f), new Color(0.05f, 0.32f, 0.38f), () => GetComponent<VResqAutoDiscovery>()?.RequestRescan());
            var gripBtn = CreateButton(root, "WEB_GRIP_DEADMAN", "GRIP REQ: OFF", new Vector2(420f, -184f), new Vector2(124f, 44f), new Color(0.14f, 0.26f, 0.38f), ToggleQuestGripDeadman);
            _gripToggleLabel = gripBtn.GetComponentInChildren<TextMeshProUGUI>();
            CreateButton(root, "WEB_NODES", "OPEN NODES", new Vector2(550f, -184f), new Vector2(124f, 44f), new Color(0.05f, 0.26f, 0.38f), () => { SetOpen(false); GetComponent<VResqOperationsPanel>()?.Show("Swarm"); });

            // Bottom Strip: 2x MG996R 360° Pan/Tilt Hold-to-Jog + 3W IR Night Vision
            CreateHoldGimbalButton(root, "WEB_GIMBAL_L", "PAN <", new Vector2(-540f, -244f), new Vector2(124f, 42f), -0.72f, 0f);
            CreateHoldGimbalButton(root, "WEB_GIMBAL_R", "PAN >", new Vector2(-408f, -244f), new Vector2(124f, 42f), 0.72f, 0f);
            CreateHoldGimbalButton(root, "WEB_GIMBAL_UP", "TILT ^", new Vector2(-276f, -244f), new Vector2(124f, 42f), 0f, 0.72f);
            CreateHoldGimbalButton(root, "WEB_GIMBAL_DN", "TILT v", new Vector2(-144f, -244f), new Vector2(124f, 42f), 0f, -0.72f);
            CreateButton(root, "WEB_GIMBAL_STOP", "GIMBAL STOP", new Vector2(-12f, -244f), new Vector2(124f, 42f), new Color(0.62f, 0.10f, 0.16f), () => StopGimbalHold(sendStop: true));
            CreateButton(root, "WEB_GIMBAL_ZERO", "ZERO WRAP", new Vector2(114f, -244f), new Vector2(114f, 42f), new Color(0.14f, 0.24f, 0.34f), () => _client?.SendIrNightVisionCommand(null, null, resetTravel: true));
            var irLightBtn = CreateButton(root, "WEB_IR_LIGHT", "IR SYS: OFF", new Vector2(246f, -244f), new Vector2(140f, 42f), new Color(0.32f, 0.12f, 0.22f), ToggleIrLight);
            _irLightLabel = irLightBtn.GetComponentInChildren<TextMeshProUGUI>();
            var irEnhBtn = CreateButton(root, "WEB_IR_ENHANCE", "IR: OFF", new Vector2(394f, -244f), new Vector2(140f, 42f), new Color(0.08f, 0.30f, 0.26f), ToggleIrNightEnhance);
            _irEnhanceLabel = irEnhBtn.GetComponentInChildren<TextMeshProUGUI>();
            var dayVividBtn = CreateButton(root, "WEB_DAY_VIVID", "COLOR: RAW", new Vector2(542f, -244f), new Vector2(142f, 42f), new Color(0.06f, 0.32f, 0.44f), ToggleDayVividColor);
            _dayVividLabel = dayVividBtn.GetComponentInChildren<TextMeshProUGUI>();

            // Calibration & Gas R0 Strip (matches Web Dashboard /api/sensors/calibration + /api/gas/recalibrate)
            CreateButton(root, "WEB_CAL_IMU", "CAL IMU 0°", new Vector2(-505f, -294f), new Vector2(190f, 38f), new Color(0.08f, 0.28f, 0.38f), () => _client?.SendSensorCalibrationCommand(zeroImuLevel: true, triggerEsp32Imu: true, label: "Zero IMU Level"));
            CreateButton(root, "WEB_CAL_ALT", "ZERO ALT", new Vector2(-303f, -294f), new Vector2(190f, 38f), new Color(0.08f, 0.28f, 0.38f), () => _client?.SendSensorCalibrationCommand(zeroAltitude: true, label: "Zero Altitude"));
            CreateButton(root, "WEB_CAL_BME", "RE-INIT BME", new Vector2(-101f, -294f), new Vector2(190f, 38f), new Color(0.10f, 0.26f, 0.36f), () => _client?.SendSensorCalibrationCommand(triggerEsp32Bme: true, label: "Re-init BME280"));
            CreateButton(root, "WEB_CAL_I2C", "I2C RECOVER", new Vector2(101f, -294f), new Vector2(190f, 38f), new Color(0.28f, 0.22f, 0.08f), () => _client?.SendSensorCalibrationCommand(triggerEsp32I2cRecover: true, label: "I2C Bus Recover"));
            CreateButton(root, "WEB_CAL_GAS_R0", "RECAL GAS R0", new Vector2(303f, -294f), new Vector2(190f, 38f), new Color(0.06f, 0.36f, 0.28f), () => _client?.SendGasRecalibrateCommand("both"));
            CreateButton(root, "WEB_CAL_RESET", "RESET CAL", new Vector2(505f, -294f), new Vector2(190f, 38f), new Color(0.38f, 0.14f, 0.16f), () => _client?.SendSensorCalibrationCommand(resetOffsets: true, label: "Reset Cal Offsets"));

            deckRoot.SetActive(false);
        }

        private void SetSpeed(float s)
        {
            var cfg = VResqFrameworkConfig.Instance;
            if (cfg != null) { cfg.Profile.speedScale = s; cfg.NotifyConfigChanged(); }
            if (_teleop != null) _teleop.speedScale = s;
            RefreshStatus();
        }

        private void SetOledPage(int page)
        {
            _oledPage = Mathf.Clamp(page, 0, 3);
            _client?.SendOledCommand(_oledPage, _oledFx, _oledAuto);
            RefreshStatus();
        }

        private void CycleOledFx()
        {
            _oledFx = (_oledFx + 1) % 4;
            _client?.SendOledCommand(_oledPage, _oledFx, _oledAuto);
            RefreshStatus();
        }

        private void ToggleOledAuto()
        {
            _oledAuto = !_oledAuto;
            _client?.SendOledCommand(_oledPage, _oledFx, _oledAuto);
            RefreshStatus();
        }

        private void ToggleAi()
        {
            _aiEnabled = !_aiEnabled;
            _client?.SendAiConfigCommand(_aiEnabled, _aiEnabled ? "jetson" : "off", -1f);
            RefreshStatus();
        }

        private void ToggleIrLight()
        {
            if (_client != null)
            {
                _irMode = _client.CycleIrSystemMode();
            }
            else
            {
                _irMode = _irMode == "off" ? "on" : (_irMode == "on" ? "auto" : "off");
            }
            if (_irLightLabel != null) _irLightLabel.text = $"IR SYS: {_irMode.ToUpperInvariant()}";
            RefreshStatus();
        }

        private void ToggleIrNightEnhance()
        {
            if (_client != null)
            {
                _irVisionMode = _client.CycleIrVisionEnhanceMode();
            }
            else
            {
                _irVisionMode = _irVisionMode == "off" ? "mono_clahe" : (_irVisionMode == "mono_clahe" ? "green_nvg" : "off");
            }
            if (_irEnhanceLabel != null)
            {
                string tag = _irVisionMode == "green_nvg" ? "NVG" : (_irVisionMode == "mono_clahe" ? "CLAHE" : "OFF");
                _irEnhanceLabel.text = $"IR: {tag}";
            }
            RefreshStatus();
        }

        private void ToggleDayVividColor()
        {
            if (_client != null)
            {
                _dayVisionMode = _client.ToggleNaturalVividColor();
            }
            else
            {
                _dayVisionMode = _dayVisionMode == "natural_vivid" ? "off" : "natural_vivid";
            }
            if (_dayVividLabel != null)
            {
                _dayVividLabel.text = _dayVisionMode == "natural_vivid" ? "COLOR: VIVID" : "COLOR: RAW";
            }
            RefreshStatus();
        }

        private void ToggleQuestGripDeadman()
        {
            var cfg = VResqFrameworkConfig.Instance;
            if (cfg != null && cfg.Profile != null)
            {
                cfg.Profile.questGripRequired = !cfg.Profile.questGripRequired;
                cfg.NotifyConfigChanged();
            }
            RefreshStatus();
        }

        private void StopGimbalHold(bool sendStop)
        {
            bool wasActive = _gimbalHoldActive;
            _gimbalHoldActive = false;
            _gimbalHoldPan = 0f;
            _gimbalHoldTilt = 0f;
            if (sendStop && (wasActive || _client != null))
            {
                _client?.SendGimbalJogCommand(0f, 0f, stop: true);
            }
        }

        public void RefreshStatus()
        {
            if (statusText == null) return;
            var reg = _client != null ? _client.ActiveRegistryEntry : null;
            string host = _client != null && !string.IsNullOrEmpty(_client.robotIp) ? $"{_client.robotIp}:{_client.port}" : "NO NODE";
            string stateTag = reg != null ? reg.state.ToString().ToUpperInvariant() : "UNBOUND";
            if (reg != null && reg.hasDuplicateUidConflict) stateTag = "DUPLICATE_UID_CONFLICT";
            string leaseTag = _client != null && _client.YouHoldControlLease
                ? "YOU HOLD LEASE"
                : (_client != null && _client.ControlHeldByOtherOperator
                    ? "WEB/OTHER LEASE"
                    : (_client != null && _client.ControlLeaseRequested ? "LEASE REQ" : "VIEW ONLY"));
            if (_gripToggleLabel != null)
            {
                bool gReq = VResqFrameworkConfig.Instance == null || VResqFrameworkConfig.Instance.Profile == null || VResqFrameworkConfig.Instance.Profile.questGripRequired;
                _gripToggleLabel.text = gReq ? "GRIP REQ: ON" : "GRIP REQ: OFF";
            }
            var irInfo = _client != null && _client.LatestState != null ? _client.LatestState.ir : null;
            if (irInfo != null)
            {
                if (!string.IsNullOrEmpty(irInfo.ir_system_mode)) _irMode = irInfo.ir_system_mode.ToLowerInvariant();
                if (!string.IsNullOrEmpty(irInfo.ir_vision_mode)) _irVisionMode = irInfo.ir_vision_mode.ToLowerInvariant();
                if (!string.IsNullOrEmpty(irInfo.day_vision_mode)) _dayVisionMode = irInfo.day_vision_mode.ToLowerInvariant();
                if (_irLightLabel != null)
                {
                    string sub = _irMode == "auto" ? (irInfo.ir_light_active ? " (ON)" : " (STBY)") : "";
                    _irLightLabel.text = $"IR SYS: {_irMode.ToUpperInvariant()}{sub}";
                }
                if (_irEnhanceLabel != null)
                {
                    string vtag = _irVisionMode == "green_nvg" ? "NVG" : (_irVisionMode == "mono_clahe" || irInfo.ir_night_enhance ? "CLAHE" : "OFF");
                    _irEnhanceLabel.text = $"IR: {vtag}";
                }
                if (_dayVividLabel != null)
                {
                    _dayVividLabel.text = irInfo.natural_vivid_active
                        ? "COLOR: VIVID"
                        : (_dayVisionMode == "natural_vivid" ? "COLOR: STBY" : "COLOR: RAW");
                }
            }
            string irThermalTag = irInfo != null && irInfo.ir_thermal_warning ? " | IR 3W HOT!" : "";
            string armTag = _teleop != null && _teleop.DriveArmed ? "ARMED"
                : (_teleop != null && _teleop.PendingArmRequest ? "ARMING..." : "DISARMED");
            string wsTag = _client != null && _client.ControlAuthenticated ? "WS OK" : "WS WAIT";
            string estopTag = _client != null && _client.LatestState != null && _client.LatestState.estop ? " | E-STOP LATCHED!" : "";
            int srv = _teleop != null ? _teleop.currentServoDeg : 90;
            int spd = _teleop != null ? Mathf.RoundToInt(_teleop.speedScale * 100f) : 75;
            string linkPort = _client != null && _client.LatestState != null && !string.IsNullOrEmpty(_client.LatestState.serial_port)
                ? _client.LatestState.serial_port
                : "--";
            int cmdRx = _client != null && _client.LatestState != null && _client.LatestState.telemetry != null
                ? _client.LatestState.telemetry.esp32_cmd_rx_ok
                : 0;
            statusText.text = $"TARGET: {host} [{stateTag} | {wsTag} | {linkPort} RX:{cmdRx}]  |  {leaseTag}  |  {armTag}{estopTag}  |  IR:{_irMode.ToUpperInvariant()}{irThermalTag}  |  SPD {spd}%  |  SRV {srv} deg  |  {_client?.LastCommandStatus}";

            if (gasStatusText != null)
            {
                string gas = RescueRobotVRHUD.FormatGasSummary(_client?.LatestState, compact: false, out _);
                gasStatusText.text = $"GAS (Uncertified): {gas}";
            }
        }

        private void CreateHoldDriveButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, float linear, float angular)
        {
            var btn = CreateButton(parent, name, label, pos, size, new Color(0.05f, 0.34f, 0.42f), null);
            var hold = btn.gameObject.AddComponent<VResqHoldButton>();
            hold.linearAxis = linear;
            hold.angularAxis = angular;
            hold.OnHeldChanged += (l, a) => { _teleop?.SetVirtualDrive(l, a); RefreshStatus(); };
            hold.OnReleased += () => { _teleop?.ClearVirtualDrive(); RefreshStatus(); };
        }

        private void CreateHoldGimbalButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, float panVel, float tiltVel)
        {
            var btn = CreateButton(parent, name, label, pos, size, new Color(0.08f, 0.28f, 0.42f), null);
            var hold = btn.gameObject.AddComponent<VResqHoldButton>();
            hold.linearAxis = panVel;
            hold.angularAxis = tiltVel;
            hold.OnHeldChanged += (pv, tv) =>
            {
                _gimbalHoldActive = true;
                _gimbalHoldPan = pv;
                _gimbalHoldTilt = tv;
                _nextGimbalJogSend = Time.unscaledTime + 0.08f;
                _client?.SendGimbalJogCommand(pv, tv, stop: false, dtSec: 0.08f);
                RefreshStatus();
            };
            hold.OnReleased += () => { StopGimbalHold(sendStop: true); RefreshStatus(); };
        }

        private static RectTransform CreateRect(string name, Transform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        private static TextMeshProUGUI CreateLabel(Transform parent, string text, Vector2 pos, Vector2 size, float fontSize, Color color, TextAlignmentOptions align)
        {
            var rt = CreateRect("Lbl_" + text.GetHashCode(), parent, pos, size);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Button CreateButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, Color bg, Action onClick)
        {
            var rt = CreateRect(name, parent, pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            VResqCyberStyle.ApplyButton(img, bg);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            var lbl = CreateLabel(rt, label, Vector2.zero, size - new Vector2(8f, 4f), 15f, VResqCyberStyle.TextPrimary, TextAlignmentOptions.Center);
            lbl.fontStyle = FontStyles.Bold;
            return btn;
        }
    }
}
