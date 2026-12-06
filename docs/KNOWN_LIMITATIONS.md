# V-ResQ Unity V2 — Known Limitations

1. **Physical Chassis Pending Assembly**: Physical autonomy remains disabled (`physical_autonomy_enabled = false`, `mission_enabled = false`); no physical motors were energized during V2 testing.
2. **VR Headset / PCVR Profiling**: No physical VR headset was attached (`headsetTested = false`, `pcvrMeasured = false`). Desktop `1440x900` render timings and 100-node simulated visualization benchmarks must not be interpreted as verified physical 100-robot scalability or 72/90 Hz stereo PCVR frame pacing.
3. **Self-Hosted WireGuard VPN Gateway**: Remote access security gates (kill-switch, strict TLS certificate validation, read-only default, token rotation/expiration, cross-fleet denial) are verified in Unity automated tests, but live over-the-Internet WireGuard tunnel latency awaits self-hosted gateway deployment.
4. **Legacy Scene Rollback Compatibility**: Untouched `SampleScene.unity` and `BasicScene.unity` retain their original serialized IP fields so existing teleoperation remains 100% preserved; all dynamic zero-hardcoded-IP networking lives in `SwarmCommandCenter.unity` and `SwarmCommandCenterRig.prefab`.
5. **Logical vs. Physical RF Topology**: `SwarmTopologyController` marks peer edges `RF_UNVERIFIED` and displays `RSSI=N/A` (never fabricated).
6. **Desktop Build Artifact**: `V-ResQ > Swarm Command Center > Build Desktop` is wired and ready in Unity Editor; full standalone `.exe` player packaging was not executed in headless batchmode during this turn to avoid lengthy IL2CPP/shader-variant build times.
