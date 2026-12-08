# V-ResQ — MQ-2 / MQ-135 Gas Sensor & VR Web-Dashboard Control Parity Plan

**Date**: 2026-12-08
**Unity Workspace**: `D:\Desktop\VResQ-teleoperation` (Branch: `feat/p0-p1-node-registry-fencing`)
**Node Workspaces**: `D:\Desktop\vresq_node_zero`, `D:\Desktop\vresq_node_one`, `D:\Desktop\vresq_node_two`

---

## 1. Live 3-Node Fleet Baseline (Read-Only Probe `2026-12-08 14:20 +07:00`)

All 3 hosts responded on LAN (`build_version = 3.5.0-swarm-unified`, `hw_mode = LIVE-HW`) and mutually discovered each other via `/api/swarm` **without** requiring hardcoded IPs in Unity:

| Node | SSH / Current LAN Endpoint | Canonical `node_uid` | `robot_id` | Role | Serial / ESP32 (Live Probe) | Firmware Protocol (Local Workspace) | Motor Driver (Preserve Per Node!) |
|---|---|---|---:|---|---|---|---|
| **Node Zero** | `sunday@192.168.1.138:8000` | `vresq-node-zero-primary` | 1 | `t2-dashboard` (Commander) | `serial=false`, `esp32=false` | `TELEM_V6 (0x82, 60B)` — **MQ2/MQ135 hooks READY (`=0`)** | Cytron MDD10A (`MOTOR_DRIVER_CYTRON=1`, `20 kHz`) |
| **Node One** | `pi@192.168.1.122:8000` | `vresq-node-one-secondary` | 2 | `t2-follower` (Mesh Relay) | `serial=false`, `esp32=false` | Legacy `TELEM (0x81)` | L298N (`1 kHz`, `CH_LEFT=4`, `CH_RIGHT=5`) |
| **Node Two** | `sunnyonday@192.168.1.123:8000` | `vresq-node-two-scout` | 3 | `t2-scout` (Forward Scout) | `serial=true`, `esp32=false` | Legacy `TELEM (0x81)` | L298N (`20 kHz`, `CH_LEFT=0`, `CH_RIGHT=1`) |

> **Hard Safety Rule**: Never cross-copy ESP32 `.ino` files blindly between Node Zero / One / Two because motor drivers and LEDC configs differ (`Cytron MDD10A` vs `L298N 1 kHz` vs `L298N 20 kHz`), and never hardcode the `192.168.1.x` IPs above into Unity source code (note Node Two already moved `.149 -> .123` via DHCP).

---

## 2. MQ-2 & MQ-135 Sensor Integration Plan

### 2.1 Sensor Roles in V-ResQ USAR Operations
- **MQ-2 (Combustible Gas & Smoke)**: Detects relative anomalies of LPG, methane, propane, hydrogen, and smoke plumes.
- **MQ-135 (Air Quality / Toxic VOCs)**: Detects relative anomalies of NH3 (ammonia), NOx, benzene, smoke, alcohol, and CO2-equivalent air degradation.
- **Scientific & Safety Honesty Rule (Mandatory)**:
  - Metal-oxide (`SnO2`) sensors are **uncalibrated qualitative anomaly indicators**, **NOT** certified life-safety ppm meters or oxygen (`O2`) monitors.
  - Backend (`jetson/analytics.py`) and Unity HUD MUST keep `certified_gas_measurement = false`, report explicit `NOT_INSTALLED` / `WARMING_UP` / `CALIBRATING` / `NOMINAL` / `ELEVATED_ANOMALY` / `HIGH_ANOMALY` states + `raw_adc` + `ratio_to_baseline` + `z_score`, and NEVER fabricate `0 ppm` when absent.

### 2.2 Electrical Wiring & ESP32 Pinout (CRITICAL — Avoid Frying ESP32 ADC!)
1. **Heater Power Rail (5V Dedicated)**:
   - MQ-2 draws ~160 mA @ 5V (~800 mW); MQ-135 draws ~160 mA @ 5V (~800 mW) → **~320 mA continuous** (~450 mA cold-start surge).
   - **DO NOT** power from ESP32's `3V3` pin or weak USB rail. Power both `VCC` pins from a dedicated regulated **5V >= 1A UBEC / Buck Converter** sharing a **common `GND`** with ESP32.
