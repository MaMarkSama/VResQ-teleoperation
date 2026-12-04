# V-ResQ Unity Level 5+ — Human-Swarm Interaction (HSI) Usability Report

- **Test Environment**: Simulated 6-node swarm in `SwarmCommandCenter.unity` (`SIMULATION_MODE` / isolated mock; zero physical robot actuation).
- **Timestamp (UTC)**: `2026-12-04T11:27:23.3525678Z`
- **Source Artifact**: `Logs/swarm_cc_interactive_validation.json`

## 1. Automated Workflow Metrics (3 Operator Workflows)
| Workflow | Completion Time (ms) | UI Interactions | Mode-Switch (ms) | Node-Select (ms) | Operator Errors | Mission-State Comprehended |
|---|---:|---:|---:|---:|---:|---|
| 1. **Pilot** — Single-robot control (`PILOT_MODE` -> select `sim-robot-0` -> Teleop view) | `0.322` | `3` | `0.003` | `0.245` | `0` | **YES** (`SIM Robot 0` visible, `AllowsManualDriveInput=True`) |
| 2. **Commander** — Fleet oversight & authoring (`COMMANDER_MODE` -> Mission Planner -> draw region -> set `balanced_spatial` -> Swarm Control) | `0.137` | `5` | `0.002` | `0.000` | `0` | **YES** (`balanced_spatial` active, `AllowsManualDriveInput=False`) |
| 3. **Hybrid** — Takeover one robot while monitoring fleet (`HYBRID_MODE` -> select `sim-robot-2` -> Command Center) | `0.054` | `3` | `0.001` | `0.002` | `0` | **YES** (`SIM Robot 2` visible, `AllowsManualDriveInput=True`) |

## 2. Safety & Ergonomic Observations
- **Zero Accidental Actuation**: Mode switching (`PILOT` <-> `COMMANDER` <-> `HYBRID` <-> `SIM LAB` <-> `REPLAY`), node selection, and map clicks never send physical motion commands.
- **Menu-Focus Drive Suppression**: `OperatorModeManager.SetMenuInteractionActive(true)` suppresses manual drive input while interacting with menus in `PILOT_MODE` and `HYBRID_MODE`.
- **Human-Subject Study Pending**: The timings above measure deterministic UI/controller responsiveness in automated workflow execution; live human-operator trials (Desktop & Meta Quest / OpenXR HMD) will be conducted once hardware and headset testing begin.
