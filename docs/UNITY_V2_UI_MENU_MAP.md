# V-ResQ Unity V2 — UI & Menu Map (4 Groups, 21 Sections)

## Persistent Top Bar & Safety Chrome
- **Header**: `V-RESQ V2 | FLEET: <activeFleetId> | <ConnectionMode>:<ConnectionState> | <OperatorMode> | NODES: <N> | FSM: <state> (E<epoch>)`
- **Mode Buttons**: `PILOT` | `COMMANDER` | `HYBRID` | `SIM LAB` | `REPLAY`
- **Global Red `GLOBAL E-STOP` Button**: Accessible from every mode; never auto-clears.

## Four Menu Groups (`CommandCenterMenuGroup`)
### 1. Operations
- `Command Center` — Fleet overview + Explainable Decisions summary
- `Teleoperation` — Single-robot manual drive & menu-focus suppression status
- `Swarm Control` — 6 verified allocation strategies vs. 5 formations + mission FSM
- `Mission Planner` — Waypoint/region/No-Go/sim-obstacle authoring + reachability + Undo/Redo
- `Digital Twin` — 3D Tactical Table footprints, FOV, planned vs. experimental paths, exclusion zones

### 2. Fleet and Network
- `Connection Manager` — Dynamic OS interfaces, connection mode/state, manual URL, lease status
- `Fleet Manager` — Multi-fleet registry, groups, maintenance/quarantine counts
- `Robot Manager` — Unified robot profiles (`robot_geometry.json`) & verified hardware readiness
- `Network Topology` — Logical peer/relay graph (`RF UNVERIFIED`, `RSSI=N/A`, measured RTT/loss)
- `Remote Access` — WireGuard VPN + TLS policy, remote kill-switch, audit log count
- `Fleet Monitor` — Legacy-compatible sorted fleet node health list

### 3. Intelligence
- `Task Management` — Authoritative backend task queue & allocation status
- `Decision Inspector` — Backend-only decision traces & timeline (never fabricated)
- `Active Vision` — Camera lease vs. view + adaptive multi-robot camera wall (`<= 1` primary stream)
- `Environmental Intel` — Capability-gated sensors with non-certified gas/O2 disclaimer
- `Safety Center` — Global E-stop policy, lease invalidation counter, ESP32 watchdog independence

### 4. Research and System
- `Simulation Lab` — Isolated 2..100 virtual node scenarios (zero physical transport)
- `Benchmark & Replay` — Strictly read-only `MISSION_REPLAY.json` & CSV viewer
- `System Health` — Host CPU/GPU/RAM/disk/RTT + logical topology
- `Diagnostics` — Redacted JSON diagnostics bundle (`secretsIncluded: false`)
- `Settings` — Non-secret config persistence & legacy fixed-IP migration
