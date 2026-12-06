# V-ResQ Unity V2 — Security & Distributed Authority Model

## 1. Zero-Trust Discovery & Pairing
- Discovered nodes start in `NodeTrustState.UntrustedDiscovered`; `VResqConnectionManager` refuses to connect or transmit operator credentials until explicit pairing (`PairDevice`) succeeds.
- Revoked devices transition to `ConnectionState.QUARANTINED` and are blocked from all commands.

## 2. Ephemeral Credential Storage & Secret Redaction
- `VResqSwarmApiClient.operatorToken` is `[NonSerialized]` (never saved into `.unity` scenes or `.prefab` assets).
- `RemoteAccessGatewayManager` holds session tokens strictly in ephemeral memory with TTL expiration, rotation, and immediate wipe on remote kill-switch disable.
- `NetworkConfigAndDiagnostics.ExportRedactedDiagnosticsJson` scrubs known secrets and sets `"secretsIncluded": false`.

## 3. Distributed Safety & Partition Resilience
- **One Authoritative Coordinator per Mission**: Unity never runs a competing swarm engine and never auto-elects a second physical command authority during network partitions.
- **Control Lease Invalidation**: Endpoint changes, network interface changes, and disconnects immediately invalidate active control leases (`LeaseInvalidationCount` tracked).
- **Cross-Fleet Isolation**: `MultiFleetRegistry.CanMutateFleetMission` denies cross-fleet mutations unless explicitly authorized.
- **Defaults**: `mission_enabled = false`, `physical_autonomy_enabled = false`, `remoteAccessEnabled = false`, `remoteMotionApproved = false`. E-stop never auto-clears, and local ESP32 watchdogs remain independent of Unity, VPN gateway, and Internet.
