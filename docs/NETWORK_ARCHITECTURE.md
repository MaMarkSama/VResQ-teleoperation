# V-ResQ Unity V2 — Dynamic Network Architecture

## 1. Design Goals
- **Zero Hardcoded Robot IPs**: `VResqSwarmApiClient.coordinatorHost` defaults to `""` and is resolved at runtime via `VResqConnectionManager`, `DynamicRobotDiscoveryService`, or non-secret `NetworkConfigAndDiagnostics` profiles.
- **Offline-First**: Full LAN operation, simulation, and read-only mission replay work with zero Internet connectivity and zero mandatory cloud services.
- **Interface-Aware**: `NetworkInterfaceManager` enumerates all OS Ethernet, Wi-Fi, and VPN interfaces (IPv4/IPv6, subnet mask, gateway) via `NetworkInterface.GetAllNetworkInterfaces()`, supports automatic or manual selection, detects OS network transitions (`NetworkChange.NetworkAddressChanged`), and opens OS Wi-Fi settings on demand without mutating OS settings automatically.

## 2. Six Connection Modes & Ten Explicit States (`VResqConnectionManager`)
- **Modes**: `AUTO_LOCAL`, `SELECTED_INTERFACE`, `MANUAL_ENDPOINT`, `REMOTE_VPN`, `OFFLINE_SIMULATION`, `READ_ONLY_REPLAY`.
- **States**: `DISCONNECTED`, `DISCOVERING`, `PAIRING_REQUIRED`, `AUTHENTICATING`, `CONNECTED`, `DEGRADED`, `STALE`, `RECONNECTING`, `INCOMPATIBLE`, `QUARANTINED`.
- **Safety Coupling**: Switching endpoints, switching interfaces, or disconnecting immediately invalidates any active control lease (`InvalidateActiveControlLease`) and never reuses stale motor commands on reconnect.
