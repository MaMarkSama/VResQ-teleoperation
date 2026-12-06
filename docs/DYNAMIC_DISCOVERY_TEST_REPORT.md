# V-ResQ Unity V2 — Dynamic Discovery & Live Network Acceptance Report

## 1. Live Mobile Hotspot Test Environment (`2026-12-06`)
- **Operator Host**: Windows 11 x64 (`Wi-Fi 172.20.10.7/28`, plus secondary `vEthernet WSL 172.29.96.1/20`).
- **Live Discovered Fleet (Zero Hardcoded IPs)**:
  1. **Node Zero** — `172.20.10.4:8000`, `node_uid = vresq-node-zero-primary`, `robot_id = 1`, `cluster_id = 0`, `hw_mode = LIVE-HW`, `camera_ready = true` (`csi:nvarguscamerasrc`, `3.15 Mbps` sample), `esp32_online = false`, `physical_autonomy_enabled = false`, `estop_latched = true`.
  2. **Node One** — `172.20.10.2:8000`, `node_uid = vresq-node-one-secondary`, `robot_id = 2`, `cluster_id = 0`, `hw_mode = LIVE-HW`, `camera_ready = false`, `esp32_online = false`.

## 2. Actual Discovery Convergence Findings
| Mechanism | Live Hotspot Result | Measured Time | Root-Cause / Diagnostic Note |
|---|---|---|---|
| **UDP 8005 Broadcast Beacon** | **PASS (2/2 nodes)** | `2630.0 ms` (Node Zero), `2637.8 ms` (Node One) | Works reliably even on iOS/mobile hotspots without mDNS |
| **HTTP `/28` Subnet Sweep** | **PASS (2/2 nodes)** | `476.0 ms` (Node One), `860.8 ms` (Node Zero) | Fast fallback when UDP broadcasts are filtered |
| **mDNS (`.local`)** | **FAILED on Hotspot** | `2733.5 ms` timeout | Live `/api/network` confirmed `mdns.advertising=false, error="no_lan_ipv4"` on hotspot interface |
| **Unity Direct LAN Read-Only Poll** | **PASS (`A6`)** | `278.72 ms` (all 7 endpoints) | Caught & fixed Windows `UnityWebRequest` corporate-proxy bug by adding private-LAN `HttpClient(UseProxy=false)` in `VResqSwarmApiClient` |

## 3. Production Bug Caught & Fixed During Live Acceptance
During initial Unity acceptance testing against `172.20.10.4:8000`, `UnityWebRequest` timed out at `12,003 ms` because Windows WinHTTP forwarded literal private IPv4 addresses through the host `HTTP_PROXY`. Adding a direct `HttpClient` (`UseProxy = false`) strictly for RFC1918/local IPv4 addresses (verified by `DynamicRobotDiscoveryService.IsPrivateOrLocalIpv4`) reduced Unity's live 7-endpoint poll of Node Zero from `12,003 ms` (FAIL) to **`278.72 ms` (PASS)**.
