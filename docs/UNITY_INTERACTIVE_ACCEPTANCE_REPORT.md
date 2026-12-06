# V-ResQ Unity V2 — Interactive & End-to-End Acceptance Report

- **Timestamp (UTC)**: `2026-12-06T04:35:35Z`
- **Unity Version**: `6000.3.22f1` (branch `feat/unity-v2-dynamic-networking`)
- **Total Automated Unity Checks**: **`97 passed, 0 failed`** (`return code 0`, `0` C# compiler errors):
  - `41` Baseline Swarm Command Center (U0–U16) — `Logs/swarm_cc_regression_results.json`
  - `22` Interactive UI, Isolated Live Mock API, Profiler & HSI (Tasks 1–9) — `Logs/swarm_cc_interactive_validation.json`
  - `25` V2 Dynamic Networking, Remote Security, Multi-Fleet & Faults (N1–N20) — `Logs/swarm_cc_v2_network_results.json`
  - `9` Production Usability & End-to-End Acceptance (`A1–A9`) — `Logs/swarm_cc_acceptance_results.json`
- **Reproducible Windows x64 Desktop Build (Task 10)**:
  - **SUCCEEDED (`return code 0`)**: `Builds/Windows/VResQ-SwarmCommandCenter.exe` (`147,671,244` bytes / `140.8 MB` total build output) bundling both `SampleScene.unity` and `SwarmCommandCenter.unity`.

## 1. End-to-End Acceptance Highlights (`A1–A9`)
- **`A1–A2` Setup Wizard & Non-Secret Persistence**: 6-step `FirstRunSetupWizardController` walked end-to-end, saved `ConnectionProfile` & `recentFleetIds` to JSON and reloaded cleanly with **zero tokens/secrets on disk**.
- **`A3` Unified 4-Client Endpoint Synchronization**: `VResqConnectionManager.ConnectManualEndpoint("http://172.20.10.4:8000", ...)` updated `VResqSwarmApiClient`, `VResqClient`, `VResqCameraReceiver`, and `VResqLevel5Adapter` atomically and invalidated the prior active control lease.
- **`A4–A5` Swarm Management UI Refinement**: Verified search, node filters (`UntrustedDiscovered`, `TrustedPaired`, `MissionEligible`, `RelaysOnly`, `MaintenanceOrQuarantined`), and chassis dimension editing (`30x24 cm`) resetting `verifiedHardwareReady = false`.
- **`A6–A7` Live Read-Only Unity Poll to Node Zero (`172.20.10.4:8000`)**: Unity polled all 7 real endpoints on live Node Zero in **`278.72 ms`** (`uid=vresq-node-zero-primary`, `hw=LIVE-HW`, `cam=True`, `physAuto=False`), with **zero physical motion commands** sent.
- **`A8–A9` Scene Preservation & Switching**: `SampleScene.unity` verified `0` missing scripts (`VResqClient` & `RescueRobotVRHUD` intact); switch back to `SwarmCommandCenter.unity` verified `0` missing scripts and `1` `EventSystem`.

## 2. Separated Microbenchmark vs. Rendered Frame Performance (Task 9)
- **Microbenchmarks (`Stopwatch` / Non-Rendered)**: OS interface enum (`6` adapters) `19.07 ms`; 100-node `node_uid` discovery dedup `0.892 ms`; 100-node multi-fleet sync `0.416 ms`; warm Digital Twin + UI update (`100` nodes) `0.136 ms`.
- **Complete Desktop Rendered Frame (`1440x900` URP `Camera.Render()`)**: `10` nodes `0.974 ms`, `20` nodes `0.750 ms`, `50` nodes `1.411 ms`, `100` nodes `1.425 ms` (flat `236 MB` allocated memory; `2`-node cold shader warmup `99.606 ms`).
- **Live Network & Video Overhead**: Unity live 7-endpoint poll `278.72 ms`; Node Zero CSI stream sample `3.15 Mbps` (`65,536` bytes in `166.5 ms`).
- **PCVR / Meta Quest HMD**: `NOT EXECUTED / BLOCKED` (no physical HMD attached).
