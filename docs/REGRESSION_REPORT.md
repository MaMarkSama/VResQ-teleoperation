# V-ResQ Unity V2 — Full Regression & Benchmark Report

- **Timestamp (UTC)**: `2026-12-06T03:56:26.7284409Z`
- **Unity Version**: `6000.3.22f1` (`-batchmode -quit`, `return code 0`, `0` C# compiler errors)
- **Backend RC (`D:\Desktop\vresq_node_zero`)**: **`127 passed, 2 subtests passed`** in `6.87s`

## 1. Automated Test Totals (**88 Unity Checks + 127 Backend Tests = 215 PASS, 0 FAIL**)
| Suite | Passed | Failed | Machine-Readable Artifact |
|---|---:|---:|---|
| Baseline Swarm Command Center (U0–U16) | `41` | `0` | `Logs/swarm_cc_regression_results.json` |
| Interactive UI, Live Mock API, Profiler & HSI (Tasks 1–9) | `22` | `0` | `Logs/swarm_cc_interactive_validation.json` |
| V2 Dynamic Networking, Security, Multi-Fleet & Faults (N1–N20) | `25` | `0` | `Logs/swarm_cc_v2_network_results.json` |
| Live Read-Only LAN Contract Check (Node Zero `172.20.10.4:8000`) | `6/6` HTTP 200 | `0` | `docs/BACKEND_API_CONTRACT.md` |
| Backend Level 5+ RC (`pytest`) | `127` (+2 subtests) | `0` | `D:\Desktop\vresq_node_zero` |

## 2. Measured Network & Multi-Fleet Benchmarks (`docs/NETWORK_BENCHMARK.csv`)
| Metric | Domain | Node Count | Measured (ms) |
|---|---|---:|---:|
| OS Interface Enumeration (`6` interfaces) | `DESKTOP_HEADLESS` | 0 | `19.070` |
| Discovery Upsert & Deduplication (`node_uid`) | `SIMULATED` | 100 | `0.892` |
| Disconnect Lease Invalidation + Jitter Backoff | `SIMULATED` | 1 | `0.163` |
| Multi-Fleet Membership Sync | `SIMULATED` | 100 | `0.416` |

## 3. Unavailable / Not Executed Tests (Reported Honestly)
- **Physical VR Headset (OpenXR / Meta Quest) Runtime & PCVR Stereo GPU Profiling**: `NOT EXECUTED / BLOCKED` (no physical HMD attached).
- **Physical Autonomous Motion & Physical Motor Bench E-Stop**: `NOT EXECUTED / BLOCKED` (3D-printed chassis assembly pending; `physical_autonomy_enabled = false`).
- **Live Internet WireGuard VPN Gateway End-to-End Tunnel**: `NOT EXECUTED / BLOCKED` (no live WireGuard server deployed yet; TLS/kill-switch/token/RBAC policies verified in automated security checks).
