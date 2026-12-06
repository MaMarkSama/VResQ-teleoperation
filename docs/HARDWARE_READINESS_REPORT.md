# V-ResQ Unified Operation V3.1 — Hardware & Mission Readiness Report (Task 5)

Evaluated live read-only against **Node Zero (`http://172.20.10.4:8000`, `uid=vresq-node-zero-primary`)** on `2026-12-06` via both Unity `HardwareEngineeringPanelController` (`V31_05`) and Web `evaluate14ReadinessChecks()` (`web_v31_layout_engineering.png`). **Zero motors were energized; ESP32 firmware was untouched.**

## 1. Live 14-Check Readiness Scorecard (Node Zero `172.20.10.4`)
| # | Readiness Check | Live Status | Actual Observed Evidence |
|---:|---|---|---|
| 1 | Backend Availability | **`PASS`** | Live HTTP 200 on all 7 endpoints (`278.72 ms` Unity / `10 ms` Web proxy) |
| 2 | ESP32 Connectivity | **`BLOCKED`** | `esp32_online = false` (ESP32 not connected on bench during test) |
| 3 | Firmware Compatibility | **`PASS`** | `protocol_version = 5` reported in identity |
| 4 | Stationary IMU Calibration | **`NOT EXECUTED`** | `CAP_IMU_BIAS_CALIBRATED` not active while ESP32 is offline |
| 5 | Dynamic IMU Validation | **`NOT EXECUTED`** | Pending supervised 45°/90°/180°/360° rotation test |
| 6 | Motor Bench Results | **`BLOCKED`** | Pending 3D-printed chassis assembly & supervised bench test |
| 7 | Chassis Geometry | **`PASS`** | `jetson/config/robot_geometry.json` present (`vresq_a02_3d_printed_v1`, `28x22 cm`) |
| 8 | Sensor Readiness | **`BLOCKED`** | ESP32 sensors (`MPU6050`, `BME280`, `Ultrasonic`, `OLED`) offline |
| 9 | Camera Readiness | **`PASS`** | Live `csi:nvarguscamerasrc` streaming **`19.98 FPS`** (`100` frames / `5.01 s`, `2,435.2 kbps`, reconnect `64.1 ms`) |
| 10 | Localization Validity | **`BLOCKED`** | `pose.verified = false` (`UNVERIFIED`) |
| 11 | Network Freshness | **`PASS`** | Fresh live HTTP snapshot + UDP 8005 beacon (`2.63 s`) |
| 12 | Control Authority | **`NOT EXECUTED`** | Strictly read-only observer mode (no drive lease acquired) |
| 13 | E-Stop Status | **`BLOCKED`** | `estop_latched = true` (manual authenticated reset required) |
| 14 | Physical Mission Eligibility | **`BLOCKED`** | `physical_autonomy_enabled = false` + incomplete physical commissioning |

## 2. Live CSI Camera Benchmark Summary (Task 6)
- **Endpoint**: `http://172.20.10.4:8000/api/v1/observation/stream`
- **Sustained 5s Window (`5.01 s`)**: `100` decoded JPEG frames (`19.98 FPS`), avg frame `10.8 KB`, total `1,488.0 KB`, sustained bandwidth **`2,435.2 kbps` (`2.44 Mbps`)**, first frame **`36.0 ms`**.
- **Reconnect Recovery**: Close & reopen -> first valid JPEG frame in **`64.1 ms`** (`ok=True`).
