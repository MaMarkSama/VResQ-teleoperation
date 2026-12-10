# V-ResQ — 2× MG996R 360° Pan/Tilt + Raspberry Pi IR Night-Vision (3W) + Live 3-Node Test Guide

## 1. Critical Hardware Warnings (Read Before Power-On)

### A. 2× MG996R **360° Continuous Rotation** Servos (Pan + Tilt)
> **WARNING — DO NOT USE POSITIONAL ANGLE SLIDERS WITH MG996R 360°:**
> MG996R 360° has no internal angle potentiometer feedback. PWM controls **rotation speed and direction**, NOT target angle:
> - `1500 µs` (`90` in protocol) = **STOP** (adjust neutral trim if it creeps slowly)
> - `< 1500 µs` = spin CCW continuously
> - `> 1500 µs` = spin CW continuously
>
> Driving it with a latched angle (e.g., `35°` or `145°`) will spin endlessly and **rip the Raspberry Pi CSI camera ribbon cable**.
>
> **How V-ResQ protects your hardware (already implemented in Firmware + Backend + Web + Unity VR):**
> 1. **Hold-to-Jog Velocity Only**: Servos move only while you actively hold `PAN ◀/▶` or `TILT ▲/▼` and send `stop_gimbal: true` immediately on release/blur/pointer-exit.
> 2. **ESP32 Hard Auto-Stop Watchdog (`320 ms`)**: If network/USB drops or browser closes, ESP32 forces `1500 µs` and **detaches** PWM within `320 ms`.
> 3. **Speed Cap (`±180 µs`, i.e., `1320..1680 µs`)**: Limits angular speed so the operator can aim smoothly without whipping the ribbon.
> 4. **Software Cable-Wrap Travel Guard**: Accumulates pan/tilt jog duration (`±2.2 s` pan, `±1.4 s` tilt) and stops further rotation in the same direction (override with `PAN_360_SLIP_RING=1` if you install a slip ring).
> 5. **Legacy Drive Isolation**: When `VRESQ_PAN_TILT_360_ENABLED=1`, `CMD_DRIVE` packets CANNOT overwrite pan/tilt velocity — only explicit `CMD_GIMBAL_PT (0x03)` frames move the gimbal.
>
> **Practical Recommendation:** If you do not have mechanical end-stops/limit switches on Tilt, consider keeping MG996R **360°** for Pan (with slip ring or watch travel) and/or swapping Tilt to a positional **MG996R 180°** later for exact horizon stabilization.

### B. Power Budget (External 5V–6V UBEC Required!)
| Load | Peak / Continuous Current | Required Power Rail |
|---|---|---|
| 2× MG996R 360° Servos | **2.5 A stall each (up to 5.0 A peak)** | Dedicated **5V–6V ≥ 5A UBEC** + **`1000 µF 16V` electrolytic capacitor** across servo rail + **Common GND** with ESP32. **NEVER** power from ESP32 or Raspberry Pi 5V pin! |
| 3W IR Night-Vision LEDs (1–2× boards) | **~500–600 mA per 3W LED (up to 1.2 A total at 5V)** | Dedicated 5V buck/UBEC rail switched via **Logic-Level N-MOSFET (`IRLZ44N` / `AO3400` / `2N7002` + relay)** controlled by ESP32 `GPIO 2` (`PIN_IR_LED`) + **`10 kΩ` gate pull-down** so IR boots OFF. **Do not pull 6W across the Pi CSI cable** (causes brownouts/under-voltage)! |
| MQ-2 + MQ-135 Gas Heaters | **~160 mA each (~320 mA total at 5V)** | Stable 5V buck + **`10 kΩ` / `15 kΩ` voltage divider** on `AO` so ESP32 `GPIO 34`/`35` never sees > `3.3 V`. |

