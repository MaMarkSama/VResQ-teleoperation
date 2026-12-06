using System;
using System.Collections.Generic;
using UnityEngine;
using VResQ.SwarmCommandCenter.Networking;

namespace VResQ.SwarmCommandCenter.Fleet
{
    public enum OperatorAccessRole
    {
        Observer = 0,
        Operator = 1,
        Commander = 2,
        Admin = 3
    }

    [Serializable]
    public class RemoteGatewayConfig
    {
        public string gatewayId = "self-hosted-wg-01";
        public string dnsHostname = ""; // Configurable self-hosted DNS hostname (no mandatory cloud)
        public int tlsPort = 443;
        public bool requireWireGuardVpn = true;
        public bool enforceTlsCertificateValidation = true; // NEVER disabled
        public float sessionTtlMinutes = 30f;
    }

    /// <summary>
    /// Phase N4 & N17: Self-Hosted Remote Access Gateway & Ephemeral Credential Vault.
    /// - Supports WireGuard VPN + HTTPS/WSS with strict TLS certificate validation.
    /// - Remote access defaults to disabled; when enabled, defaults strictly to READ-ONLY.
    /// - Remote motion requires explicit operator approval + backend auth + local supervision.
    /// - Secrets are held in memory only (never stored in Git, scene assets, PlayerPrefs, or logs).
    /// </summary>
    public class RemoteAccessGatewayManager : MonoBehaviour
    {
        public static RemoteAccessGatewayManager Instance { get; private set; }

        [Header("Dependencies")]
        public NetworkInterfaceManager interfaceManager;
        public DynamicRobotDiscoveryService discoveryService;

        [Header("Remote Access Policy")]
        public bool remoteAccessEnabled = false;       // Global remote kill-switch (OFF by default)
        public bool remoteMotionApproved = false;      // Remote starts strictly read-only
        public bool localSupervisionConfirmed = false;
        public OperatorAccessRole currentRole = OperatorAccessRole.Observer;
        public RemoteGatewayConfig gatewayConfig = new RemoteGatewayConfig();

        // Ephemeral in-memory credential store (NEVER serialized, NEVER saved to PlayerPrefs)
        private readonly Dictionary<string, string> _ephemeralTokens = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTime> _sessionExpiryUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private readonly List<string> _auditLog = new List<string>();
        private const int MaxAuditEntries = 100;

        public IReadOnlyList<string> AuditLog => _auditLog;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        public void SetRemoteAccessEnabled(bool enabled)
        {
            remoteAccessEnabled = enabled;
            if (!enabled)
            {
                remoteMotionApproved = false;
                ClearAllSessionTokens("Remote access kill-switch disabled");
            }
            AppendAudit("Remote access " + (enabled ? "ENABLED (read-only default)" : "DISABLED"));
        }

        public bool StoreSessionToken(string fleetId, string token, float ttlMinutes = 30f)
        {
            if (string.IsNullOrWhiteSpace(fleetId) || string.IsNullOrWhiteSpace(token)) return false;
            _ephemeralTokens[fleetId] = token;
            _sessionExpiryUtc[fleetId] = DateTime.UtcNow.AddMinutes(Mathf.Clamp(ttlMinutes, 1f, 240f));
            AppendAudit("Stored ephemeral session credential for fleet=" + fleetId + " (TTL=" + ttlMinutes.ToString("F0") + "m, token=REDACTED)");
            return true;
        }

        public bool TryGetValidToken(string fleetId, out string token, out string reason)
        {
            token = "";
            if (!_ephemeralTokens.TryGetValue(fleetId, out var raw))
            {
                reason = "No active credential for fleet " + fleetId;
                return false;
            }
            if (_sessionExpiryUtc.TryGetValue(fleetId, out var exp) && DateTime.UtcNow > exp)
            {
                _ephemeralTokens.Remove(fleetId);
                _sessionExpiryUtc.Remove(fleetId);
                AppendAudit("Session expired for fleet=" + fleetId);
                reason = "Session token expired for fleet " + fleetId;
                return false;
            }
            token = raw;
            reason = "OK";
            return true;
        }

        public bool RotateSessionToken(string fleetId, string newToken)
        {
            if (string.IsNullOrWhiteSpace(fleetId) || string.IsNullOrWhiteSpace(newToken)) return false;
            _ephemeralTokens[fleetId] = newToken;
            _sessionExpiryUtc[fleetId] = DateTime.UtcNow.AddMinutes(gatewayConfig.sessionTtlMinutes);
            AppendAudit("Rotated session credential for fleet=" + fleetId + " (REDACTED)");
            return true;
        }

        public void ClearAllSessionTokens(string reason)
        {
            _ephemeralTokens.Clear();
            _sessionExpiryUtc.Clear();
            AppendAudit("Cleared all ephemeral tokens: " + reason);
        }

        public bool ValidateRemoteConnection(string fleetId, bool tlsCertificateValid, out string rejectReason)
        {
            if (!remoteAccessEnabled)
            {
                rejectReason = "Remote access is disabled by kill-switch.";
                return false;
            }
            if (!gatewayConfig.enforceTlsCertificateValidation || !tlsCertificateValid)
            {
                rejectReason = "TLS certificate validation failed (certificate bypass is forbidden).";
                AppendAudit("REJECTED remote connection to " + fleetId + ": invalid TLS certificate");
                return false;
            }
            if (gatewayConfig.requireWireGuardVpn && interfaceManager != null && !interfaceManager.HasVpnInterfaceUp())
            {
                rejectReason = "WireGuard/VPN interface is not active.";
                return false;
            }
            if (!TryGetValidToken(fleetId, out _, out rejectReason))
                return false;

            rejectReason = "";
            return true;
        }

        public bool ValidateRemoteMotionCommand(string fleetId, string targetNodeUid, out string rejectReason)
        {
            if (!remoteAccessEnabled)
            {
                rejectReason = "Remote access disabled.";
                return false;
            }
            if (!remoteMotionApproved || !localSupervisionConfirmed)
            {
                rejectReason = "Remote access is read-only unless explicit remote motion approval & local supervision are confirmed.";
                return false;
            }
            if (currentRole < OperatorAccessRole.Operator)
            {
                rejectReason = "Role " + currentRole + " is read-only.";
                return false;
            }
            if (discoveryService != null && !discoveryService.IsDeviceTrusted(targetNodeUid))
            {
                rejectReason = "Target node " + targetNodeUid + " is not paired/trusted or has been revoked.";
                return false;
            }
            if (!TryGetValidToken(fleetId, out _, out rejectReason))
                return false;

            rejectReason = "";
            return true;
        }

        public static string RedactSecrets(string rawText, IEnumerable<string> knownSecrets = null)
        {
            if (string.IsNullOrEmpty(rawText)) return "";
            string clean = rawText;
            if (knownSecrets != null)
            {
                foreach (var s in knownSecrets)
                {
                    if (!string.IsNullOrEmpty(s) && s.Length >= 4)
                        clean = clean.Replace(s, "[REDACTED]");
                }
            }
            return clean;
        }

        private void AppendAudit(string msg)
        {
            _auditLog.Add("[" + DateTime.UtcNow.ToString("o") + "] " + msg);
            while (_auditLog.Count > MaxAuditEntries) _auditLog.RemoveAt(0);
        }
    }
}
