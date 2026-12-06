# V-ResQ Unity V2 — Multi-Fleet Registry & Robot Profile Schema

## 1. Fleet Descriptor Schema (`MultiFleetRegistry`)
```json
{
  "fleetId": "default-local",
  "displayName": "Local LAN Fleet",
  "coordinatorEndpoint": "http://172.20.10.4:8000",
  "isRemoteVpn": false,
  "missionEpoch": 1,
  "activeStrategy": "balanced_spatial",
  "memberNodeUids": ["vresq-node-zero-primary", "node-one-relay"],
  "maintenanceNodeUids": [],
  "quarantinedNodeUids": [],
  "robotGroups": { "alpha": ["vresq-node-zero-primary"] }
}
```
- **Node Types (`VResqNodeType`)**: `MOBILE_ROBOT`, `RELAY`, `COMPUTE`, `COORDINATOR`, `OBSERVER`, `SIMULATED_ROBOT` (strictly separated from mission role).
- **No Hardcoded 3-Node Limit**: Fleets and nodes are stored in dynamic dictionaries; `N18` benchmarked 100 simulated nodes in `0.416 ms`.
- **Credential-Free Export**: `ExportRegistryJsonRedacted()` and `RobotProfileManager.ExportProfilesJsonRedacted()` never contain tokens or secrets.

## 2. Robot Profile Schema (`RobotProfileManager`)
Reuses `D:\Desktop\vresq_node_zero\jetson\config\robot_geometry.json` (`length_cm`, `width_cm`, `wheelbase_cm`, `collision_radius_cm`, `safety_margin_cm`) and strictly separates advertised `cap_*` flags from `verifiedHardwareReady` (which resets to `false` whenever dimensions or imported profiles change).
