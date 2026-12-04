# V-ResQ Unity Level 5+ Swarm Command Center — Architecture

## 1. Design Principles
- **Additive Extension, Zero Rebuild**: Extends the existing `D:\Desktop\VResQ-teleoperation` Unity `6000.3.22f1` project on feature branch `feat/unity-swarm-command-center`. Existing `VResqClient`, `VResqTeleopController`, `RescueRobotVRHUD`, `VResqLevel5Adapter`, and `Assets/Scenes/SampleScene.unity` remain completely untouched.
- **Backend Remains Authoritative**: Unity is strictly the operator UI, visualization, XR interaction, and simulation/replay viewer layer. Mission execution, swarm task allocation, fencing epochs, and hardware safety interlocks remain authoritative in the V-ResQ Python backend (`D:\Desktop\vresq_node_zero`).
- **Hardware-Faithful Fleet Classification**: Nodes are keyed by canonical `node_uid` (preserving `robot_id = 0` for Node Zero). **Node One** (Raspberry Pi relay) is classified as `NodeKind.ComputeRelay` and rendered as static network infrastructure — never as a mobile robot and never eligible for motion commands.
- **Safety by Default**: Physical autonomy (`physicalAutonomyEnabled`) defaults to `false`. Opening scenes, selecting nodes, switching modes, or browsing UI panels never arms or moves any physical robot. `SIMULATION_MODE` and `REPLAY_MODE` are strictly isolated from physical HTTP/UDP/WebSocket transports.

## 2. Subsystem Topology
All new scripts live under `Assets/VResQ/SwarmCommandCenter/` in namespace `VResQ.SwarmCommandCenter`:

```text
Assets/VResQ/SwarmCommandCenter/
├── Core/
│   ├── OperatorModeManager.cs      # U1: 5 operator modes, transport & manual-drive gating
│   ├── FleetStateStore.cs          # U3: canonical node_uid store, ComputeRelay, freshness, seq guard
│   ├── VResqSwarmApiClient.cs      # U11: throttled polling, exponential backoff, ACK lifecycle
│   └── SafetyAuthorityGuard.cs     # U13: global E-stop, physical mission authority gates
├── UI/
│   ├── CommandCenterTheme.cs       # U2: dark navy/graphite/cyan/green/amber/red palette + 12 sections
│   ├── SwarmCommandCenterUI.cs     # U2/U4/U8: 12-section UI, 6 strategies vs 5 formations, Env Intel
│   ├── MissionPlannerController.cs # U5: arena bounds, No-Go/Uncertain zones, dry-run & commit
│   └── ActiveVisionPanelController.cs # U7: camera lease vs view, single-axis fallback, head-track guard
├── DigitalTwin/
│   └── TacticalTableDigitalTwin.cs # U6/U14: audited cm->m & yaw conversion, geometry JSON, 2..100 pooling
├── Simulation/
│   ├── SimulationLabController.cs  # U9: isolated 2..100 virtual node scenarios, fault injection
│   └── BenchmarkReplayController.cs# U10: read-only MISSION_REPLAY.json & CSV benchmark player
├── XR/
│   └── XRTacticalInteractor.cs     # U12: XR ray / desktop table clicks, wrist menu, single EventSystem
└── Prefabs/
    └── SwarmCommandCenterRig.prefab# U15: reusable additive command-center rig
```

## 3. Coordinate System & Handedness Audit
| Domain | Frame | Units | Heading / Yaw |
|---|---|---|---|
| V-ResQ Backend (`SwarmFrame`) | Right-handed 2D XY (`+X` East, `+Y` North) | Centimeters (`cm`) | `theta` in radians, CCW positive from `+X` |
| Unity 3D Tactical Table | Left-handed 3D XZ (`+X` East, `+Z` North, `+Y` Up) | Meters (`m`, default `0.35 m` per backend `100 cm`) | `Y` Euler degrees, CW positive from `+Z` |

Verified conversions in `TacticalTableDigitalTwin`:
- `localPos = (poseCm.x * metersPerBackendMeter * 0.01f, tableSurfaceY, poseCm.y * metersPerBackendMeter * 0.01f)`
- `unityYawDeg = Mathf.Repeat(90f - thetaRad * Mathf.Rad2Deg, 360f)`
- Render smoothing (`Vector3.Lerp` / `Quaternion.Slerp`) operates solely on the marker transform; authoritative backend poses remain unmodified in `FleetStateStore`.

## 4. Object Pooling & Scale Architecture (2..100 Nodes)
`TacticalTableDigitalTwin` maintains `_activeMarkers` and `_markerPool` (`Queue<GameObject>`). Shrinking from 100 simulated nodes back to 2 returns all 98 unused markers to `_markerPool` with zero `Destroy()` calls and bounded trajectory buffers controlled by `VisualPerformanceProfile` (`Low=25`, `Medium=80`, `High=200` points per node).
