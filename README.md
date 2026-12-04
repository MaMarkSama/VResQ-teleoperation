# V-ResQ Unity Teleoperation & Level 5+ Swarm Command Center

Unity `6000.3.22f1` XR/Desktop operator interface for the V-ResQ rescue robotics platform on branch `feat/unity-swarm-command-center`. Preserves `Assets/Scenes/SampleScene.unity`, existing teleoperation scripts, and the stable backend Release Candidate (`D:\Desktop\vresq_node_zero`) untouched.

## Operator Quick Start (`Unity 6000.3.22f1`)
1. Open `D:\Desktop\VResQ-teleoperation` in Unity `6000.3.22f1`.
2. Open `Assets/Scenes/SwarmCommandCenter.unity` (or regenerate via **`V-ResQ > Swarm Command Center > Setup`**).
3. Use the top-bar Mode buttons (**`PILOT`**, **`COMMANDER`**, **`HYBRID`**, **`SIM LAB`**, **`REPLAY`**) and the 12-section left navigation rail:
   - **Mission Planner**: Draft waypoints, draw exploration regions, place No-Go zones and simulation obstacles, assign mobile robots (relays blocked), preview reachability, and Undo/Redo before any backend commit. Map clicks never move physical robots.
   - **Fleet Monitor & System Health**: Inspect logical Swarm Network Topology (`RF UNVERIFIED`, measured RTT/HTTP loss, `RSSI=N/A`, heartbeat freshness).
   - **Command Center & Swarm Control**: View backend-authoritative Explainable Swarm Decision traces and timeline events (never fabricated when absent).
   - **Active Vision**: Manage 1 primary full-resolution camera stream + low-rate secondary previews (`<= 2 Hz`), independent camera leases (`/api/vision/lease`), and AI detection overlays.
   - **Digital Twin**: Inspect geometry-scaled chassis footprints (`robot_geometry.json`), safety margins, camera FOV, planned vs. experimental obstacle-aware paths, reservations, and fault exclusion zones.
4. **Global E-Stop** (top-right red button) is always accessible from every mode, sends authenticated `POST /api/estop`, and never auto-resets.

## Automated Verification (`-batchmode`)
```powershell
$env:NO_PROXY = "localhost,127.0.0.1"
& "E:\unity\6000.3.22f1\Editor\Unity.exe" -batchmode -quit `
  -projectPath "D:\Desktop\VResQ-teleoperation" `
  -executeMethod SwarmCommandCenterInteractiveValidation.RunAll `
  -logFile "D:\Desktop\VResQ-teleoperation\Logs\swarm_cc_interactive.log"
```
Latest verified run: **`63 passed, 0 failed`** (`41` baseline + `22` interactive/API/Profiler/HSI checks, exit code `0`).

## Documentation & Reports
- [Architecture](docs/UNITY_SWARM_ARCHITECTURE.md)
- [Verified Live API Contract](docs/UNITY_API_CONTRACT.md)
- [UI & Menu Map](docs/UNITY_UI_MENU_MAP.md)
- [Interactive UI Validation Report](docs/UNITY_INTERACTIVE_VALIDATION_REPORT.md)
- [Unity Profiler Benchmark](docs/UNITY_PROFILER_BENCHMARK.md)
- [HSI Usability Report](docs/UNITY_HSI_USABILITY_REPORT.md)
- [Integration Report](docs/UNITY_INTEGRATION_REPORT.md)
- [Baseline Regression Report](docs/UNITY_REGRESSION_REPORT.md)
- [Known Limitations](docs/UNITY_KNOWN_LIMITATIONS.md)
