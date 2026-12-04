# V-ResQ Unity Level 5+ — UI & Menu Map

## 1. Visual Theme (`CommandCenterTheme`)
- **Base Surfaces**: Deep Tactical Navy `#0B1120` (`BgNavy`), Panel Graphite `#182234` (`BgGraphite`), Border Slate `#334155` (`BorderSlate`).
- **Semantic Accents**: Info/Paths Cyan `#38BDF8` (`AccentCyan`), Healthy Green `#22C55E` (`StatusGreen`), Warning Amber `#F59E0B` (`StatusAmber`), Safety-Critical Red `#DC2626` (`SafetyRed`, reserved strictly for E-Stop and critical faults).
- **Persistent Safety Chrome**: Top Safety Banner + Header Status + Persistent Global Red **E-STOP** button + Bottom Command ACK footer remain visible across all 12 sections.

## 2. Five Operator Modes (`OperatorModeManager`)
| Mode | Physical Transport | Manual Drive Input | Purpose |
|---|---|---|---|
| `PILOT_MODE` | Allowed | Allowed (suppressed while interacting with menus) | Direct single-robot VR/desktop teleoperation |
| `COMMANDER_MODE` | Allowed | Blocked | Multi-robot tactical table oversight, allocation, mission planning |
| `HYBRID_MODE` | Allowed | Allowed (suppressed while interacting with menus) | Combined teleop + tactical swarm oversight |
| `SIMULATION_MODE` | **Blocked** | **Blocked** | Isolated 2..100 virtual node Simulation Lab (persistent `SIMULATED` banner) |
| `REPLAY_MODE` | **Blocked** | **Blocked** | Strictly read-only playback of recorded `MISSION_REPLAY.json` & CSV benchmarks |

## 3. Twelve-Section Command Center Navigation (`CommandCenterSection`)
1. **Command Center**: Fleet overview, active operator mode, mission FSM state/epoch, coverage/overlap, quick status.
2. **Teleoperation**: Selected mobile robot link/ESP32 status, control authority, manual drive gating (reuses existing `VResqTeleopController`).
3. **Fleet Monitor**: All nodes sorted by `robot_id` (`node_uid` keyed), freshness (`Online`/`Stale`/`Disconnected`), Node One clearly tagged `[RELAY INFRASTRUCTURE]`.
4. **Swarm Control**: Strictly separates **6 Verified Allocation Strategies** (`balanced_spatial`, `hungarian`, `greedy`, `travel_cost`, `load_aware`, `space_time`) from **5 Formations** (`relay_chain`, `wedge`, `line`, `scatter`, `hold`).
5. **Mission Planner**: Draft waypoints inside arena bounds, No-Go zones, disconnected-robot Uncertain Exclusion zones, dry-run validation, and authenticated backend commit.
6. **Active Vision**: Camera view vs `/api/vision/lease` control, mode selector (`manual`, `vr_direct`, `vr_stabilized`, `human_track`, `coop_scan`), single-axis pan fallback vs 2-axis pan-tilt, recenter, stale head-tracking guard.
7. **Digital Twin**: 3D Tactical Table scale, chassis geometry profile (`vresq_a02_3d_printed_v1`), `VisualPerformanceProfile` (`Low`/`Medium`/`High`), render smoothing toggle.
8. **Environmental Intel**: Capability-gated sensor telemetry (BME280, MQ-2, MQ-135, ultrasonic, GPS) with explicit **non-certified gas/O2 safety disclaimer** and `UNAVAILABLE` for missing hardware (zero fabricated values).
9. **System Health**: Coordinator/node CPU/GPU temperature, RAM, disk, load, RTT, AI FPS, telemetry sequence health.
10. **Simulation Lab**: Seeded 2..100 virtual nodes, obstacle layouts (`open`, `corridor_chokepoint`, `cluttered_rubble`, `random_pillars`), packet loss, localization noise, motor asymmetry, fault injection.
11. **Benchmark & Replay**: Load `MISSION_REPLAY.json` & CSV exports, Play/Pause/Step/Scrub, accurate display of timed-out runs (`TIMED OUT / NOT COMPLETED`).
12. **Settings**: Coordinator host/port, polling toggle (`autoPoll = false` default), XR comfort placement (`RecenterCommandCenterToHead`), wrist menu toggle.

## 4. Unity Editor Menu (`V-ResQ > Swarm Command Center`)
- `V-ResQ > Swarm Command Center > Setup` — Idempotently generates `Assets/Scenes/SwarmCommandCenter.unity` and `Assets/VResQ/SwarmCommandCenter/Prefabs/SwarmCommandCenterRig.prefab`.
- `V-ResQ > Swarm Command Center > Validate Scene` — Verifies 0 missing scripts, 1 EventSystem, all managers/UI wired, `autoPoll == false`, physical autonomy disabled by default.
- `V-ResQ > Swarm Command Center > Run Regression Checks` — Executes all 41 automated checks and writes `Logs/swarm_cc_regression_results.json`.
- `V-ResQ > Swarm Command Center > Build Desktop` — Builds `Builds/Windows/VResQ-SwarmCommandCenter.exe` (`SampleScene` + `SwarmCommandCenter`).
