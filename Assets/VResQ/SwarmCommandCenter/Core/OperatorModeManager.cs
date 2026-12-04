using System;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    /// <summary>
    /// Phase U1: Unified operator mode architecture.
    /// Changing mode NEVER automatically arms a robot or initiates physical motion.
    /// SIMULATION_MODE and REPLAY_MODE have strictly zero access to physical command transports.
    /// </summary>
    public enum OperatorMode
    {
        PILOT_MODE = 0,
        COMMANDER_MODE = 1,
        HYBRID_MODE = 2,
        SIMULATION_MODE = 3,
        REPLAY_MODE = 4
    }

    public class OperatorModeManager : MonoBehaviour
    {
        public static OperatorModeManager Instance { get; private set; }

        [SerializeField] private OperatorMode currentMode = OperatorMode.PILOT_MODE;
        [SerializeField] private bool menuInteractionActive = false;

        public OperatorMode CurrentMode => currentMode;
        public bool MenuInteractionActive => menuInteractionActive;

        /// <summary>True only when the current mode permits physical command transport requests.</summary>
        public bool AllowsPhysicalTransport =>
            currentMode == OperatorMode.PILOT_MODE ||
            currentMode == OperatorMode.COMMANDER_MODE ||
            currentMode == OperatorMode.HYBRID_MODE;

        /// <summary>True only when manual teleoperation input is active and not suppressed by UI menus.</summary>
        public bool AllowsManualDriveInput =>
            (currentMode == OperatorMode.PILOT_MODE || currentMode == OperatorMode.HYBRID_MODE) &&
            !menuInteractionActive;

        public bool IsReadOnlyMode => currentMode == OperatorMode.REPLAY_MODE;
        public bool IsSimulationIsolated => currentMode == OperatorMode.SIMULATION_MODE;

        public event Action<OperatorMode, OperatorMode> OnModeChanged;
        public event Action<bool> OnMenuInteractionChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        /// <summary>
        /// Switches operator mode safely. Never arms a robot or sends motion commands.
        /// </summary>
        public void SetMode(OperatorMode nextMode)
        {
            if (nextMode == currentMode)
                return;

            OperatorMode prev = currentMode;
            currentMode = nextMode;
            OnModeChanged?.Invoke(prev, currentMode);
        }

        /// <summary>
        /// Called by XR/Desktop menu interactors so interacting with UI panels never simultaneously drives a robot.
        /// </summary>
        public void SetMenuInteractionActive(bool active)
        {
            if (menuInteractionActive == active)
                return;
            menuInteractionActive = active;
            OnMenuInteractionChanged?.Invoke(menuInteractionActive);
        }

        public static string GetModeDisplayName(OperatorMode mode)
        {
            switch (mode)
            {
                case OperatorMode.PILOT_MODE: return "PILOT (VR TELEOP)";
                case OperatorMode.COMMANDER_MODE: return "COMMANDER (SWARM C2)";
                case OperatorMode.HYBRID_MODE: return "HYBRID (PILOT + MONITOR)";
                case OperatorMode.SIMULATION_MODE: return "SIMULATION LAB [ISOLATED]";
                case OperatorMode.REPLAY_MODE: return "REPLAY [READ-ONLY]";
                default: return mode.ToString();
            }
        }
    }
}
