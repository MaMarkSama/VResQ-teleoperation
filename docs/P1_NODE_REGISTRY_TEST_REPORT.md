# V-ResQ Phase P0 & P1 Completion Report — Canonical Node Registry & Source Fencing

**Date**: 2026-12-07
**Plan Reference**: `D:\Desktop\VResQ_Network_HUD_Web_Unity_Implementation_Plan.md` (Sections 1, 2, 3, 7, 8, 9)
**Unity Version**: `6000.3.22f1`
**Unity Workspace**: `D:\Desktop\VResQ-teleoperation`
**Base Commit**: `main` @ `e248810` (`UpdateVR20`)
**Feature Branch**: `feat/p0-p1-node-registry-fencing`
**Backend / ESP32 Workspaces**: `vresq_node_zero`, `vresq_node_one`, `vresq_node_two` — **UNMODIFIED** in P0/P1 (zero firmware changes, zero backend RC changes, zero real robot commands sent).

---

## 1. Summary of P0 & P1 Changes

### New Files
1. `docs/P0_BASELINE_AND_AUDIT_REPORT.md`
   - Full baseline audit across all 4 workspaces (`VResQ-teleoperation`, `vresq_node_zero`, `vresq_node_one`, `vresq_node_two`), verifying distinct `node_uid` / `robot_id` / `cluster_id` / `role`, distinct ESP32 firmware sizes, `EditorBuildSettings.asset` (`SampleScene.unity` only), legacy callers (`VResqSwarmClient`, `VResqBareBoardSimulator`, Web `jetson/static/app.js` legacy loops queued for P3), and rollback plan.
2. `Assets/VResQ/Core/VResqNodeRegistry.cs`
   - Canonical `node_uid`-keyed registry (`VResqNodeRegistry.Shared`) separating immutable identity from mutable endpoint (`scheme`, `host`, `port`, `discoverySource`, timestamps).
   - Explicit 6-state machine (`Discovered`, `Verifying`, `Connected`, `Stale`, `Offline`, `IdentityMismatch`).
   - Strict operational role separation: `ViewNodeUid`, `ControlNodeUid`, `CoordinatorUid`.
   - Monotonic `ActiveEndpointGeneration` source fencing (`VerifyReadOnlyIdentity`, `AcceptIncomingSource`, `FencedDropCount`).
   - Duplicate-UID conflict lockout (blocks silent endpoint overwrite, revokes `ControlNodeUid`, locks out `CanArmControl`, provides explicit `ResolveDuplicateUidConflict`).
   - Network switch helper `MarkAllOffline` (prevents false duplicate-UID conflicts during rapid Wi-Fi -> Hotspot subnet migration).
   - Explicit `VResqNodeCapabilities` populated only from reported backend state (never guessed from node name).
3. `Assets/Editor/VResqP1NodeRegistryTests.cs`
   - 23 P1 checks (`P1.1–P1.17` canonical registry 3-node fixture scenarios + `P1.18–P1.23` live Unity component integration checks) plus preservation call to `VResqRegressionChecks.VerifyScene()` (which runs `VResqXRInteractionChecks` and `UpdateVR20` `VResqOperationsChecks`).
   - Menu item: **`V-ResQ/Run P1 Node Registry & Fencing Tests`**.

### Modified Unity Files (`+297 / -9` lines)
| File | Key Changes |
|---|---|
| `Assets/VResQ/Core/VResqAutoDiscovery.cs` | Feeds discovered nodes into `VResqNodeRegistry.Shared.ReportDiscovery`; calls `MarkAllOffline` on `NetworkAddressChanged` and `EvaluateFreshness`; blocks silent overwrite in `RegisterNode` and `MergeEndpoint` when `hasDuplicateUidConflict` is active. |
| `Assets/VResQ/Core/VResqClient.cs` | Exposes `ViewNodeUid`, `ControlNodeUid`, `CoordinatorUid`, `ActiveEndpointGeneration`, `ActiveRegistryEntry`; wires `SwitchRobot`, `Disconnect`, `HandleDiscoveredFleet` (blocks auto-reconnect on conflict/mismatch), source-fenced `ProcessIncomingJsonWithSource` & `HandleCommandAckFromSource` (preserving exact reflection signatures for `VResqRegressionChecks`), `ProbeFleetNodesAsync` mismatch reporting, `PollSwarmPeersAsync` coordinator/peer sync, and local conflict/mismatch drive/action blocks. |
| `Assets/VResQ/Control/VResqTeleopController.cs` | Blocks `SetDriveArmed(true)` on `duplicate_uid_conflict` or `identity_mismatch`; binds `GetComponent<VResqClient>()` before falling back to `VResqClient.Instance`. |
| `Assets/VResQ/Video/VResqCameraReceiver.cs` | Captures `_streamRegistryGeneration` in `StartStream()` and fences stale-generation / wrong-endpoint / mismatched-UID frames in `PumpFrameUpdate()`. |
| `Assets/VResQ/SwarmCommandCenter/Networking/VResqConnectionManager.cs` | Syncs `HandleInterfaceChanged`, `ConnectManualEndpoint` (quarantines duplicate-UID conflicts), `HandleDisconnect`, and `InvalidateActiveControlLease` with `VResqNodeRegistry.Shared`. |

---

## 2. Verification Executed & Actual Results

### A. Unity 6000.3.22f1 Roslyn Full Assembly Compilation (Runtime + Editor)
Compiled against Unity's exact Bee `.rsp` files (`Library/Bee/artifacts/1900b0aE.dag/Assembly-CSharp.rsp` and `Assembly-CSharp-Editor.rsp`) into an isolated scratch output directory so the currently open interactive Unity Editor (`PID 37392`) was not interrupted.