2. **Mandatory 5V → 3.3V Voltage Divider on Analog Outputs (`AO`)**:
   - MQ `AO` can reach **4.5–5.0 V** in heavy gas/smoke; ESP32 ADC inputs are **3.3 V MAX (NOT 5V-tolerant)**.
   - Place a resistor divider on **both** `MQ2_AO` and `MQ135_AO`:
     - **Recommended**: `R1 = 10 kΩ` (`AO → GPIO`), `R2 = 15 kΩ` (`GPIO → GND`) → `V_gpio = 0.60 × V_ao` (**3.00 V max** at `5.0 V`, stays in ESP32 ADC1's linear zone with `ADC_11db` attenuation).
     - **Alternative**: `R1 = 10 kΩ`, `R2 = 20 kΩ` → `V_gpio = 0.667 × V_ao` (**3.33 V max** at `5.0 V`).
     - Add a **`0.1 µF` ceramic capacitor** from each ADC GPIO to `GND` to suppress PWM motor noise.
3. **ESP32 ADC1 Pins (Safe with Wi-Fi / BLE)**:
   - `PIN_MQ2_ADC = GPIO 34` (`ADC1_CH6`, input-only) — **already defined in Node Zero firmware**.
   - `PIN_MQ135_ADC = GPIO 35` (`ADC1_CH7`, input-only) — **already defined in Node Zero firmware**.
   - `PIN_BATT_ADC = GPIO 36` (`ADC1_CH0`, input-only) — reserved for battery divider.
   - **GPIO Conflict Warning (Wheel Encoders)**: Node Zero firmware already guards `#if VRESQ_ENCODERS && (VRESQ_MQ2_ENABLED || VRESQ_MQ135_ENABLED || VRESQ_BATT_ADC_ENABLED) #error`.
     - **Option A (No Encoders on Gas Node)**: Wire MQ-2/MQ-135 directly to `GPIO 34 / 35` (fastest, zero extra IC). Ideal for **Node Two (Forward Scout)** and **Node Zero** until encoders are installed.
     - **Option B (Coexist with Wheel Encoders)**: Add an **ADS1115 (16-bit 4-ch I2C ADC, addr `0x48`)** on the existing I2C bus (`SDA=21, SCL=22`, shared with BME280 `0x76`/MPU6050 `0x68`/OLED `0x3C`) powered at 5V or 3.3V (with divider). Gives cleaner 16-bit readings AND frees `GPIO 34/35/36/39` completely for encoders!

### 2.3 Firmware, Backend, Web & Unity Rollout Stages

| Stage | Target | Status / Exact Work |
|---|---|---|
| **G1. Node Zero ESP32** | `vresq_node_zero/esp32/...ino` | Already has `TELEM_V6 (0x82, 60B)`, `CAP_MQ2=0x0004`, `CAP_MQ135=0x0008`, `PIN_MQ2_ADC=34`, `PIN_MQ135_ADC=35`. When hardware is wired: add `analogReadResolution(12)` + `analogSetPinAttenuation(PIN_MQ2_ADC, ADC_11db)` + 8-sample trimmed mean, then flip `VRESQ_MQ2_ENABLED=1` / `VRESQ_MQ135_ENABLED=1`. |
| **G2. Node Two (Scout) & Node One** | `vresq_node_two` & `vresq_node_one` ESP32 | Port **only** the `TELEM_V6 (0x82)` + `CAP_MQ2`/`CAP_MQ135` telemetry block onto each node's existing `.ino` while strictly preserving each node's `L298N` driver and `PWM_FREQ` (`20 kHz` on Two, `1 kHz` on One). Prioritize **Node Two (Forward Scout)** as first gas-scout unit. |
| **G3. Jetson/Pi Backend** | `jetson/protocol.py`, `jetson/analytics.py`, `jetson/app.py` | **Already implemented** in `protocol.py` (`CAP_MQ2`/`CAP_MQ135` -> `gas_raw`) and `analytics.py` (`GasSensorFilterAndCalibrator` median+EMA, `ratio_to_baseline`, `z_score`, `EnvironmentalMap`). Recommended enhancement when wiring hardware: make `warmup_s` configurable via `VRESQ_GAS_WARMUP_S` (default `60s` when `hw_mode=LIVE-HW`, `0s` in tests) and add `POST /api/gas/recalibrate` to reset clean-air `R0` on operator request. |
| **G4. Web Dashboard** | `jetson/static/index.html`, `app.js` | Add MQ-2 & MQ-135 sensor cards + anomaly badge + `Recalibrate Baseline` button during Phase P3 Web parity. |
| **G5. Unity VR HUD & Reports** | `VResQ-teleoperation` | **IMPLEMENTED IN THIS PASS**: Full deserialization of `telemetry.capabilities`, `telemetry.gas_raw`, `analytics.gas_sensors`, `analytics.environmental_map`; explicit `VResqNodeCapabilities.hasMq2`/`hasMq135`; live Right-Wing HUD + `Telemetry` & `Protocol` report readouts with explicit `NOT INSTALLED` / `WARMING UP` / `CALIBRATING` / `NOMINAL` / `ELEVATED` / `HIGH ANOMALY` states and haptic/toast warning on anomaly. |

### 2.4 Physical Calibration & Commissioning Procedure (After Wiring)
1. **Bench voltage verification (power ON, ESP32 disconnected from AO)**: Confirm `AO` at divider output is `<= 3.30 V` even when exposed to brief lighter-gas puff (no flame) / isopropyl alcohol vapor.
2. **Burn-in**: Run MQ-2 & MQ-135 heaters continuously for **24 hours** (new modules) before relying on baseline repeatability.
3. **Session Warmup**: Allow **60–180 seconds** after power-on in clean air before capturing baseline (`CALIBRATING -> NOMINAL`).
4. **Controlled Qualitative Response Test**: Expose briefly to harmless isopropyl-alcohol swab (MQ-135) or unlit butane puff outdoors/ventilated (MQ-2) and verify `raw_adc` rises smoothly, `ratio_to_baseline >= 1.35` triggers `ELEVATED_ANOMALY`, `>= 1.80` triggers `HIGH_ANOMALY` on both Web and Unity VR HUD, and recovers back to `NOMINAL` in clean air.

---

## 3. VR Control Parity (Matching Web Dashboard Safely) & P2 Network UX

### Control Parity Matrix (Web Dashboard vs. Unity VR After This Upgrade)

| Web Dashboard Control | Backend Route / WS Message | Unity VR Status After Upgrade | Safety Interlock |
|---|---|---|---|
| **Manual Drive (D-Pad W/A/S/D/STOP)** | WS `control` (`linear`, `angular`, `servo`, `speed`, `estop`, `buzzer`) | **UPGRADED**: Physical Joystick / Quest Thumbstick / WASD / Hand-Grip **PLUS** ray-clickable hold-to-drive D-Pad (`VResqHoldButton` -> `VResqTeleopController.SetVirtualDrive`) that **auto-zeroes** on pointer-up, pointer-exit, focus loss, or disable. | Requires `DriveArmed` + Backend Lease + fresh telemetry + no UID conflict/mismatch. |
| **Request / Release Control Lease** | WS `lease` / `renew` / `release` | **UPGRADED (P2)**: Connects **Read-Only View** by default (`ControlLeaseRequested=false`). Explicit `RequestControlLease()` / `ReleaseControlLease()` wired in `VResqClient`, `VResqControlPanel`, and `VResqSpecialCommandsPanel`. | Lease auto-revoked on node switch, disconnect, UID conflict, or `IdentityMismatch`. |
| **E-STOP & E-STOP Reset** | WS `estop` / `estop_reset`, `POST /api/swarm/mission` | Wired in Live HUD, Controls tab, Special Ops drawer, and Quest `B` button. | E-STOP always bypasses local drive interlocks. |
| **Speed Presets (ECO/NORM/TURBO) + Slider** | `speed` field in WS `control` | Wired in `Controls` tab (`ECO 45% / NORM 75% / TURBO 100%` + Slider) and Special Ops drawer. | Clamped `[0.20 .. 1.00]`. |
| **Servo Pan Slider + Presets (`35°/90°/145°`)** | WS `control` `servo` / `action: center` | Wired in `Controls` tab + Special Ops drawer + Quest right-stick. | Clamped `[20 .. 160]` deg. |
| **OLED Page (`0..3`), FX (`0..3`), Auto Show** | WS `oled` (`page`, `fx`, `auto`) / `POST /api/oled/{page}` | **UPGRADED**: `VResqClient.SendOledCommand(page, fx, auto)` + `Controls` tab OLED Page/FX/Auto buttons. | Requires authenticated WS or HTTP token; non-motion safe. |
| **Beacon / Horn Pulse** | WS `control` `buzzer:true -> false` | Wired in `Controls` tab, Special Ops drawer, and Quest mappable button. | Bounded pulse duration `[0.12 .. 1.50s]`, cancelled on disconnect/switch. |
| **AI Config (`ON/OFF`, mode, threshold) + Forensic Snapshot** | `POST /api/ai/config`, `POST /api/ai/snapshot` | **UPGRADED**: `SendAiConfigCommand(enabled, mode, confidence)` + `SendAiSnapshotCommand()` (`SNAP EVIDENCE`). | Read/compute-only; safe without ARM. |
| **Special Actions (`Center`, `Scan`, `Beacon`, `Radar Sweep`, `Wiggle`, `Turn L/R`, `Approach`, `Back Out`, `Patrol`, `RTH`, `Clear Path`, `Cancel`, `Safe Stop`)** | WS `action` / `stop` | **UPGRADED**: Full action coverage in `VResqClient`, `VResqControlPanel`, and `VResqSpecialCommandsPanel`. | Motion actions (`approach`, `backout`, `patrol`, `return_home`, `turn_left`, `turn_right`, `wiggle`, `clear_path`) **strictly require** `DriveArmed` + `motion_authorized` + no conflict/mismatch. |
| **Motor Pulse Diagnostic (`L / R / BOTH`)** | `POST /api/motor_test/{pattern}?pwm=...&seconds=...` | **FIXED**: Corrected broken URL `/api/motor_test` -> `/api/motor_test/{pattern}` with query params + strict `DriveArmed` & conflict/mismatch guard! | Bounded PWM `[60..220]`, duration `[0.15..1.0s]`, blocked if disarmed or conflicted. |
| **P2 Network UX (`Nodes` / `Swarm` tab)** | `VResqNodeRegistry.Shared`, `VResqAutoDiscovery`, manual `host:port` | **UPGRADED**: Merges canonical `VResqNodeRegistry.Shared` nodes with 6-state & conflict/mismatch badges, adds manual `host:port` / `http(s)://` connect without hardcoding IPs, and fixes private LAN `HttpClient(UseProxy=false)` so Windows proxy never blocks `192.168.1.x`! | View-only on connect; blocks silent overwrite on duplicate UID. |
