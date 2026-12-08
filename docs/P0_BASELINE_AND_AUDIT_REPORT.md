# V-ResQ P0 Baseline & 4-Folder Integration Audit Report

- **Audit Date**: 2026-12-07
- **Plan Reference**: `D:\Desktop\VResQ_Network_HUD_Web_Unity_Implementation_Plan.md` (P0 / P1)
- **Active Unity Branch**: `feat/p0-p1-node-registry-fencing` (branched cleanly from `main` @ `e248810 UpdateVR20`)

## 1. Source & Hardware Identity Baseline Across All 4 Folders
| Folder | Git / Version | Canonical `node_uid` | `robot_id` / `cluster_id` | `role` | ESP32 Firmware (`.ino` size — DO NOT cross-copy) |
|---|---|---|---|---|---|
| `D:\Desktop\VResQ-teleoperation` | `main` @ `e248810` (`UpdateVR20`, Unity `6000.3.22f1`) | Client | — | VR/Desktop HUD | — |
| `D:\Desktop\vresq_node_zero` | `feat/web-unified-operation-v3` (base RC `b789077`) | `vresq-node-zero-primary` | `1` / `0` | `t2-dashboard` | `31,341 B` (`vresq_esp32_firmware.ino`) |
| `D:\Desktop\vresq_node_one` | Local node folder (distinct HW/FW) | `vresq-node-one-secondary` | `2` / `0` | `t2-follower` | `23,216 B` (`vresq_esp32_firmware.ino`) |
| `D:\Desktop\vresq_node_two` | Local node folder (distinct HW/FW) | `vresq-node-two-scout` | `3` / `0` | `t2-scout` | `20,016 B` (`vresq_esp32_firmware.ino`) |

## 2. Actual Build Scene (`ProjectSettings/EditorBuildSettings.asset`)
- **Single Enabled Build Scene**: `Assets/Scenes/SampleScene.unity` (`enabled: 1`, GUID `55daccc09a3b69647bbab145b54a3ab3`).
- `SwarmCommandCenter.unity` is NOT in `EditorBuildSettings` (dev/regression scene only); `VResqOperationsBuilder.cs` embeds the Command Center UI into `SampleScene.unity`'s existing `VResqOperationsPanel` (`Command` tab).

## 3. Caller & Hardcoded-IP Audit (Unity & Web)
| Component / File | Callers in Runtime / Editor | Fixed-IP / Safety Audit Finding | P1 Action |
|---|---|---|---|
| `Assets/VResQ/Core/VResqAutoDiscovery.cs` | `HUDBuilderEditor`, `VResqAutoSetup`, `VResqClient`, `VResqOperationsPanel`, `UnifiedOperationV3Editor` | Hardcoded IPs already removed in `e248810`; `MergeEndpoint` currently merges silently on duplicate UID without conflict lockout | Wire into `VResqNodeRegistry`; reject silent duplicate-UID merge |
| `Assets/VResQ/Core/VResqClient.cs` | `SampleScene` HUD root, `VResqOperationsPanel`, `VResqConnectionManager` | Hardcoded IP already removed in `e248810`; tracks single `selectedNodeUid`, lacks explicit `view/control/coordinator` split & incoming `node_uid` source fencing | Wire `VResqNodeRegistry`, separate roles, fence mismatched UID / stale generation |
| `Assets/VResQ/Core/VResqFrameworkConfig.cs` | `VResqAutoSetup`, `VResqClient`, `VResqAutoDiscovery`, `VResqXRSetup` | Default hardcoded fleet nodes already removed in `e248810` (`Array.Empty<RobotNodeEndpoint>()`) | Preserve; treat saved endpoints strictly as discovery hints |
| `Assets/VResQ/Video/VResqCameraReceiver.cs` | `SampleScene` HUD root, `VResqConnectionManager` | Default `streamUrl` & `_preferredIp` cleared to `""` in `e248810` | Add generation / UID fencing hook via `VResqNodeRegistry` |
| `Assets/VResQ/SwarmCommandCenter/Networking/VResqConnectionManager.cs` | `UnifiedOperationV3Editor`, `SwarmCommandCenterEditor`, `SwarmCommandCenterUI` | Manages modes/backoff/leases; must synchronize with `VResqNodeRegistry` to avoid dual registries | Bind directly to `VResqNodeRegistry` |
| `Assets/VResQ/Core/VResqSwarmClient.cs` | **0 callers** in `Assets/` | Contains legacy hardcoded `candidateEndpoints` (`192.168.1.*`, `172.20.10.*`) | Document as unused legacy class (do not delete blindly) |
| `Assets/VResQ/Control/VResqBareBoardSimulator.cs` | **0 callers** in `Assets/` | Optional SIL tool (`enableSilSimulation = false` default, `boardEndpoint = http://172.20.10.4:8000`) | Leave untouched & disabled by default |
| `jetson/static/app.js` (all 3 node folders) | `jetson/static/index.html` | Contains `sendLoop` (`33ms`), `followLeaderLoop` (`120ms`), and `deadmanToggle` (`13` matches) — violates `tests/static_source_contract.test.js` | Deferred cleanly to **P3 (Web Control Parity)** — do not touch in P1 |

## 4. P1 Planned File Changes & Rollback Plan
- **New Files (P1)**:
  - `Assets/VResQ/Core/VResqNodeRegistry.cs` (Canonical UID-keyed registry, 6 explicit states, duplicate UID conflict lockout, source fencing, separated `view/control/coordinator` roles, explicit capabilities)
  - `Assets/Editor/VResqP1NodeRegistryTests.cs` (3-node fixture tests: DHCP IP change, duplicate UID conflict, old IP reassigned to another robot, late packet/frame fencing, disconnect/reconnect, role separation)
- **Modified Files (P1 — Surgical Integration Only)**:
  - `Assets/VResQ/Core/VResqAutoDiscovery.cs`
  - `Assets/VResQ/Core/VResqClient.cs`
  - `Assets/VResQ/SwarmCommandCenter/Networking/VResqConnectionManager.cs`
- **Rollback**:
  ```powershell
  cd D:\Desktop\VResQ-teleoperation
  git checkout main
  ```
  Zero backend Python files, zero Web files, zero ESP32 firmware files, and zero `.unity` scenes are modified during P1.
