# V-ResQ Unified Operation V3.1 — Final Runtime Acceptance Report

- **Timestamp (UTC)**: `2026-12-06T05:49:30Z`
- **Unity Branch**: `feat/unified-operation-v3` (`D:\Desktop\VResQ-teleoperation`, Unity `6000.3.22f1`)
- **Web Branch**: `feat/web-unified-operation-v3` (`D:\Desktop\vresq_node_zero`, backend Python RC & ESP32 firmware untouched)

## 1. Automated Regression & Acceptance Totals (**ALL GREEN, 0 FAILURES**)
- **Original Unity Teleoperation Regression (`VResqRegressionChecks.VerifyScene()` on unified `SampleScene.unity`)**: **PASS**
- **Unity `6000.3.22f1` Complete Suite**: **`116 passed, 0 failed`** (`41` baseline + `22` interactive + `25` V2 network + `9` V2 acceptance + `12` V3 unified + **`7` V3.1 checks**, `return code 0`, `0` C# compiler errors) — `Logs/v31_acceptance_results.json`.
- **Backend + Web RC (`pytest`, `D:\Desktop\vresq_node_zero`)**: **`127 passed, 2 subtests passed`** in `6.62s`.

## 2. Updated V3.1 Windows Standalone Executable & Web Deployment Package
- **Windows x64 Executable**: `Builds/Windows/VResQ-UnifiedOperationV3.exe` — **SUCCEEDED (`return code 0`, `147,748,748 bytes` / `140.9 MB`)**, starts directly in unified `SampleScene.unity`, live windowed launch verified (`STANDALONE_ALIVE=True`, `TITLE="vresq control"`).
- **Reviewed Web Assets-Only Deployment Package (Not Auto-Deployed)**: `D:\Desktop\vresq_node_zero\deploy\web_v31_package\` containing `index.html` (`SHA-256 4CD8C561...`), `unified_operation_v3.js` (`SHA-256 05B6E767...`), pre-V3 backup `index.html.pre_v3.bak` (`SHA-256 18F399C6...`), `SHA256_MANIFEST.txt`, `deploy_web_v31.ps1`, and `rollback_web_v31.ps1`.

## 3. Actual Measured Runtime Performance (`docs/RUNTIME_PERFORMANCE.csv`)
| Surface / Layout | Domain | Frame / Latency (ms) | FPS / Rate | GC Alloc / Frame | Memory (MB) |
|---|---|---:|---:|---:|---:|
| Unity V3.1 `PILOT_LAYOUT` | Desktop `1440x900` URP | `1.256` | `796.2 FPS` | `0 B` | `257` |
| Unity V3.1 `COMMANDER_LAYOUT` (+ 10-node 3D Table) | Desktop `1440x900` URP | `1.432` | `698.3 FPS` | `0 B` | `257` |
| Unity V3.1 `HYBRID_LAYOUT` | Desktop `1440x900` URP | `1.064` | `939.8 FPS` | `0 B` | `257` |
| Unity V3.1 `ENGINEERING_LAYOUT` (14 Checks) | Desktop `1440x900` URP | `1.377` | `726.2 FPS` | `0 B` | `257` |
| Unity V3.1 `MULTI_CAMERA_LAYOUT` | Desktop `1440x900` URP | `1.003` | `997.0 FPS` | `0 B` | `257` |
| Unity V3.1 `RESEARCH_LAYOUT` | Desktop `1440x900` URP | `1.243` | `804.5 FPS` | `0 B` | `257` |
| Live Node Zero CSI Camera (`172.20.10.4`) | Live Hotspot LAN (`5.01s`) | `36.0` (1st frame) / `64.1` (reconnect) | `19.98 FPS` (`2,435.2 kbps`) | — | — |
| Live Unity Read-Only Poll (7 endpoints) | Live Hotspot LAN | `278.72` | `3.59 Hz` | — | `254` |

## 4. Before & After Screenshots Captured (All 6 Operational Layouts)
- **Unity V3.1 After-Screenshots**: `Logs/screenshots/v31_layout_{pilot,commander,hybrid,engineering,multi_camera,research}.png`
- **Web V3.1 After-Screenshots (with live Node Zero CSI camera frame)**: `Logs/screenshots/web_v31_layout_{pilot,commander,hybrid,engineering,multicam,research}.png`

## 5. Unexecuted / Blocked Tests (Reported Separately)
- Physical Meta Quest / OpenXR headset runtime & 72/90 Hz stereo PCVR GPU frame pacing (`NO HMD ATTACHED`).
- Supervised dynamic IMU rotation test & physical motor bench test (`3D-PRINTED CHASSIS PENDING`).
- Live WireGuard VPN tunnel & physical Ethernet cable swap (`NO WIREGUARD / ETHERNET ON HOST`).
