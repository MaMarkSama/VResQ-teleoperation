using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    /// <summary>
    /// Phase U2: 12-section modular navigation menu for V-ResQ Swarm Command Center.
    /// </summary>
    public enum CommandCenterSection
    {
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
        Settings = 11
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
                default: return s.ToString();
            }
        }
    }
}
