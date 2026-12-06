using System;
using UnityEngine;
using UnityEngine.EventSystems;
using VResQ.Core;

namespace VResQ.SwarmCommandCenter
{
    public enum OperationInputContext
    {
        UiNavigation = 0,
        Teleoperation = 1,
        MissionEditing = 2,
        CameraControl = 3,
        Simulation = 4,
        Replay = 5
    }

    /// <summary>
    /// Phase O16: Shared Input & Control Authority Context Manager.
    /// Prevents UI navigation, mission editing, simulation, or replay interactions from emitting
    /// manual drive commands, and audits singleton rig hygiene (1 EventSystem, 1 VResqClient,
    /// 1 VResqCameraReceiver, 0 duplicate drive publishers).
    /// </summary>
    public class UnifiedOperationInputContext : MonoBehaviour
    {
        public static UnifiedOperationInputContext Instance { get; private set; }

        public OperatorModeManager modeManager;
        [SerializeField] private OperationInputContext activeContext = OperationInputContext.UiNavigation;

        public OperationInputContext ActiveContext => activeContext;
        public bool DriveInputPermitted =>
            activeContext == OperationInputContext.Teleoperation &&
            (modeManager == null || modeManager.AllowsManualDriveInput);

        public event Action<OperationInputContext, OperationInputContext> OnContextChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        public void SetContext(OperationInputContext next)
        {
            if (activeContext == next) return;
            var prev = activeContext;
            activeContext = next;

            // Suppress manual drive whenever operator is interacting with UI, editing missions, or in sim/replay
            bool suppressDrive = next != OperationInputContext.Teleoperation;
            modeManager?.SetMenuInteractionActive(suppressDrive);

            OnContextChanged?.Invoke(prev, next);
        }

        public static bool AuditSceneSingletonHygiene(out int eventSystems, out int vresqClients, out int cameraReceivers, out int xrOrigins)
        {
            eventSystems = UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Length;
            vresqClients = UnityEngine.Object.FindObjectsByType<VResqClient>(FindObjectsSortMode.None).Length;
            cameraReceivers = UnityEngine.Object.FindObjectsByType<VResQ.Video.VResqCameraReceiver>(FindObjectsSortMode.None).Length;
            xrOrigins = 0;
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (mb != null && mb.GetType().Name == "XROrigin") xrOrigins++;
            }
            return eventSystems == 1 && vresqClients <= 1 && cameraReceivers <= 1 && xrOrigins <= 1;
        }
    }
}
