using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.XR;
using VResQ.Core;
using VResQ.Video;
using XRCommonUsages = UnityEngine.XR.CommonUsages;
using XRInputDevice = UnityEngine.XR.InputDevice;
using XRInputDevices = UnityEngine.XR.InputDevices;

namespace VResQ.Core
{
    public enum QuestButtonAction { None, HeadsetView, NextCamera, OperatorMenu, CenterServo, NextRobot, Protocol, Swarm, Horn, SpecialOps, ArmToggle, WebControlDeck }
}

namespace VResQ.Control
{
    public class VResqQuestInput : MonoBehaviour
    {
        public struct Frame { public Vector2 drive, look; public bool leftAvailable, grip, horn, estop; }
        private readonly Dictionary<string, bool> previous = new Dictionary<string, bool>();
        public bool LostControllers { get; private set; }
        public string Status { get; private set; } = "Quest controllers unavailable";
        private bool seenDriveController;
        private readonly List<XRInputDevice> devices = new List<XRInputDevice>();

        public bool Sample(VResqTeleopController teleop, out Frame frame)
        {
            frame = default;
            devices.Clear();
            XRInputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller, devices);
            bool left = false, right = false;
            var cfg = GetComponent<VResqFrameworkConfig>();
            var profile = cfg != null ? cfg.Profile : new VResqProfileData();
            foreach (var device in devices)
            {
                if (!device.isValid) continue;
                bool isLeft = (device.characteristics & InputDeviceCharacteristics.Left) != 0;
                bool isRight = (device.characteristics & InputDeviceCharacteristics.Right) != 0;
                if (!isLeft && !isRight) continue;
                left |= isLeft; right |= isRight;
                device.TryGetFeatureValue(XRCommonUsages.primary2DAxis, out Vector2 axis);
                if (isLeft)
                {
                    frame.drive = ShapeDrive(axis, profile.stickDeadzone, profile.steeringSensitivity, profile.invertDrive, profile.invertSteering);
                    device.TryGetFeatureValue(XRCommonUsages.gripButton, out frame.grip);
                    Button(device, "X", XRCommonUsages.primaryButton, profile.questX, teleop, ref frame);
                    Button(device, "Y", XRCommonUsages.secondaryButton, profile.questY, teleop, ref frame);
                    if (Edge(device, "LClick", XRCommonUsages.primary2DAxisClick)) teleop.SetDriveArmed(!teleop.DriveArmed);
                    if (Edge(device, "Menu", XRCommonUsages.menuButton)) ToggleMenu();
                }
                if (isRight)
                {
                    frame.look = axis.magnitude > profile.stickDeadzone ? axis : Vector2.zero;
                    Button(device, "A", XRCommonUsages.primaryButton, profile.questA, teleop, ref frame);
                    if (Edge(device, "B", XRCommonUsages.secondaryButton))
                    {
                        frame.estop = true;
                        teleop.SetDriveArmed(false);
                        Camera.main?.GetComponent<VResqHeadsetPassthrough>()?.RestoreHud();
                    }
                    Button(device, "RClick", XRCommonUsages.primary2DAxisClick, profile.questRightClick, teleop, ref frame);
                }
            }

            // Unity 6 OpenXR InputSystem fallback (reads XRController.leftHand / rightHand thumbstick directly if XR.InputDevices missed it)
            if (!left || frame.drive == Vector2.zero)
            {
                var leftXr = UnityEngine.InputSystem.XR.XRController.leftHand;
                if (leftXr != null && leftXr.added)
                {
                    left = true;
                    Vector2 rawL = ReadXrStick(leftXr);
                    Vector2 shapedL = ShapeDrive(rawL, profile.stickDeadzone, profile.steeringSensitivity, profile.invertDrive, profile.invertSteering);
                    if (shapedL.sqrMagnitude > frame.drive.sqrMagnitude) frame.drive = shapedL;
                    if (!frame.grip) frame.grip = ReadXrButton(leftXr, "gripPressed") || ReadXrButton(leftXr, "gripButton");
                }
            }
            if (!right || frame.look == Vector2.zero)
            {
                var rightXr = UnityEngine.InputSystem.XR.XRController.rightHand;
                if (rightXr != null && rightXr.added)
                {
                    right = true;
                    Vector2 rawR = ReadXrStick(rightXr);
                    if (rawR.magnitude > profile.stickDeadzone && rawR.sqrMagnitude > frame.look.sqrMagnitude)
                        frame.look = rawR;
                }
            }

