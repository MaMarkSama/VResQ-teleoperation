# V-ResQ Unity Level 5+ — Unity Profiler & Frame Performance Benchmark

- **Unity Version**: `6000.3.22f1` (URP `17.3.0`, `1440x900` Desktop `Camera.Render()`)
- **Timestamp (UTC)**: `2026-12-04T11:27:23.3525678Z`
- **Source Artifact**: `Logs/swarm_cc_interactive_validation.json`
- **PCVR / HMD Stereo Measurement**: **`pcvrMeasured = false`** (No physical VR headset attached; Desktop render timings below must **not** be extrapolated as verified 72/90 Hz PCVR stereo frame times.)

## 1. Measured Scaling Table (2, 10, 20, 50, 100 Simulated Nodes)
Separates **Cold Initialization** (clearing pool + spawning primitives), **Warm Update** (twin sync + UI rebuild, 5-iteration mean), and **Complete Desktop Rendered Frame** (`SyncMarkersFromStore` + `RenderCurrentSection` + `Canvas.ForceUpdateCanvases` + `Camera.Render()`, 5-frame mean):

| Nodes | Cold Init (ms) | Warm Update (ms) | Desktop Rendered Frame (ms) | Est. Desktop FPS | GC Alloc / Frame (bytes) | Total Used Memory (MB) |
|---:|---:|---:|---:|---:|---:|---:|
| 2 | `0.311` | `0.040` | `99.606`* | `10.0`* | `166,297`* | `236` |
| 10 | `0.464` | `0.027` | `0.974` | `1026.4` | `5,734` | `236` |
| 20 | `0.822` | `0.038` | `0.750` | `1332.8` | `0` | `236` |
| 50 | `1.877` | `0.072` | `1.411` | `708.9` | `1,638` | `236` |
| 100 | `4.956` | `0.136` | `1.425` | `701.5` | `19,660` | `236` |

*\*Note: The `2`-node sample includes one-time URP shader/RenderTexture warmup on the very first rendered frame (`99.606 ms`, `166 KB` init alloc). Steady-state Desktop rendering for `10–100` nodes remains under `1.45 ms/frame` with flat `236 MB` allocated memory (zero growth across scales).*

## 2. Network & Video Overhead Boundaries
- **Network Update Overhead**: Isolated loopback `UnityWebRequest` round-trip measured `231.58 ms` (async non-blocking coroutine; does not stall main render thread).
- **Video Decoding Overhead**: `MultiRobotCameraWallController` enforces strictly **1 primary full-resolution stream** + low-rate secondary previews (`<= 2 Hz`), avoiding simultaneous full-res decode of all robot cameras. Live MJPEG/WebRTC GPU decode overhead remains unmeasured while physical cameras are offline.
- **Draw Calls / Render Thread**: `UnityStats.drawCalls` reported `0` in headless `-batchmode` `Camera.Render()` (Editor GameView stats counter only increments in interactive Play Mode); full GPU frame time and draw-call profiling in live Play Mode + PCVR headset remains pending hardware attachment.
