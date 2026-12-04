# V-ResQ Unity Level 5+ — Regression & Scale Report

## 1. Execution Summary
- **Command Executed**:
  ```powershell
  "E:\unity\6000.3.22f1\Editor\Unity.exe" -batchmode -nographics -quit `
    -projectPath "D:\Desktop\VResQ-teleoperation" `
    -executeMethod SwarmCommandCenterRegressionChecks.RunAll `
    -logFile "D:\Desktop\VResQ-teleoperation\Logs\swarm_cc_regression.log"
  ```
- **Unity Version**: `6000.3.22f1`
- **Timestamp (UTC)**: `2026-12-04T10:42:45.5150332Z`
- **Exit Code**: `0`
- **Script Compilation**: `0` errors across `Assembly-CSharp.dll` and `Assembly-CSharp-Editor.dll`
- **Automated Checks**: **`41` passed, `0` failed**
- **Machine-Readable Artifact**: `Logs/swarm_cc_regression_results.json`

## 2. Check Coverage Breakdown (41 / 41 PASS)
| Category | Count | Key Verified Behaviors |
|---|---:|---|
| Operator Mode & Transport Isolation | 5 | `PILOT_MODE` drive gating, menu-focus drive suppression, `SIMULATION_MODE` & `REPLAY_MODE` block physical POSTs |
| FleetStateStore & Node Classification | 6 | `node_uid` keying, `robot_id=0` preserved, Node One classified `ComputeRelay`, missing physical sensors stay unavailable, out-of-order `telem_seq` rejected, `Online -> Stale -> Disconnected` transitions |
| SafetyAuthorityGuard & Global E-Stop | 6 | Relay rejected for physical mission, `physicalAutonomyEnabled=false` default blocks mission, unverified localization blocks mission, latched E-stop blocks mission, Global E-Stop accessible from `SIMULATION_MODE` |
| MissionPlannerController | 4 | Out-of-bounds rejected, No-Go zone rejected, `UncertainZoneRecord` rejected, valid waypoint accepted |
| ActiveVisionPanelController | 4 | `ai_track -> human_track` & `swarm_scan -> coop_scan` alias normalization, head-tracking freshness window, single-axis fallback (`pan` clamped `165°`, `tilt` fixed `90°`) |
| TacticalTableDigitalTwin & Geometry | 3 | Backend cm <-> Unity local m roundtrip `< 0.01 cm`, yaw handedness (`0 rad -> 90°`, `pi/2 -> 0°`), real `robot_geometry.json` (`vresq_a02_3d_printed_v1`, `28x22 cm`) |
| Pooled Scale Benchmarks (2..100 nodes) | 6 | All 5 scales synced accurately + shrink `100 -> 2` returned `98` markers cleanly to pool |
| BenchmarkReplayController | 4 | Real `MISSION_REPLAY.json` (`60` frames) & `BENCHMARK_COMPARISON.csv` (`60` rows) loaded read-only, `Step(1)` works, timed-out runs formatted `TIMED OUT / NOT COMPLETED` |
| UI & Scene Validation | 3 | 6 verified strategies separated from 5 formations; `SetupCommandCenterScene` + `ValidateScene` pass (0 missing scripts, 1 EventSystem, `autoPoll=false`, prefab created) |

## 3. Measured 3D Tactical Table Object-Pooling Timings (`Stopwatch`)
| Simulated Nodes | Sync Time (ms) | Active Markers | Pooled Markers | Notes |
|---:|---:|---:|---:|---|
| 2 | `214.321` | 2 | 0 | Cold first-primitive & URP material warmup |
| 10 | `0.760` | 10 | 0 | Warm steady-state allocation |
| 20 | `0.601` | 20 | 0 | Warm steady-state |
| 50 | `1.198` | 50 | 0 | Sub-2 ms sync |
| 100 | `1.766` | 100 | 0 | Sub-2 ms sync for 100-node swarm |
| 100 -> 2 shrink | — | 2 | 98 | Zero `Destroy()` calls; all 98 markers pooled for reuse |