            frame.leftAvailable = left;
            LostControllers = seenDriveController && !left;
            seenDriveController = left;
            Status = $"Quest L {(left ? "ready" : "missing")} / R {(right ? "ready" : "missing")}";
            if (!left && !right) previous.Clear();
            return left || right;
        }

        private static Vector2 ReadXrStick(UnityEngine.InputSystem.InputDevice dev)
        {
            if (dev == null) return Vector2.zero;
            var stick = dev.TryGetChildControl<StickControl>("thumbstick")
                ?? dev.TryGetChildControl<StickControl>("primary2DAxis");
            if (stick != null) return stick.ReadValue();
            var vec = dev.TryGetChildControl<Vector2Control>("thumbstick")
                ?? dev.TryGetChildControl<Vector2Control>("primary2DAxis")
                ?? dev.TryGetChildControl<Vector2Control>("joystick");
            return vec != null ? vec.ReadValue() : Vector2.zero;
        }

        private static bool ReadXrButton(UnityEngine.InputSystem.InputDevice dev, string name)
        {
            var btn = dev?.TryGetChildControl<ButtonControl>(name);
            return btn != null && btn.isPressed;
        }

        public static Vector2 ShapeDrive(Vector2 axis, float deadzone, float steering, bool invertDrive, bool invertSteering)
        {
            if (float.IsNaN(axis.x) || float.IsNaN(axis.y) || float.IsInfinity(axis.x) || float.IsInfinity(axis.y) || axis.magnitude <= deadzone) return Vector2.zero;
            float length = Mathf.Clamp01((axis.magnitude - deadzone) / (1 - deadzone));
            // Snappy immediate response curve (84% linear + 16% progressive) for tight, locked-in hand feel.
            axis = axis.normalized * Mathf.Clamp01(0.84f * length + 0.16f * length * length);
            return new Vector2(Mathf.Clamp(axis.x * steering * (invertSteering ? -1 : 1), -1, 1), axis.y * (invertDrive ? -1 : 1));
        }

        private bool Edge(XRInputDevice device, string key, InputFeatureUsage<bool> usage)
        {
            device.TryGetFeatureValue(usage, out bool value);
            bool edge = value && (!previous.TryGetValue(key, out bool old) || !old);
            previous[key] = value;
            return edge;
        }

        private void Button(XRInputDevice device, string key, InputFeatureUsage<bool> usage, QuestButtonAction action, VResqTeleopController teleop, ref Frame frame)
        {
            if (action == QuestButtonAction.Horn) { device.TryGetFeatureValue(usage, out bool held); frame.horn |= held; return; }
            if (!Edge(device, key, usage)) return;
            var view = GetComponent<VResqOperationsPanel>();
            var cfg = GetComponent<VResqFrameworkConfig>();
            switch (action)
            {
                case QuestButtonAction.HeadsetView:
                    if (cfg != null) GetComponent<VResqPresentationControls>()?.SetBackground(!cfg.Profile.headsetPassthrough);
                    break;
                case QuestButtonAction.NextCamera: GetComponent<VResqCameraReceiver>()?.CycleCameraSource(); break;
                case QuestButtonAction.OperatorMenu: ToggleMenu(); break;
                case QuestButtonAction.CenterServo: teleop?.ActionCenter(); break;
                case QuestButtonAction.NextRobot: teleop?.SetDriveArmed(false); teleop?.CycleNextFleetNode(); break;
                case QuestButtonAction.Protocol: view?.Show("Protocol"); break;
                case QuestButtonAction.Swarm: view?.Show("Swarm"); break;
                case QuestButtonAction.SpecialOps: GetComponent<VResQ.HMI.VResqSpecialCommandsPanel>()?.ToggleDrawer(); break;
                case QuestButtonAction.ArmToggle: if (teleop != null) teleop.SetDriveArmed(!teleop.DriveArmed); break;
                case QuestButtonAction.WebControlDeck:
                    var deck = GetComponent<VResQ.HMI.VResqWebControlDeck>() ?? gameObject.AddComponent<VResQ.HMI.VResqWebControlDeck>();
                    deck.Toggle();
                    break;
            }
        }

        private void ToggleMenu()
        {
            Camera.main?.GetComponent<VResqHeadsetPassthrough>()?.RestoreHud();
            var view = GetComponent<VResqOperationsPanel>();
            if (view != null) view.Show(view.ActiveTab == "Controls" ? "Live" : "Controls");
        }
    }
}
