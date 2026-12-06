# V-ResQ Unity V2 — Secure Remote Internet & WireGuard VPN Validation (Task 6)

## 1. Host & Network Readiness Check
- **WireGuard CLI / Interface (`wg` / WinTUN)**: **NOT INSTALLED / NO ACTIVE VPN INTERFACE** on the test workstation (`Get-Command wg` returned none; active host adapters are `Wi-Fi 172.20.10.7/28` and `vEthernet WSL 172.29.96.1/20`).
- **Live Internet WireGuard Tunnel Status**: **`BLOCKED / NOT EXECUTED`** (no operator-approved WireGuard server or tunnel deployed yet).
- **Public Port Exposure**: Confirmed raw robot port `8000` is **never** exposed to the public Internet and no unrestricted TCP/HTTP forwarding exists.

## 2. Verified Security Policy Controls (Automated Unity V2 Tests — All PASS)
| Security Control | Test Check | Status |
|---|---|---|
| Remote Access Kill-Switch defaults OFF | `N4_RemoteKillSwitchDefaultOff` | **PASS** |
| TLS Certificate Validation Enforced (bypass forbidden) | `N17_InvalidTlsCertificateRejected` | **PASS** |
| Remote Access strictly Read-Only by default (no remote motion) | `N17_RemoteMotionBlockedByDefaultReadOnly` | **PASS** |
| Kill-Switch wipes all ephemeral session tokens | `N17_KillSwitchClearsTokens` | **PASS** |
| Revoked device quarantined & blocked | `N3_RevokedDeviceQuarantined` | **PASS** |
| Cross-fleet mutation denied without explicit auth | `N8_CrossFleetMutationDenied` | **PASS** |
| Unauthorized `POST /api/estop` rejected (`HTTP 401`) | `T7_EStopRejectsUnauthorizedToken` | **PASS** |
| Zero secrets in saved config, PlayerPrefs, or diagnostics JSON | `A2_SetupWizardFullFlowAndNonSecretSave`, `N15_MigrationDnsAndRedactedDiagnostics` | **PASS** |
