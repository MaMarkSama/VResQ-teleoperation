# V-ResQ Unity V2 — Multi-Fleet Management & Operator Guide

## 1. Connecting Without Code Changes
1. Open `Assets/Scenes/SwarmCommandCenter.unity` in Unity `6000.3.22f1`.
2. Open **Connection Manager** (or `V-ResQ > Swarm Command Center > Discover Local Fleet`) to inspect detected OS interfaces (`Ethernet`, `Wi-Fi`, `VPN`).
3. For a DHCP-reassigned robot (e.g., Node Zero at `172.20.10.4:8000` on mobile hotspot), either let `DynamicRobotDiscoveryService` update its endpoint automatically by `node_uid`, or enter `http://172.20.10.4:8000` in **Manual Endpoint** — no C# edits or Unity rebuilds needed.
4. Pair newly discovered devices explicitly before connecting.

## 2. Managing Multiple Fleets & Maintenance
- Register local or remote VPN fleets in **Fleet Manager** (`MultiFleetRegistry`).
- Assign mobile robots to groups (`AssignNodeToGroup`), place robots in **Maintenance** or **Quarantine** to exclude them from task allocation, and verify `RELAY` nodes (such as Node One) are never assigned navigation tasks.
- Switching active fleets never triggers physical robot motion; cross-fleet mission mutations are denied by default.

## 3. Editor Menu Tools (`V-ResQ > Swarm Command Center`)
- `Setup Network and Fleet Manager` / `Setup`
- `Validate Network Configuration` / `Validate Scene`
- `Discover Local Fleet`
- `Validate API Contracts`
- `Validate Safety Authority`
- `Run Network Regression` / `Run Swarm Regression` / `Run Regression Checks`
- `Build Desktop`
