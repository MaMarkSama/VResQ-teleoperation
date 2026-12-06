# V-ResQ Unified Operation V3 — Regression Report (Phase O19)

- **Timestamp (UTC)**: `2026-12-06T05:19:04Z`
- **Unity Version**: `6000.3.22f1` (`-batchmode -quit`, `return code 0`, `0` C# compiler errors)
- **Unity Branch**: `feat/unified-operation-v3` | **Web Branch**: `feat/web-unified-operation-v3`

## 1. Combined Automated Verification Summary (**ALL GREEN, 0 FAILURES**)
| Suite | Passed | Failed | Evidence Artifact |
|---|---:|---:|---|
| Original `VResqRegressionChecks.VerifyScene()` on unified `SampleScene.unity` | **PASS** | `0` | `Logs/unified_operation_v3.log` |
| Baseline Swarm Command Center (U0–U16) | `41` | `0` | `Logs/swarm_cc_regression_results.json` |
| Interactive UI, Live Mock API, Profiler & HSI (Tasks 1–9) | `22` | `0` | `Logs/swarm_cc_interactive_validation.json` |
| V2 Dynamic Networking, Remote Security, Multi-Fleet & Faults (N1–N20) | `25` | `0` | `Logs/swarm_cc_v2_network_results.json` |
| Production Acceptance (`A1–A9`) | `9` | `0` | `Logs/swarm_cc_acceptance_results.json` |
| **NEW Unified Operation V3 (`O1–O19` inside `SampleScene.unity`)** | **`12`** | **`0`** | `Logs/unified_operation_v3_results.json` |
| **Backend + Web RC (`pytest`, `D:\Desktop\vresq_node_zero`)** | **`127` (+2 subtests)** | **`0`** | Verified in `7.18s` |

## 2. Key Unified `SampleScene.unity` Metrics (`docs/PERFORMANCE_COMPARISON.csv`)
- **Singleton Hygiene**: `EventSystems=1`, `VResqClients=1`, `CameraReceivers=1`, `XROrigins=1`, `MissingScripts=0`, `U+2699 Missing Glyphs=0`.
- **Tab Switch Avg (`13` tabs)**: `0.113 ms` | **Layout Switch Avg (`6` layouts)**: `0.045 ms`.
- **Desktop Rendered Frame (`1440x900` URP)**: `PILOT_LAYOUT = 2.208 ms` | `COMMANDER_LAYOUT` (+ 10-node 3D Tactical Table) `= 1.622 ms` | Memory: `254 MB`.
- **Live Read-Only Poll inside `SampleScene.unity` to Node Zero (`172.20.10.4:8000`)**: `425.26 ms` (`cam=True`, `physAuto=False`, zero motion commands).