### C. Thermal Safety for 3W IR Illuminators on 3D-Printed Chassis
- A **3W IR LED** gets very hot (> `65–80 °C`) within 1–2 minutes of continuous operation.
- **PLA softens around `55–60 °C`!** Always attach the aluminum heatsink/star-PCB with **metal/nylon standoffs** and air gap away from PLA, or print the IR camera shroud in **PETG / ABS / ASA**.
- Keep IR 3W light **OFF** (`🌙 IR 3W: OFF`) during bright daylight/bench testing and toggle ON only in low-light/night environments.

---

## 2. ESP32 Pinout & Firmware Compile Flags

| Function | ESP32 GPIO | Notes |
|---|---|---|
| Pan MG996R 360° Signal | `GPIO 23` (`PIN_SERVO`) | PWM from ESP32, Power from 5V–6V ≥ 5A UBEC, Common GND |
| Tilt MG996R 360° Signal | `GPIO 13` (`PIN_TILT_SERVO`) | Safe non-strapping PWM GPIO, Common GND |
| 3W IR Illuminator MOSFET Gate | `GPIO 2` (`PIN_IR_LED`) | Active HIGH (`LOW` on boot), add `10 kΩ` pull-down to GND |
| MQ-2 Analog Out (divided ≤3.3V) | `GPIO 34` (`PIN_MQ2_ADC`) | ADC1_CH6 (Wi-Fi safe, input-only) |
| MQ-135 Analog Out (divided ≤3.3V) | `GPIO 35` (`PIN_MQ135_ADC`) | ADC1_CH7 (Wi-Fi safe, input-only) |

### Enabling on ESP32 (`vresq_esp32_firmware.ino`)
In Arduino IDE / PlatformIO, keep each node's **own motor driver** (`Node Zero = Cytron MDD10A`, `Node One = L298N 1 kHz`, `Node Two = L298N 20 kHz`) and enable only the hardware wired to that specific robot:
```cpp
#define VRESQ_PAN_TILT_360_ENABLED 1
#define VRESQ_IR_LIGHT_ENABLED     1
#define VRESQ_MQ2_ENABLED          1
#define VRESQ_MQ135_ENABLED        1
// Optional: if you installed a continuous slip ring on Pan, set:
// #define PAN_360_SLIP_RING       1
```
**Calibration tip for MG996R 360° creep:** If either servo creeps slowly when stopped, adjust `PAN_360_NEUTRAL_US` / `TILT_360_NEUTRAL_US` (`1485..1515`) by ±5 µs until stationary (ESP32 also detaches PWM on stop so there is zero buzz/drift when idle!).

---

## 3. Raspberry Pi (`pi@192.168.1.122`) IR Camera Setup

Previously, `camera_stream.py` probed Raspberry Pi's internal `/dev/video10..16` (`bcm2835-codec`/`bcm2835-isp`) nodes and failed with `"No working camera"`.
`jetson/camera_stream.py` now automatically:
1. Skips `/dev/video10..31` M2M codec nodes on Raspberry Pi.
2. Detects and streams directly from **`rpicam-vid`** (Bookworm+) or **`libcamera-vid`** (Bullseye) in low-latency MJPEG mode when a Raspberry Pi CSI IR / NoIR camera is attached!
3. Supports optional **IR Night-Vision CLAHE contrast enhancement** (`👁️ IR ENHANCE` button in Web & Unity VR, or env `VRESQ_IR_NIGHT_ENHANCE=1`).

On Raspberry Pi (`pi@192.168.1.122`), verify the CSI IR camera is detected:
```bash
rpicam-hello --list-cameras
# or on older Raspberry Pi OS:
libcamera-hello --list-cameras
```
Optional `.env` settings on the Pi node:
```bash
VRESQ_CAMERA_DEVICE=rpicam
VRESQ_GIMBAL_SERVO_TYPE=continuous_360
VRESQ_IR_NIGHT_ENHANCE=1
```

---

## 4. Live 3-Node Deployment & Verification (Preserving Per-Node Identities!)

**Important:** NEVER overwrite each node's `config/node_identity.json` or `.env`! Copy **only** the updated Python + static UI files inside `jetson/`.

