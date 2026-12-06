# V-ResQ Unified Operation V3 — Architecture

## 1. Unified Single-Workspace Principle
- **Unity Primary Scene**: `Assets/Scenes/SampleScene.unity` (branch `feat/unified-operation-v3`) is now the single operational workspace. `SwarmCommandCenter.unity` is retained strictly for development/regression reference and is no longer required as a separate operational scene.
- **Web Primary Route**: `GET /` (`jetson/static/index.html` on branch `feat/web-unified-operation-v3`) is now the unified Web Operation workspace via `jetson/static/unified_operation_v3.js` with zero iframes. Legacy `/swarm` and `/protocol` routes remain preserved for compatibility.

## 2. Singleton Reuse Inside `SampleScene.unity`
`UnifiedOperationV3Editor.IntegrateIntoSampleScene()` mounts a single additive `UnifiedOperationV3_Module` inside `SampleScene.unity` and binds directly to existing scene singletons (verified by `O16_SingletonRigAndClientHygiene`):
- **`EventSystem`**: `1` (reused)
- **`XROrigin`**: `1` (reused)
- **`VResqClient`**: `1` (reused; synchronized dynamically via `VResqConnectionManager`)
- **`VResqCameraReceiver`**: `1` (reused; stream URL synchronized dynamically via `VResqConnectionManager`)
- **`RescueRobotVRHUD` + `VResqPresentationControls`**: `1` (preserved untouched; `VResqRegressionChecks.VerifyScene()` passes 100%)

## 3. Core V3 Unification Modules
- `UnifiedOperationShellController.cs`: 13-tab shell, persistent Fleet/Network/Layout/Provenance/Safety bar, First-Run Setup Wizard trigger.
- `OperationLayoutManager.cs`: 6 layouts (`PILOT`, `COMMANDER`, `HYBRID`, `ENGINEERING`, `MULTI_CAMERA`, `RESEARCH`) inside `SampleScene.unity` without scene reloads.
- `UnifiedOperationInputContext.cs`: 6 explicit input contexts (`UiNavigation`, `Teleoperation`, `MissionEditing`, `CameraControl`, `Simulation`, `Replay`) preventing UI/mission edits from generating drive commands.
- `HardwareEngineeringPanelController.cs`: Read-only commissioning & hardware diagnostics (`PASS` / `FAIL` / `BLOCKED` / `NOT EXECUTED`).
