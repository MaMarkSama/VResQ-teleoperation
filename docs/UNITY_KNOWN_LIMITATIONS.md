# V-ResQ Unity Level 5+ — Known Limitations & Pre-Assembly Status

## 1. Hardware, Live Jetson Fleet & Camera Status
- **Physical Jetson Fleet Offline**: Live HTTP polling, authentication, `/api/estop` round trips, and disconnect/reconnect recovery were validated against an isolated loopback mock (`http://localhost:18765`) matching the audited `jetson/app.py` routes. Live tests against physical Node Zero (`192.168.1.138`), Node One (`192.168.1.122`), and Node Two (`192.168.1.123`) remain pending power-on.
- **Physical Chassis Under 3D Printing**: `physicalAutonomyEnabled` remains `false` by default. Real motor dead-zone and supervised physical E-stop verification require operator supervision after chassis assembly.
- **Physical Cameras Unavailable**: Live MJPEG/WebRTC GPU decode overhead could not be measured while physical cameras are offline; `MultiRobotCameraWallController` displays `CAMERA UNAVAILABLE` cleanly.

## 2. VR Headset & PCVR Profiling Status
- **No Physical HMD Attached**: `headsetTested = false` and `pcvrMeasured = false`. Desktop `1440x900` `Camera.Render()` frame times (`0.75–1.43 ms` steady-state for 10–100 nodes) must **not** be interpreted as verified 72/90 Hz PCVR stereo frame times.
- **Headless Draw-Call Counter**: `UnityStats.drawCalls` reports `0` during `-batchmode` `Camera.Render()`; full GPU/RenderThread/draw-call profiling inside interactive Unity Play Mode with Unity Profiler attached remains pending interactive Editor/PCVR session.

## 3. Data Integrity & Safety Boundaries
- **Logical vs. Physical RF Links**: `SwarmTopologyController` explicitly marks peer edges as `RF_UNVERIFIED` and displays `RSSI=N/A` because the backend does not report physical RF RSSI.
- **Explainable Decisions**: `ExplainableDecisionController` displays `"Decision trace unavailable from backend"` whenever backend outputs omit decision trace fields; no explanations are ever fabricated.
- **Non-Certified Environmental Sensors**: BME280, MQ-2, and MQ-135 readings are indicative only and never certified life-safety gas/O2 instruments.
- **Global E-Stop**: UI E-Stop never auto-resets and distinguishes HTTP 200 ACK from verified physical chassis stop; a hardware E-stop switch remains mandatory.
