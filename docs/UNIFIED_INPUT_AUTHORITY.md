# V-ResQ Unified Operation V3 — Unified Input & Control Authority (Phases O16–O17)

## 1. Six Explicit Input Contexts (`UnifiedOperationInputContext`)
| Input Context | `DriveInputPermitted` | Purpose |
|---|---|---|
| `Teleoperation` | Allowed (only when `PILOT_MODE` or `HYBRID_MODE`) | Manual VR/keyboard/joystick drive on active robot |
| `UiNavigation` | **Blocked** | Navigating 13 tabs, 6 layouts, settings, fleet manager |
| `MissionEditing` | **Blocked** | Authoring waypoints, exploration regions, No-Go zones |
| `CameraControl` | **Blocked** | Independent Active Vision / gimbal lease control |
| `Simulation` | **Blocked** | Isolated 2..100 node virtual simulation (zero physical transport) |
| `Replay` | **Blocked** | Strictly read-only mission replay |

## 2. Verified Singleton & Authority Guarantees (`SampleScene.unity`)
- `EventSystem`: `1` | `XROrigin`: `1` | `VResqClient`: `1` | `VResqCameraReceiver`: `1` (zero duplicate drive publishers).
- Switching endpoints via `VResqConnectionManager` atomically updates `VResqClient`, `VResqCameraReceiver`, `VResqSwarmApiClient`, and `VResqLevel5Adapter` AND invalidates any active control lease.
- `mission_enabled = false`, `physical_autonomy_enabled = false`, E-stop never auto-clears, and ESP32 hardware watchdog remains independent of Unity and Web.