Run these commands from PowerShell on your PC (enter each node's SSH password when prompted):

### 1) Deploy updated backend & Web UI to Node Zero (`sunday@192.168.1.144`)
```powershell
cd D:\Desktop\vresq_node_zero
scp jetson\app.py jetson\analytics.py jetson\active_vision.py jetson\camera_stream.py jetson\protocol.py jetson\serial_bridge.py sunday@192.168.1.144:~/vresq_node_zero/jetson/
scp jetson\static\index.html jetson\static\style.css jetson\static\app.js jetson\static\protocol.html jetson\static\protocol.js jetson\static\unified_operation_v3.js sunday@192.168.1.144:~/vresq_node_zero/jetson/static/
ssh sunday@192.168.1.144 "sudo systemctl restart vresq-node-zero 2>/dev/null || pkill -f 'uvicorn|app.py'"
```

### 2) Deploy updated backend & Pi IR Camera stream to Node One (`pi@192.168.1.122`)
```powershell
cd D:\Desktop\vresq_node_zero
scp jetson\app.py jetson\analytics.py jetson\active_vision.py jetson\camera_stream.py jetson\protocol.py pi@192.168.1.122:~/vresq_node_one/jetson/
scp jetson\static\index.html jetson\static\style.css jetson\static\app.js jetson\static\protocol.html jetson\static\protocol.js jetson\static\unified_operation_v3.js pi@192.168.1.122:~/vresq_node_one/jetson/static/
ssh pi@192.168.1.122 "rpicam-hello --list-cameras 2>/dev/null || libcamera-hello --list-cameras; sudo systemctl restart vresq-node-one 2>/dev/null || pkill -f 'uvicorn|app.py'"
```

### 3) Deploy updated backend & Web UI to Node Two (`sunnyonday@192.168.1.138`)
```powershell
cd D:\Desktop\vresq_node_zero
scp jetson\app.py jetson\analytics.py jetson\active_vision.py jetson\camera_stream.py jetson\protocol.py jetson\serial_bridge.py sunnyonday@192.168.1.138:~/vresq_node_two/jetson/
scp jetson\static\index.html jetson\static\style.css jetson\static\app.js jetson\static\protocol.html jetson\static\protocol.js jetson\static\unified_operation_v3.js sunnyonday@192.168.1.138:~/vresq_node_two/jetson/static/
ssh sunnyonday@192.168.1.138 "sudo systemctl restart vresq-node-two 2>/dev/null || pkill -f 'uvicorn|app.py'"
```

*(Note: verify the remote directory name on each node first if your service lives in a different folder, e.g. `~/vresq_node_zero`.)*

### 4) Safe Bench Test Checklist (After Deploy)
1. **Read-Only Telemetry Check**: Open `http://192.168.1.138:8000`, `http://192.168.1.122:8000`, `http://192.168.1.123:8000` -> confirm `Gas & Air Intelligence`, `GIMBAL 2× MG996R & IR 3W`, and Raspberry Pi IR camera stream appear cleanly.
2. **Dry-Run Gimbal Check (Camera Horn Detached First!)**: Hold `PAN ◀` for 0.3 s, release -> confirm MG996R rotates slowly and **immediately stops** when released. Repeat for `TILT ▲/▼`.
3. **3W IR Light Check**: Toggle `🌙 IR 3W: ON` for 5 seconds -> verify MOSFET switches 3W IR LED ON (visible as purple/white glow in Pi NoIR camera feed) and toggle OFF; confirm MOSFET & heatsink stay cool.
4. **Unity VR Check**: Launch Unity `SampleScene`, select any live node (or enter `192.168.1.138:8000` / `192.168.1.122:8000`), press **`[K]`** to open the **VR Web-Dashboard Control Deck**, and verify `PAN ◀/▶`, `TILT ▲/▼`, `GIMBAL STOP`, `IR 3W`, `IR ENHANCE`, and `GAS` readout!
