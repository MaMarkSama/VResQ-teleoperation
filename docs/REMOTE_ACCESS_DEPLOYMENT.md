# V-ResQ Unity V2 — Self-Hosted Remote Access Deployment Guide

## 1. Recommended Architecture (No Mandatory Cloud)
```text
[Unity V2 Operator Client]
        │  WireGuard VPN Tunnel (UDP 51820) + HTTPS/WSS (TLS 1.3)
        ▼
[Self-Hosted PC Server or Raspberry Pi VPN Gateway]
        │  Private Fleet LAN / WireGuard Subnet
        ▼
[V-ResQ Fleet Coordinator (Node Zero) + Nodes]
```
- **Never expose raw robot HTTP port `8000` directly to the public Internet.**
- **No custom cryptography**: Uses standard WireGuard VPN + standard OS TLS certificate validation (`enforceTlsCertificateValidation = true`, bypass forbidden).
- **CGNAT Environments**: Deploy an optional self-hosted WireGuard hub (VPS or home router with public IP) as the rendezvous peer.

## 2. Operational Safety Defaults (`RemoteAccessGatewayManager`)
- Global remote kill-switch (`remoteAccessEnabled`) defaults to **`false`**.
- When enabled, remote access defaults strictly to **read-only** (`remoteMotionApproved = false`, `currentRole = Observer`).
- Remote motion commands require **all** of: active WireGuard VPN interface, valid TLS certificate, non-expired ephemeral token, paired & non-revoked target `node_uid`, `Operator`+ role, explicit `remoteMotionApproved = true`, and `localSupervisionConfirmed = true`.
- Disabling the kill-switch immediately wipes all ephemeral in-memory tokens.
