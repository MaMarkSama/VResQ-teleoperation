# V-ResQ Unified Operation V3.1 — Known Limitations

1. **Physical Chassis & Commissioning Pending**: `esp32_online = false`, `estop_latched = true`, `physical_autonomy_enabled = false`. Dynamic IMU rotation validation and supervised motor bench commissioning remain `NOT EXECUTED` / `BLOCKED` until the 3D-printed chassis is assembled.
2. **Physical VR Headset / PCVR Stereo Runtime**: `headsetTested = false`, `pcvrMeasured = false`. Desktop `1440x900` URP render times (`1.00–1.43 ms/frame`) must not be treated as verified 72/90 Hz stereo PCVR timings.
3. **Web Assets Staged — Not Auto-Deployed to Live Node Zero**: Live Node Zero (`172.20.10.4`) currently serves pre-V3 `index.html` (`18f399c6b6892381`) and returns `404` for `unified_operation_v3.js` because silent deployment is prohibited. Reviewed static deployment & rollback scripts are staged at `D:\Desktop\vresq_node_zero\deploy\web_v31_package\`.
4. **Multi-Fleet Backend Authority**: Backend RC enforces `cluster_id` and cryptographic allowlisting; server-side multi-fleet registry, revocation, and maintenance APIs remain a future backend V2 branch.
5. **WireGuard Internet VPN & Physical Ethernet**: No WireGuard adapter or Ethernet cable was active on the test workstation; live hotspot Wi-Fi (`172.20.10.0/28`) + WSL `vEthernet` were verified live.
6. **Legacy Right-Panel Serialized Placeholders**: Original `RescueRobotVRHUD` right-side panel retains legacy default Thai placeholder strings prior to live override; Unified Operation V3.1 panels strictly enforce `UNAVAILABLE` and clean ASCII glyphs.
