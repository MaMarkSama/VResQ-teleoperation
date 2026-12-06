# V-ResQ Unity V2 — Zero-Configuration Discovery Protocol

## 1. Reuse of Existing Discovery Transport
`DynamicRobotDiscoveryService` wraps and reuses `VResqAutoDiscovery` without inventing an incompatible protocol:
- **mDNS / DNS-SD**: `_vresq._tcp.local` (UDP 5353).
- **V-ResQ UDP Beacon**: Port `8005` broadcast listener.
- **Manual Hostname / URL**: Direct resolution via `VResqConnectionManager.ConnectManualEndpoint` (e.g., `http://172.20.10.4:8000` or `http://vresq-node-zero.local:8000`).
- **Paired Records & Registered Remote Directory**: Persistent `node_uid` entries.

## 2. Canonical Identity & Edge-Case Handling
- **Primary Key**: Canonical `node_uid` (IP addresses are strictly mutable endpoints).
- **DHCP IP Changes**: Verified in `N2_DhcpIpChangePreservesIdentityAndTrust` (`192.168.1.138:8000` -> `172.20.10.4:8000` increments `ipChangeCount` while preserving `node_uid` and paired trust).
- **Duplicate ID / UID Protection**: Flags `duplicateRobotIdWarning` when two distinct UIDs advertise the same `robot_id`, and `duplicateUidConflict` when two endpoints rapidly claim the same `node_uid`.
- **Public Internet Scan Prevention**: `IsPrivateOrLocalIpv4` restricts local discovery strictly to RFC1918 (`10/8`, `172.16/12`, `192.168/16`), link-local (`169.254/16`), loopback (`127/8`), and CGNAT/WireGuard (`100.64/10`), blocking public IPs like `8.8.8.8`.
- **Zero Implicit Trust**: Discovery sets `NodeTrustState.UntrustedDiscovered`; explicit pairing (`PairDevice`) is mandatory before connection or credential transmission.
