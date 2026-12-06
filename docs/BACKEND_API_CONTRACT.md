# V-ResQ Unity V2 — Verified Backend API Contract

Audited against `D:\Desktop\vresq_node_zero\jetson\app.py` AND live read-only verified against **Node Zero (`http://172.20.10.4:8000`)** on 2026-12-06.

## 1. Live Read-Only LAN Verification (Node Zero `172.20.10.4:8000`)
| Endpoint | Method | Live HTTP Status | Measured RTT | Payload Bytes | Notes |
|---|---|---|---:|---:|---|
| `/api/state` | `GET` | **HTTP 200** | `89.3 ms` | `3,374` | `node_uid=vresq-node-zero-primary`, `hw_mode=LIVE-HW`, `build=3.5.0-swarm-unified` |
| `/api/swarm` | `GET` | **HTTP 200** | `46.0 ms` | `15,118` | Fleet peers/nodes & formation |
| `/api/swarm/level5/status` | `GET` | **HTTP 200** | `26.9 ms` | `450` | Level 5+ FSM, epoch, tasks |
| `/api/network` | `GET` | **HTTP 200** | `13.1 ms` | `423` | Node network & mDNS status |
| `/api/camera` | `GET` | **HTTP 200** | `36.5 ms` | `216` | Camera readiness & observation stream URL |
| `/api/vision/status` | `GET` | **HTTP 200** | `19.9 ms` | `221` | Active Vision mode & lease owner |

## 2. Authenticated Mutation Endpoints (Audited in `jetson/app.py`, Tested Against Isolated Loopback Mock)
- `POST /api/estop` (`X-VResQ-Token` or `Authorization: Bearer`) — Verified `HTTP 401` on invalid token, `HTTP 200 ACK` on valid token, zero auto-reset.
- `POST /api/estop/reset`, `POST /api/swarm/mission`, `POST /api/swarm/level5/task`, `POST /api/swarm/level5/allocate`, `POST /api/swarm/level5/ack`, `POST /api/swarm/level5/fsm`, `POST /api/vision/lease`, `POST /api/vision/command`.
- **Confirmed Absent (Never Called by Unity V2)**: `/api/fleet`, `/api/health`, `/api/swarm/formation`, `/api/swarm/level5/tasks`.
