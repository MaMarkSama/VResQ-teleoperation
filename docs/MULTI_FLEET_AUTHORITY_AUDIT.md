# V-ResQ Unity V2 — Multi-Fleet Backend Authority Audit (Task 5)

Audited directly against `D:\Desktop\vresq_node_zero` (`jetson/app.py`, `jetson/swarm_coordinator.py`, `jetson/identity.py`, `jetson/swarm_security.py`). **The stable backend RC was NOT modified.**

## 1. Honest Backend vs. Unity Enforcement Matrix
| Multi-Fleet Authority Requirement | Backend RC (`vresq_node_zero`) | Unity V2 (`VResQ-teleoperation`) | Authoritative Status |
|---|---|---|---|
| Persistent `cluster_id` & cryptographic observation allowlist | **ENFORCED** (`swarm_security.py`: `cluster_id_mismatch`, `discovery_not_allowlisted`, HMAC headers) | Consumed via `/api/state` & `/api/swarm` | **Backend Enforced** |
| Single-coordinator mission lease, epoch fencing & operator token auth | **ENFORCED** (`app.py`, `safety.py`, `Level5SwarmEngine`) | Mirrors state & requires `X-VResQ-Token` | **Backend Enforced** |
| Persistent string `fleet_id` multi-fleet registry | **NOT PRESENT** (only integer `cluster_id`) | Implemented in `MultiFleetRegistry` | **Client-Side Only** |
| Fleet-specific coordinators & fleet-specific task ownership | **SINGLE-CLUSTER ONLY** | Tracked per `FleetDescriptor` in Unity | **Client-Side Only** |
| Cross-fleet authorization enforcement | **NOT PRESENT** | `MultiFleetRegistry.CanMutateFleetMission` | **Client-Side Only** |
| Dynamic authenticated device registration & revocation API | **STATIC ALLOWLIST ONLY** | `DynamicRobotDiscoveryService.PairDevice` / `RevokeDevice` | **Client-Side Only** |
| Maintenance mode / quarantine task exclusion | **NOT PRESENT** | `MultiFleetRegistry.IsNodeEligibleForNavigationTask` | **Client-Side Only** |
| Capability-aware task admission | **PARTIAL** (`required_role` only in `Level5SwarmEngine`) | `SafetyAuthorityGuard` + `RobotProfileManager` | **Partial Backend + Client Gate** |

## 2. Proposed Additive Backend V2 Extension (Future Separate Branch)
To promote multi-fleet controls from client-side guards to authoritative server-side enforcement without breaking the stable v3.5/Level 5+ RC:
- Add versioned, operator-authenticated endpoints: `GET/POST /api/v2/fleets`, `POST /api/v2/fleets/{fleet_id}/devices/{node_uid}/revoke`, `POST /api/v2/fleets/{fleet_id}/devices/{node_uid}/maintenance`, and require `X-VResQ-Fleet-Id` scoping on `/api/swarm/level5/*` mutations.
- Until that backend branch is deployed and verified, **Unity does not claim backend multi-fleet enforcement** and labels Fleet Manager views explicitly as client-side registry controls.
