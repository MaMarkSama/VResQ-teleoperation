# V-ResQ Unified Operation V3 — UI & Menu Map (Phases O2–O4)

## Persistent Unified Operation Shell (Unity & Web)
- **Top Bar**: Active Layout, Active Fleet, Active Robot (`node_uid`), Connection Mode/State, Measured Network RTT, Data Provenance (`LIVE`, `SIMULATED`, `ESTIMATED`, `STALE`, `UNAVAILABLE`, `NOT VERIFIED`), `PHYS AUTO: OFF`, and persistent red **`E-STOP`** button.
- **6 Layout Modes**:
  1. `PILOT_LAYOUT` — Original teleoperation cockpit unobstructed (drawer & 3D table hidden).
  2. `COMMANDER_LAYOUT` — Expands Unified Drawer + full-scale 3D Tactical Table Digital Twin.
  3. `HYBRID_LAYOUT` — Shows Unified Drawer + compact 0.55x Tactical Table alongside primary view.
  4. `ENGINEERING_LAYOUT` — Hardware Engineering, ESP32/TELEM/Sensor/Protocol readiness.
  5. `MULTI_CAMERA_LAYOUT` — Active Vision & Multi-Robot Camera Wall.
  6. `RESEARCH_LAYOUT` — Isolated Simulation Lab & Read-Only Replay/Benchmarks.

## 13 Unified Operation Tabs (`UnifiedOperationTab`)
1. `Live` | 2. `Telemetry` | 3. `Protocol` | 4. `Swarm` | 5. `Mission` | 6. `Network` | 7. `Fleet` | 8. `Vision` | 9. `System` | 10. `Controls` | 11. `Settings` | 12. `Simulation` | 13. `Replay & Bench`

Switching tabs or layouts **never reloads scenes, never duplicates API/camera clients, and never initiates physical robot motion.**