- **Command**: `E:\unity\6000.3.22f1\Editor\Data\NetCoreRuntime\dotnet.exe E:\unity\6000.3.22f1\Editor\Data\DotNetSdkRoslyn\csc.dll @<scratch>\Assembly-CSharp.rsp` and `@<scratch>\Assembly-CSharp-Editor.rsp`
- **Results**:
  - `Assembly-CSharp.dll` (all runtime scripts + `VResqNodeRegistry.cs`): **PASS** (`RUNTIME_CSC_EXIT=0`, 0 errors, 0 warnings)
  - `Assembly-CSharp-Editor.dll` (all editor scripts + `VResqP1NodeRegistryTests.cs` + `VResqOperationsChecks.cs` + `VResqRegressionChecks.cs`): **PASS** (`EDITOR_CSC_EXIT=0`, 0 errors, 0 warnings)

### B. P1 Canonical Node Registry & Fencing Unit Suite (`P1.1–P1.17`)
Executed directly against production `Assets/VResQ/Core/VResqNodeRegistry.cs` via Unity's bundled `NetCoreRuntime/dotnet.exe`:

- **Result**: **17 / 17 PASSED, 0 FAILED**
  - `P1.1` Three canonical fleet nodes registered by `node_uid` (`count=3`) — **PASS**
  - `P1.2` Unverified node starts `Discovered` with capabilities unknown (never guessed from name) — **PASS**
  - `P1.3` `SelectViewNode` enters `Verifying` view-only without acquiring `control_node_uid` — **PASS**
  - `P1.4` ARM blocked before read-only identity verification (`identity_not_verified`) — **PASS**
  - `P1.5` `VerifyReadOnlyIdentity` transitions to `Connected` (view-only) with explicit capabilities — **PASS**
  - `P1.6` ARM blocked while view-only without backend control lease (`no_backend_control_lease`) — **PASS**
  - `P1.7` Backend control lease enables ARM only on verified active viewed node — **PASS**
  - `P1.8` Stale telemetry transitions node to `Stale`, revokes control lease, blocks ARM (`node_stale`) — **PASS**
  - `P1.9` Offline timeout transitions node to `Offline`, blocks ARM (`node_offline`) — **PASS**
  - `P1.10` DHCP IP change (`192.168.1.138 -> 172.20.10.4`) preserves single `node_uid`, bumps generation (`3->4`), revokes lease, requires re-verify — **PASS**
  - `P1.11` Late packet from pre-DHCP generation strictly fenced out (`stale_generation`, `drops=1`) — **PASS**
  - `P1.12` Re-verification on new DHCP IP restores `Connected` state and permits new control lease — **PASS**
  - `P1.13` Concurrent duplicate UID (`172.20.10.4` vs `172.20.10.99`) blocks silent merge, revokes control lease, locks out ARM (`duplicate_uid_conflict`) — **PASS**
  - `P1.14` Explicit `ResolveDuplicateUidConflict` transitions through `Verifying` back to `Connected` — **PASS**
  - `P1.15` Old IP reassigned to `vresq-node-two-scout` triggers `IdentityMismatch`, fences data, revokes lease, blocks ARM (`identity_mismatch`) — **PASS**
  - `P1.16` Switching `view_node_uid` revokes `control_node_uid` and preserves `coordinator_uid` — **PASS**
  - `P1.17` `MarkAllOffline` on network switch avoids false duplicate-UID conflict on rapid hotspot migration — **PASS**

---

## 3. Honest Open Verification Gaps (Not Yet Executed)

1. **Unity Editor In-Process Execution (`P1.18–P1.23` + `VResqRegressionChecks.VerifyScene()` + `VResqOperationsChecks`)**:
   - **Status**: Compiled cleanly (`EDITOR_CSC_EXIT=0`), **NOT YET EXECUTED inside Unity Editor** because an interactive Unity Editor instance (`PID 37392`, opened via Unity Hub) currently holds `Temp\UnityLockfile`.
   - **How to run immediately**:
     - Inside the open Unity Editor: let scripts refresh and click **`V-ResQ → Run P1 Node Registry & Fencing Tests`** (writes `Logs/p1_node_registry_results.json`), **OR**
     - Close Unity Editor so headless `-batchmode` can run:
       ```powershell
       E:\unity\6000.3.22f1\Editor\Unity.exe -batchmode -quit -projectPath "D:\Desktop\VResQ-teleoperation" -executeMethod VResqP1NodeRegistryTests.RunAll -logFile "D:\Desktop\VResQ-teleoperation\Logs\p1_node_registry.log"
       ```
2. **Physical Hardware / Network / XR Validation**:
   - Real Quest 3 XR Play Mode & APK verification: **NOT RUN**
   - Real multi-node live LAN / Hotspot DHCP switch with physical Node Zero / One / Two: **NOT RUN**
   - Physical motor / E-stop / lease bench verification: **NOT RUN** (remains disabled / deferred to P5 hardware sign-off)

---

## 4. Next Phases (Pending P1 Unity Editor Run & Operator Go-Ahead)

Per Plan Section 7 & Section 9, **P2 / P3 / P4 have NOT been started yet**:
- **P2 (Network UX)**: `Settings → Network` in Unity & Web (auto-discovery list, conflict/mismatch badges, manual `host:port` / `https://` endpoint, View vs Request Control actions, network change banner).
- **P3 (Web Control Parity)**: Separate Web status (`GET /api/state`, `/api/system`, `/api/swarm`) from drive commands; explicit Request/Release Control, E-stop, read-only fallback, and replace legacy `sendLoop`/`followLeaderLoop`/`deadmanToggle` in `jetson/static/app.js` on a clean backend feature branch (preserving each node's identity and firmware).
- **P4 (HUD & Command Polish)** & **P5 (Staged Rollout & Physical Commissioning Checklist)**.
