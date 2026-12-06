using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace VResQ.SwarmCommandCenter.Networking
{
    public enum InterfaceKind
    {
        Ethernet,
        WiFi,
        Vpn,
        Loopback,
        Other
    }

    [Serializable]
    public class NetworkInterfaceRecord
    {
        public string id = "";
        public string name = "";
        public string description = "";
        public InterfaceKind kind = InterfaceKind.Other;
        public bool isUp = false;
        public string ipv4Address = "";
        public string ipv4SubnetMask = "";
        public string ipv6Address = "";
        public string defaultGateway = "";
        public long speedMbps = 0;

        public bool IsUsableForLocalDiscovery =>
            isUp && kind != InterfaceKind.Loopback && !string.IsNullOrEmpty(ipv4Address);
    }

    /// <summary>
    /// Phase N1: Dynamic OS Network Interface Manager.
    /// Enumerates Ethernet, Wi-Fi, and VPN interfaces (IPv4/IPv6, subnet, gateway),
    /// supports automatic and manual interface selection, detects network changes to invalidate
    /// stale connections, and opens OS Wi-Fi settings without mutating OS settings automatically.
    /// </summary>
    public class NetworkInterfaceManager : MonoBehaviour
    {
        public static NetworkInterfaceManager Instance { get; private set; }

        [Header("Selection Mode")]
        public bool autoSelectInterface = true;
        [SerializeField] private string selectedInterfaceId = "";

        private readonly List<NetworkInterfaceRecord> _interfaces = new List<NetworkInterfaceRecord>();
        private volatile bool _pendingChangeNotification;
        private string _lastSignature = "";

        public IReadOnlyList<NetworkInterfaceRecord> Interfaces => _interfaces;
        public string SelectedInterfaceId => selectedInterfaceId;
        public NetworkInterfaceRecord SelectedInterface =>
            _interfaces.Find(i => i.id == selectedInterfaceId) ?? PickBestAutomaticInterface();

        public event Action<IReadOnlyList<NetworkInterfaceRecord>> OnInterfacesUpdated;
        public event Action<string> OnNetworkChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnEnable()
        {
            try { NetworkChange.NetworkAddressChanged += HandleOsNetworkChanged; }
            catch (PlatformNotSupportedException) { }
            RefreshInterfaces();
        }

        private void OnDisable()
        {
            try { NetworkChange.NetworkAddressChanged -= HandleOsNetworkChanged; }
            catch (PlatformNotSupportedException) { }
        }

        private void Update()
        {
            if (_pendingChangeNotification)
            {
                _pendingChangeNotification = false;
                RefreshInterfaces(forceNotify: true);
            }
        }

        private void HandleOsNetworkChanged(object sender, EventArgs e)
        {
            _pendingChangeNotification = true;
        }

        public int RefreshInterfaces(bool forceNotify = false)
        {
            _interfaces.Clear();
            var sigBuilder = new System.Text.StringBuilder();

            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties();
                    string ipv4 = "", mask = "", ipv6 = "", gw = "";

                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork && string.IsNullOrEmpty(ipv4))
                        {
                            ipv4 = ua.Address.ToString();
                            mask = ua.IPv4Mask != null ? ua.IPv4Mask.ToString() : "255.255.255.0";
                        }
                        else if (ua.Address.AddressFamily == AddressFamily.InterNetworkV6 && !ua.Address.IsIPv6LinkLocal && string.IsNullOrEmpty(ipv6))
                        {
                            ipv6 = ua.Address.ToString();
                        }
                    }

                    foreach (var g in props.GatewayAddresses)
                    {
                        if (g.Address != null && g.Address.AddressFamily == AddressFamily.InterNetwork && string.IsNullOrEmpty(gw))
                            gw = g.Address.ToString();
                    }

                    var rec = new NetworkInterfaceRecord
                    {
                        id = ni.Id,
                        name = ni.Name,
                        description = ni.Description,
                        kind = ClassifyInterface(ni),
                        isUp = ni.OperationalStatus == OperationalStatus.Up,
                        ipv4Address = ipv4,
                        ipv4SubnetMask = mask,
                        ipv6Address = ipv6,
                        defaultGateway = gw,
                        speedMbps = ni.Speed > 0 ? ni.Speed / 1_000_000L : 0L
                    };
                    _interfaces.Add(rec);
                    if (rec.isUp && !string.IsNullOrEmpty(rec.ipv4Address))
                        sigBuilder.Append(rec.id).Append('=').Append(rec.ipv4Address).Append(';');
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VResQ N1] Network enumeration error: " + ex.Message);
            }

            if (autoSelectInterface || string.IsNullOrEmpty(selectedInterfaceId) || !_interfaces.Exists(i => i.id == selectedInterfaceId))
            {
                var best = PickBestAutomaticInterface();
                selectedInterfaceId = best != null ? best.id : "";
            }

            string newSig = sigBuilder.ToString();
            bool changed = !string.Equals(newSig, _lastSignature, StringComparison.Ordinal);
            _lastSignature = newSig;

            OnInterfacesUpdated?.Invoke(_interfaces);
            if (changed || forceNotify)
                OnNetworkChanged?.Invoke(newSig);

            return _interfaces.Count;
        }

        public bool SelectInterfaceManual(string interfaceId)
        {
            var found = _interfaces.Find(i => i.id == interfaceId);
            if (found == null) return false;
            autoSelectInterface = false;
            selectedInterfaceId = found.id;
            OnNetworkChanged?.Invoke("manual:" + found.id + ":" + found.ipv4Address);
            return true;
        }

        public void EnableAutoSelect()
        {
            autoSelectInterface = true;
            var best = PickBestAutomaticInterface();
            selectedInterfaceId = best != null ? best.id : "";
            OnNetworkChanged?.Invoke("auto:" + selectedInterfaceId);
        }

        public bool HasVpnInterfaceUp()
        {
            return _interfaces.Exists(i => i.isUp && i.kind == InterfaceKind.Vpn && !string.IsNullOrEmpty(i.ipv4Address));
        }

        /// <summary>Opens OS network settings when the operator wants to switch Wi-Fi (never auto-modifies OS Wi-Fi).</summary>
        public void OpenOsNetworkSettings()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try { Process.Start(new ProcessStartInfo("ms-settings:network-wifi") { UseShellExecute = true }); }
            catch (Exception ex) { Debug.LogWarning("[VResQ N1] Cannot open Windows Wi-Fi settings: " + ex.Message); }
