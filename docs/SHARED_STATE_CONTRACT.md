# V-ResQ Unified Operation V3 — Shared State & Synchronization Contract (Phase O14)

## 1. Backend-Authoritative Synchronized State (Shared Between Unity & Web)
Both Unity (`VResqSwarmApiClient` -> `FleetStateStore`) and Web (`unified_operation_v3.js` -> `state`) synchronize solely through the authoritative V-ResQ backend APIs:
- `GET /api/state` -> canonical `node_uid`, `robot_id`, `cluster_id`, `hw_mode`, `esp32_online`, `camera_ready`, `safety.estop_latched`, `safety.physical_autonomy_enabled`, `telemetry`.
- `GET /api/swarm` -> observed peer list (`node_uid`, `role`, `ip`, `observation_status`), formation.
- `GET /api/swarm/level5/status` -> authoritative `mission_fsm_state`, `mission_epoch`, `allocation_algorithm`, task counts, grid coverage/overlap.
- `GET /api/swarm/timeline`, `GET /api/network`, `GET /api/camera`, `GET /api/vision/status`.
- Mutating endpoints require operator authentication (`X-VResQ-Token` / `Authorization: Bearer`) and explicit HTTP ACK; no optimistic UI state is treated as authoritative robot state.

## 2. Local Operator Preferences (Strictly Unsynchronized Across Clients)
- Active Layout (`PILOT_LAYOUT` .. `RESEARCH_LAYOUT`)
- Open Navigation Tab (`Live` .. `Replay & Bench`)
- Currently viewed camera / tactical map expansion toggle / search filter
- Local non-secret connection profiles (Unity `Application.persistentDataPath` only; Web uses zero `localStorage`/`sessionStorage`)
