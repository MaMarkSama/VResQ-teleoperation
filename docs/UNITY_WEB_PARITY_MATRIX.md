# V-ResQ Unified Operation V3.1 — Unity & Web Feature Parity Matrix (Task 7)

| Operational Feature | Unity V3.1 (`SampleScene.unity`) | Web V3.1 (`GET /`) | Runtime Wiring | Backend API | Auth & Authority | Data Provenance |
|---|---|---|---|---|---|---|
| Primary Operation Cockpit & Teleop | `RescueRobotVRHUD` + `VResqClient` | `index.html` + `app.js` | **Wired** | `/ws`, `/api/state` | Operator token + backend lease | `LIVE` / `SIMULATED` / `UNAVAILABLE` |
| 6 Operational Layout Presets | `OperationLayoutManager` | `unified_operation_v3.js` | **Wired** | Local UI only | Zero motion authority | Local UI preference |
| Workspace Customization (`Scale`, `Sidebars`, `Full Cam`, `Reset`) | `OperationLayoutManager` + local JSON file | `unified_operation_v3.js` (in-memory) | **Wired** | Local UI only | Zero motion authority | Local UI (no `localStorage` on Web) |
| 13 Unified Operation Tabs | `UnifiedOperationShellController` | `unified_operation_v3.js` (`TABS`) | **Wired** | Shared read-only APIs | Zero motion on tab switch | Synced from `/api/state` |
| Swarm Control & 6 Verified Strategies | `SwarmCommandCenterUI` + `UnifiedOperationShellController` | `Swarm` tab card | **Wired** | `/api/swarm/level5/*` | `X-VResQ-Token` required | Backend-authoritative |
| Explainable Swarm Decisions | `ExplainableDecisionController` | `/api/swarm/level5/status` | **Wired** | `/api/swarm/level5/status` | Read-only | Never fabricated if absent |
| Unified Operational Timeline | `OperationalTimelineController` (bounded 200) | `Network` tab timeline (bounded 100) | **Wired** | `/api/swarm/timeline` + live events | Read-only | `LIVE` / `SIMULATED` / `REPLAY` tagged |
| 14-Check Hardware & Mission Readiness | `HardwareEngineeringPanelController` | `evaluate14ReadinessChecks()` | **Wired** | `/api/state`, `/api/camera`, JSON reports | Read-only (zero motor energization) | `PASS`/`FAIL`/`BLOCKED`/`NOT EXECUTED` |
| Live Node Zero CSI Camera (`19.98 FPS`) | `VResqCameraReceiver` + `MultiRobotCameraWallController` | `LIVE VIEW` + `Vision` tab | **Wired** | `/api/camera`, `/api/v1/observation/stream` | Independent `/api/vision/lease` | Real `2.44 Mbps` live stream |
| OS NIC Enumeration & UDP 8005 Discovery | **Supported** (`NetworkInterfaceManager` + `DynamicRobotDiscoveryService`) | **Backend-Assisted Only** (`/api/network`, `/api/swarm`) | **Wired** | `/api/network`, `/api/swarm` | Discovery != Trust | Honest browser sandbox limit |
| 3D World-Space Tactical Table + Map Click Select | **Supported** (`TacticalTableDigitalTwin.SelectRobotAtTableLocal`) | 2D IMU/Radar + Fleet cards | **Wired** | `robot_geometry.json` + `/api/swarm` | Map clicks never move robots | `VERIFIED` vs `ESTIMATED` vs `SIMULATED` |
| Isolated 2..100 Node Simulation & Replay | **Supported** (`SimulationLabController`, `BenchmarkReplayController`) | Read-only Simulation/Replay status | **Wired** | Isolated (zero physical transport) | Blocked from physical endpoints | Tagged `SIMULATED` / `REPLAY` |