#else
            Debug.Log("[VResQ N1] Open your operating system Wi-Fi / Network settings to switch networks.");
#endif
        }

        public static InterfaceKind ClassifyInterface(NetworkInterface ni)
        {
            string desc = ((ni.Name ?? "") + " " + (ni.Description ?? "")).ToLowerInvariant();
            if (desc.Contains("wireguard") || desc.Contains("wintun") || desc.Contains("openvpn") ||
                desc.Contains("tailscale") || desc.Contains("zerotier") || desc.Contains("vpn") ||
                ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel ||
                ni.NetworkInterfaceType == NetworkInterfaceType.Ppp)
                return InterfaceKind.Vpn;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || desc.Contains("wi-fi") || desc.Contains("wireless"))
                return InterfaceKind.WiFi;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)
                return InterfaceKind.Ethernet;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                return InterfaceKind.Loopback;
            return InterfaceKind.Other;
        }

        private NetworkInterfaceRecord PickBestAutomaticInterface()
        {
            NetworkInterfaceRecord wifi = null, vpn = null, other = null;
            foreach (var rec in _interfaces)
            {
                if (!rec.IsUsableForLocalDiscovery) continue;
                if (rec.kind == InterfaceKind.Ethernet && !string.IsNullOrEmpty(rec.defaultGateway)) return rec;
                if (rec.kind == InterfaceKind.WiFi && wifi == null) wifi = rec;
                if (rec.kind == InterfaceKind.Vpn && vpn == null) vpn = rec;
                if (other == null) other = rec;
            }
            return wifi ?? vpn ?? other;
        }
    }
}
