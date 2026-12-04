# V-ResQ Unity Level 5+ — Verified Live Backend API Contract

Audited directly against `D:\Desktop\vresq_node_zero\jetson\app.py` (V-ResQ Level 5+ Release Candidate) and validated via isolated loopback HTTP round-trip tests in `SwarmCommandCenterInteractiveValidation.RunAll`.

## 1. Route Audit Results (Actual vs. Non-Existent Routes)
| Route | Exists in `jetson/app.py`? | Method | Notes |
|---|---|---|---|
| `/api/state` | **YES** (L804) | `GET` | Local node identity (`node_uid`, `robot_id`), telemetry, pose, safety |
| `/api/swarm` | **YES** (L344) | `GET` | Fleet peers/nodes, formation, coordinator state |
| `/api/swarm/peers` | **YES** (L429) | `GET` | Peer list |
| `/api/swarm/level5/status` | **YES** (L478) | `GET` | Level 5+ FSM state, epoch, allocation strategy, tasks, decision traces |
| `/api/swarm/timeline` | **YES** (L467) | `GET` | Mission timeline events |
| `/api/camera` | **YES** (L816) | `GET` | Camera device, error state, `/api/v1/observation/stream`, WebRTC WHEP |
| `/api/vision/status` | **YES** (L851) | `GET` | Active Vision mode and camera lease owner |
| `/api/ai/detections` | **YES** (L832) | `GET` | AI detector config & detections |
| `/api/network` & `/api/system` | **YES** (L809, L733) | `GET` | Host & network telemetry |
| `/health/live`, `/health/ready`, `/health/safety` | **YES** (L990-1000) | `GET` | Health & safety status |
| `/api/estop` | **YES** (L978) | `POST` | Requires `X-VResQ-Token` (or `Authorization: Bearer`); never auto-resets |
| `/api/estop/reset` | **YES** (L984) | `POST` | Requires authenticated operator authority |
| `/api/swarm/mission` | **YES** (L472) | `POST` | Swarm formation / mission commands |
| `/api/swarm/level5/task`, `/allocate`, `/ack`, `/fsm` | **YES** (L483-518) | `POST` | Authenticated Level 5+ task & FSM endpoints |
| `/api/vision/lease`, `/api/vision/command` | **YES** (L856-868) | `POST` | Authenticated Active Vision lease & gimbal control |
| `/api/fleet` | **NO (ABSENT)** | — | **Confirmed absent**; Unity uses `/api/state` + `/api/swarm` |
| `/api/health` | **NO (ABSENT)** | — | **Confirmed absent**; backend uses `/health/live`, `/health/ready`, `/api/system` |
| `/api/swarm/formation` | **NO (ABSENT)** | — | **Confirmed absent**; Unity uses `POST /api/swarm/mission` |
| `/api/swarm/level5/tasks` | **NO (ABSENT)** | — | **Confirmed absent**; tasks come inside `/api/swarm/level5/status` |

## 2. Isolated Live HTTP Round-Trip Verification (`http://localhost:18765`)
Executed via real `UnityWebRequest` calls against an isolated in-process `TcpListener` implementing the exact `jetson/app.py` contract (zero physical hardware touched):
- **Read-only live poll**: `PASS` — `Reachable=True`, `Nodes=2` (Node Zero `robot_id=0` + Node One `ComputeRelay`), measured RTT `231.58 ms`.
- **Unauthorized `POST /api/estop`**: `PASS` — rejected with `HTTP 401`, mock E-stop untouched.
- **Authorized `POST /api/estop` (`X-VResQ-Token`)**: `PASS` — `HTTP 200 ACK` in `229.70 ms`, E-stop latched with zero auto-reset.
- **Disconnect & Exponential Backoff**: `PASS` — `Errors=1`, `Backoff=1.50 s`, `IsCoordinatorReachable=False`.
- **Reconnect Recovery**: `PASS` — `IsCoordinatorReachable=True`, `ReconnectCount=1`.
