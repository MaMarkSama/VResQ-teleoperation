# V-ResQ Unity V2 — Updated Operator Guide

## 1. Quick Start (Zero Hardcoded IPs)
1. Launch **`Builds/Windows/VResQ-SwarmCommandCenter.exe`** (or open `Assets/Scenes/SwarmCommandCenter.unity` in Unity `6000.3.22f1`).
2. Follow the **First-Run Setup Wizard** (`FirstRunSetupWizardController`):
   - **Step 1**: Choose Connection Mode (`AUTO_LOCAL`, `SELECTED_INTERFACE`, `MANUAL_ENDPOINT`, `REMOTE_VPN`, or `OFFLINE_SIMULATION`).
   - **Step 2**: Confirm OS network interface (`Wi-Fi`, `Ethernet`, or `VPN`) — never auto-modifies OS Wi-Fi; use the OS settings button to change Wi-Fi SSIDs.
   - **Step 3**: Discover robots via UDP 8005 beacon / HTTP scan and **explicitly pair** each authorized `node_uid`.
   - **Step 4**: Select or create a fleet (saved as non-secret `ConnectionProfile` + recent fleet list).
   - **Step 5**: Select chassis profile (`robot_geometry.json`, e.g., `vresq_a02_3d_printed_v1`).
   - **Step 6**: Confirm Readiness Review (`physical_autonomy_enabled = false`, `remoteMotionApproved = false`).

## 2. Operating on Mobile Hotspots vs. LAN Routers
- On mobile hotspots (e.g., `172.20.10.0/28`), mDNS `.local` hostnames may fail (`no_lan_ipv4`); V-ResQ automatically discovers Node Zero & Node One via **UDP 8005 beacons** (`~2.6s`) or **manual URL** (`http://172.20.10.4:8000`).
- `VResqConnectionManager` updates `VResqSwarmApiClient`, `VResqClient`, `VResqCameraReceiver`, and `VResqLevel5Adapter` atomically when an endpoint changes and invalidates any stale control lease.

## 3. Swarm Management, Safety & Rollback
- **Swarm Management UI**: Use Search + Node Filters (`All`, `DiscoveredUntrusted`, `TrustedPaired`, `MissionEligible`, `RelaysOnly`, `MaintenanceOrQuarantined`) to distinguish untrusted discovered nodes, paired nodes, relay nodes, and mission-eligible mobile robots.
- **Global E-Stop**: Persistent red button top-right is active in every mode and never auto-clears. Hardware E-stop switch remains mandatory.
- **Rollback**: Original teleoperation scene (`Assets/Scenes/SampleScene.unity`) and stable backend RC (`D:\Desktop\vresq_node_zero`) remain untouched.
