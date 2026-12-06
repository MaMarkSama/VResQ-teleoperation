using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    public enum CommandCenterMenuGroup
    {
        Operations = 0,
        FleetAndNetwork = 1,
        Intelligence = 2,
        ResearchAndSystem = 3
    }

    /// <summary>
    /// Phase U2 + N9: Modular navigation menu for V-ResQ Unity V2 Swarm Command Center.
    /// Preserves all original U2 section identifiers while expanding to the full 4-group V2 hierarchy.
    /// </summary>
    public enum CommandCenterSection
    {
        // Operations
        CommandCenter = 0,
        Teleoperation = 1,
        FleetMonitor = 2,
        SwarmControl = 3,
        MissionPlanner = 4,
        ActiveVision = 5,
        DigitalTwin = 6,
        EnvironmentalIntelligence = 7,
        SystemHealth = 8,
        SimulationLab = 9,
        BenchmarkAndReplay = 10,
        Settings = 11,
        // V2 Fleet & Network + Intelligence + Research/System additions
        ConnectionManager = 12,
        FleetManager = 13,
        RobotManager = 14,
        NetworkTopology = 15,
        RemoteAccess = 16,
        TaskManagement = 17,
        DecisionInspector = 18,
        SafetyCenter = 19,
        Diagnostics = 20
    }

    /// <summary>
    /// Tactical rescue command center palette: dark navy & graphite base, cyan info/paths,
    /// green healthy, amber warning, red reserved strictly for safety-critical conditions.
    /// </summary>
    public static class CommandCenterTheme
    {
        public static readonly Color BgNavy = new Color(0.043f, 0.067f, 0.125f, 0.96f);       // #0B1120
        public static readonly Color BgGraphite = new Color(0.094f, 0.133f, 0.204f, 0.95f);   // #182234
        public static readonly Color BorderSlate = new Color(0.200f, 0.255f, 0.333f, 1.0f);   // #334155
        public static readonly Color AccentCyan = new Color(0.220f, 0.741f, 0.973f, 1.0f);    // #38BDF8
        public static readonly Color StatusGreen = new Color(0.133f, 0.773f, 0.369f, 1.0f);   // #22C55E
        public static readonly Color StatusAmber = new Color(0.961f, 0.620f, 0.043f, 1.0f);   // #F59E0B
        public static readonly Color SafetyRed = new Color(0.863f, 0.149f, 0.149f, 1.0f);     // #DC2626
        public static readonly Color TextPrimary = new Color(0.945f, 0.961f, 0.976f, 1.0f);   // #F1F5F9
        public static readonly Color TextMuted = new Color(0.580f, 0.639f, 0.722f, 1.0f);     // #94A3B8

        public static CommandCenterMenuGroup GroupOf(CommandCenterSection s)
        {
            switch (s)
            {
                case CommandCenterSection.CommandCenter:
                case CommandCenterSection.Teleoperation:
                case CommandCenterSection.SwarmControl:
                case CommandCenterSection.MissionPlanner:
                case CommandCenterSection.DigitalTwin:
                    return CommandCenterMenuGroup.Operations;
                case CommandCenterSection.FleetMonitor:
                case CommandCenterSection.ConnectionManager:
                case CommandCenterSection.FleetManager:
                case CommandCenterSection.RobotManager:
                case CommandCenterSection.NetworkTopology:
                case CommandCenterSection.RemoteAccess:
                    return CommandCenterMenuGroup.FleetAndNetwork;
                case CommandCenterSection.TaskManagement:
                case CommandCenterSection.DecisionInspector:
                case CommandCenterSection.ActiveVision:
                case CommandCenterSection.EnvironmentalIntelligence:
                case CommandCenterSection.SafetyCenter:
                    return CommandCenterMenuGroup.Intelligence;
                default:
                    return CommandCenterMenuGroup.ResearchAndSystem;
            }
        }

        public static string SectionLabel(CommandCenterSection s)
        {
            switch (s)
            {
                case CommandCenterSection.CommandCenter: return "Command Center";
                case CommandCenterSection.Teleoperation: return "Teleoperation";
                case CommandCenterSection.FleetMonitor: return "Fleet Monitor";
                case CommandCenterSection.SwarmControl: return "Swarm Control";
                case CommandCenterSection.MissionPlanner: return "Mission Planner";
                case CommandCenterSection.ActiveVision: return "Active Vision";
                case CommandCenterSection.DigitalTwin: return "Digital Twin";
                case CommandCenterSection.EnvironmentalIntelligence: return "Environmental Intel";
                case CommandCenterSection.SystemHealth: return "System Health";
                case CommandCenterSection.SimulationLab: return "Simulation Lab";
                case CommandCenterSection.BenchmarkAndReplay: return "Benchmark & Replay";
                case CommandCenterSection.Settings: return "Settings";
                case CommandCenterSection.ConnectionManager: return "Connection Manager";
                case CommandCenterSection.FleetManager: return "Fleet Manager";
                case CommandCenterSection.RobotManager: return "Robot Manager";
                case CommandCenterSection.NetworkTopology: return "Network Topology";
                case CommandCenterSection.RemoteAccess: return "Remote Access";
                case CommandCenterSection.TaskManagement: return "Task Management";
                case CommandCenterSection.DecisionInspector: return "Decision Inspector";
                case CommandCenterSection.SafetyCenter: return "Safety Center";
                case CommandCenterSection.Diagnostics: return "Diagnostics";
                default: return s.ToString();
            }
        }
    }
}
