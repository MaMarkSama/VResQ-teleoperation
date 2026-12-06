# V-ResQ Unified Operation V3 — Unity vs. Web Operation Parity Matrix

| Capability | Unity Unified Operation (`SampleScene.unity`) | Web Unified Operation (`GET /`, `index.html`) | Parity Notes |
|---|---|---|---|
| Primary Operation Workspace | `SampleScene.unity` (Default Startup Scene) | `GET /` (`ROBOT OPERATIONS CONSOLE`) | **Full Parity** — neither requires leaving Operation |
| 6 Layout Modes (`Pilot`, `Commander`, `Hybrid`, `Engineering`, `Multi-Cam`, `Research`) | `OperationLayoutManager` | `unified_operation_v3.js` Layout Bar | **Full Parity** — local UI preference only |
| 13 Unified Navigation Sections | `UnifiedOperationTab` (`Live..Replay & Bench`) | `TABS` bar (`Live..Replay & Bench`) | **Full Parity** — zero iframes, zero scene reloads |
| Live Teleoperation & Global E-Stop | `VResqClient` + VR HUD + Red E-Stop | `app.js` + Drive Pad + Red E-Stop | **Full Parity** — E-stop never auto-resets |
| Authoritative Backend Swarm / Fleet State | Direct LAN HTTP (`VResqSwarmApiClient`) | Same-origin `fetch("/api/state", "/api/swarm", "/api/swarm/level5/status")` | **Full Parity** — both consume live Node Zero (`172.20.10.4`) |
| OS NIC Enumeration & UDP 8005 Beacon Discovery | **Supported** (`NetworkInterfaceManager` + `DynamicRobotDiscoveryService`) | **Backend-Assisted Only** (`/api/network` & `/api/swarm`) | Honest browser sandbox boundary (JS cannot access raw UDP/OS NICs) |
| 3D World-Space Tactical Table Digital Twin | **Supported** (`TacticalTableDigitalTwin`, 100 pooled nodes) | 2D IMU/Radar & Text Fleet/Mission Cards | 3D spatial XR table is Unity-native |
| Isolated 2..100 Node Simulation Lab | **Supported** (`SimulationLabController`) | Isolated Simulation Status Notice | Heavy 3D multi-agent sim remains Unity-native |
