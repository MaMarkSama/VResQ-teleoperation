# V-ResQ Unified Operation V3 — Original Operation Migration Map (Phase O0)

| Existing Asset / Module | Workspace | Disposition | Notes |
|---|---|---|---|
| `Assets/Scenes/SampleScene.unity` | Unity | **Adapted (Primary Scene)** | Backed up to `Logs/rollback/SampleScene.unity.pre_v3.bak`; embedded `UnifiedOperationV3_Module`; fixed `U+2699` glyph |
| `Assets/Scenes/SwarmCommandCenter.unity` | Unity | **Retained (Dev/Regression)** | Kept for V2 regression compatibility; no longer required for normal operation |
| `VResqClient`, `VResqCameraReceiver`, `VResqAutoDiscovery`, `RescueRobotVRHUD`, `XR Origin`, `EventSystem` | Unity | **Reused Directly** | Zero duplicates created; `VResqConnectionManager` synchronizes endpoints across all clients |
| `VResqSwarmApiClient`, `FleetStateStore`, `OperatorModeManager`, `SafetyAuthorityGuard`, `TacticalTableDigitalTwin`, `MissionPlannerController`, `SimulationLabController`, `BenchmarkReplayController` | Unity | **Embedded in `SampleScene.unity`** | Wired under `UnifiedOperationV3_Module` |
| `NetworkInterfaceManager`, `DynamicRobotDiscoveryService`, `VResqConnectionManager`, `MultiFleetRegistry`, `RemoteAccessGatewayManager`, `RobotProfileManager`, `FirstRunSetupWizardController` | Unity | **Embedded in `SampleScene.unity`** | Accessible directly inside Operation `Network` & `Fleet` tabs |
| `jetson/static/index.html` (`GET /`) | Web | **Adapted (Primary Page)** | Backed up to `reports/rollback/index.html.pre_v3.bak`; loads `/static/unified_operation_v3.js` |
| `jetson/static/app.js`, `style.css`, `swarm.html`, `protocol.html` | Web | **Preserved** | Zero backend Python or ESP32 firmware modifications; all 127 backend tests pass |
