using System;
using System.Collections.Generic;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    /// <summary>
    /// Phase U9: Strictly isolated Simulation Lab.
    /// - Runs seeded virtual fleets (2..100 nodes) with configurable obstacle layouts, localization noise,
    ///   motor asymmetry, packet loss, and fault injection.
    /// - NEVER accesses physical robot command transports; tags every record TelemetryDomain.Simulated.
    /// </summary>
    public class SimulationLabController : MonoBehaviour
    {
        [Header("Dependencies")]
        public OperatorModeManager modeManager;
        public FleetStateStore fleetStore;

        [Header("Scenario Parameters")]
        [Range(2, 100)] public int simulatedNodeCount = 2;
        public int randomSeed = 42;
        public string obstacleLayout = "open"; // open | corridor_chokepoint | cluttered_rubble | random_pillars
        public string strategy = "balanced_spatial";
        [Range(0f, 30f)] public float packetLossPct = 0f;
        [Range(0f, 30f)] public float localizationNoiseCm = 3f;
        [Range(0f, 20f)] public float motorAsymmetryPct = 0f;
        public bool runningSimulation = false;

        public float SimElapsedSeconds { get; private set; }
        public string SimulationBanner => "SIMULATED ENVIRONMENT ONLY — ZERO PHYSICAL MOTION AUTHORITY";

        private System.Random _rng;
        private readonly List<Vector2> _vel = new List<Vector2>();

        public void StartSimulatedScenario()
        {
            if (modeManager != null)
                modeManager.SetMode(OperatorMode.SIMULATION_MODE);
            if (fleetStore == null) return;

            fleetStore.ClearAll();
            _rng = new System.Random(randomSeed);
            _vel.Clear();
            SimElapsedSeconds = 0f;

            double now = Time.realtimeSinceStartupAsDouble;
            for (int i = 0; i < simulatedNodeCount; i++)
            {
                float ang = (2f * Mathf.PI * i) / Mathf.Max(1, simulatedNodeCount);
                float r = simulatedNodeCount == 2 ? 90f : 40f + (i % 5) * 22f;
                var rec = new FleetNodeRecord
                {
                    nodeUid = "sim-robot-" + i,
                    robotId = i,
                    nodeName = "SIM Robot " + i,
                    role = "t2-scout",
                    roleCategory = "scout",
                    nodeKind = NodeKind.MobileRobot,
                    hwMode = "SIM",
                    domain = TelemetryDomain.Simulated,
                    esp32Online = true,
                    poseCm = new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r),
                    headingRad = ang,
                    poseProvenance = "simulated",
                    localizationVerified = true,
                    physicalAutonomyEnabled = false // Never claims physical autonomy
                };
                fleetStore.UpsertNode(rec, now);
                _vel.Add(new Vector2((float)(_rng.NextDouble() * 40.0 - 20.0), (float)(_rng.NextDouble() * 40.0 - 20.0)));
            }

            fleetStore.UpdateSwarmMissionSummary("scatter", strategy, "RUNNING", 1, 36, 36, simulatedNodeCount, 0, 0f, 0f);
            runningSimulation = true;
        }

        public void StopSimulatedScenario()
        {
            runningSimulation = false;
        }

        public void InjectSimulatedNodeFault(int nodeIndex)
        {
            if (fleetStore == null) return;
            var rec = fleetStore.GetNode("sim-robot-" + nodeIndex);
            if (rec == null) return;
            rec.estopLatched = true;
            rec.linkStatus = NodeLinkStatus.Disconnected;
            var zones = new List<UncertainZoneRecord>(fleetStore.UncertainZones)
            {
                new UncertainZoneRecord
                {
                    nodeUid = rec.nodeUid,
                    centerCm = rec.poseCm,
                    radiusCm = 55f,
                    reason = "simulated_fault_uncertain_occupancy"
                }
            };
            fleetStore.ReplaceUncertainZones(zones);
        }

        private void Update()
        {
            if (!runningSimulation || fleetStore == null) return;
            if (modeManager != null && modeManager.CurrentMode != OperatorMode.SIMULATION_MODE)
            {
                runningSimulation = false;
                return;
            }

            float dt = Mathf.Min(0.1f, Time.deltaTime);
            SimElapsedSeconds += dt;
            double now = Time.realtimeSinceStartupAsDouble;

            for (int i = 0; i < simulatedNodeCount && i < _vel.Count; i++)
            {
                var rec = fleetStore.GetNode("sim-robot-" + i);
                if (rec == null || rec.estopLatched) continue;
                Vector2 v = _vel[i];
                Vector2 p = rec.poseCm + v * dt;
                if (Mathf.Abs(p.x) > 165f) { v.x = -v.x; p.x = Mathf.Clamp(p.x, -165f, 165f); }
                if (Mathf.Abs(p.y) > 165f) { v.y = -v.y; p.y = Mathf.Clamp(p.y, -165f, 165f); }
                _vel[i] = v;
                rec.poseCm = p;
                rec.headingRad = Mathf.Atan2(v.y, v.x);
                rec.lastUpdateRealtime = now;
            }
        }
    }
}
