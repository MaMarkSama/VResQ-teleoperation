using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;

namespace VResQ.Core
{
    /// <summary>
    /// Discovered Robot Node metadata from mDNS, UDP Beacon, or Subnet Sweep.
    /// </summary>
    [Serializable]
    public class DiscoveredRobot
    {
        public string nodeUid;
        public string nodeName;
        public int robotId;
        public string role;
        public string ipAddress;
        public int port;
        public string discoveryMethod; // "mdns", "udp_beacon", "subnet_sweep", "swarm_gossip"
        public float lastSeenTime;
    }

    /// <summary>
    /// Zero-Config Dynamic Robot Discovery for Unity VR & Cockpit.
    /// Automatically detects network changes (switching Wi-Fi / Hotspot / LAN),
    /// listens for robot mDNS & UDP beacons (port 8005/51235), and performs subnet sweeps.
    /// Completely eliminates hardcoded IPs!
    /// </summary>
    public class VResqAutoDiscovery : MonoBehaviour
    {
        public static VResqAutoDiscovery Instance { get; private set; }

        [Header("Discovery Settings")]
        [Tooltip("Listen for robot UDP broadcast beacons (Port 8005)")]
        public bool enableUdpBeaconListener = true;

        [Tooltip("Send mDNS queries for _vresq._tcp.local (Port 5353)")]
        public bool enableMdnsQuery = true;

        [Tooltip("Perform active subnet HTTP sweep if broadcast/multicast is filtered by router/hotspot")]
        public bool enableSubnetSweep = true;

        [Tooltip("Seconds between background network probes")]
        [Range(2f, 15f)]
        public float probeIntervalSeconds = 4.0f;

        [Header("Live Fleet Status (Read-Only)")]
        public string currentLocalIp = "Detecting...";
        public string currentSubnetPrefix = "";
        public int discoveredCount = 0;

        [Header("Events")]
        public UnityEvent<List<DiscoveredRobot>> OnFleetDiscovered = new UnityEvent<List<DiscoveredRobot>>();

        private readonly ConcurrentDictionary<string, DiscoveredRobot> _discoveredNodes = new ConcurrentDictionary<string, DiscoveredRobot>();
        private readonly List<DiscoveredRobot> _cachedList = new List<DiscoveredRobot>();
        private static readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private CancellationTokenSource _cts;
        private UdpClient _beaconClient;
        private Thread _beaconThread;
        private HttpClient _probeHttpClient;
        private volatile bool _networkChangedPending;

        private static float GetNowSeconds() => (float)_clock.Elapsed.TotalSeconds;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                bool thisIsHudRoot = GetComponent<RescueRobotVRHUD>() != null;
                bool existingIsHudRoot = Instance.GetComponent<RescueRobotVRHUD>() != null;
                if (thisIsHudRoot && !existingIsHudRoot)
                {
                    VResqAutoDiscovery stale = Instance;
                    Instance = this;
                    Destroy(stale);
                }
                else
                {
                    Destroy(this);
                    return;
                }
            }
            Instance = this;

            _probeHttpClient = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(750) };
        }

        private void OnEnable()
        {
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            try { NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged; }
            catch (PlatformNotSupportedException)
            {
                Debug.LogWarning("[VResQ Discovery] Network change events unavailable; periodic discovery remains active");
            }

            DetectLocalNetwork();

            if (enableUdpBeaconListener)
            {
                StartUdpBeaconListener();
            }

            Task.Run(() => BackgroundDiscoveryLoopAsync(token));
        }

        private void OnDisable()
        {
            try { NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged; }
            catch (PlatformNotSupportedException) { }
            var oldCts = _cts;
            _cts = null;
            if (oldCts != null)
            {
                try { oldCts.Cancel(); } catch { }
                try { oldCts.Dispose(); } catch { }
            }
            StopUdpBeaconListener();
        }

        private void OnDestroy()
        {
            try { _probeHttpClient?.Dispose(); } catch { }
            _probeHttpClient = null;
        }

        private struct RawDiscoveryItem
        {
            public bool isBeacon;
            public string json;
            public string ip;
            public int port;
        }

        private readonly ConcurrentQueue<RawDiscoveryItem> _rawDiscoveryQueue = new ConcurrentQueue<RawDiscoveryItem>();

        private void Update()
        {
            // Drain background discovery payloads on Unity Main Thread so JsonUtility is always thread-safe.
            while (_rawDiscoveryQueue.TryDequeue(out var item))
            {
                if (item.isBeacon)
                    ProcessBeaconJsonOnMainThread(item.json, item.ip);
                else
                    ProcessSystemPayloadOnMainThread(item.json, item.ip, item.port);
            }

            // Prune nodes not seen for > 18 seconds (thread-safe monotonic clock)
            float now = GetNowSeconds();
            bool changed = false;

            if (_networkChangedPending)
            {
                _networkChangedPending = false;
                Debug.Log("[VResQ-Discovery] Network address change detected! Re-scanning network...");
                DetectLocalNetwork();
                VResqNodeRegistry.Shared.MarkAllOffline("network_address_changed");
                _discoveredNodes.Clear();
                _cachedList.Clear();
                changed = true;
            }

            VResqNodeRegistry.Shared.EvaluateFreshness(VResqNodeRegistry.NowRealtime());

            foreach (var kvp in _discoveredNodes)
            {
                if (now - kvp.Value.lastSeenTime > 18.0f)
                {
                    _discoveredNodes.TryRemove(kvp.Key, out _);
                    changed = true;
                }
            }

            discoveredCount = _discoveredNodes.Count;

            if (changed || (_cachedList.Count != discoveredCount))
            {
                _cachedList.Clear();
                _cachedList.AddRange(_discoveredNodes.Values);
                _cachedList.Sort((a, b) => a.robotId.CompareTo(b.robotId));

                SyncDiscoveredToFrameworkConfig();
                OnFleetDiscovered?.Invoke(_cachedList);
            }
        }

        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            _networkChangedPending = true;
        }

        public void RequestRescan() { _networkChangedPending = true; }

        private static bool IsVirtualOrTunnelAdapter(NetworkInterface ni)
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) return true;
            string combined = ((ni.Name ?? "") + " " + (ni.Description ?? "")).ToLowerInvariant();
            string[] ignored =
            {
                "virtual", "vethernet", "wsl", "hyper-v", "vmware", "vbox",
                "virtualbox", "tailscale", "zerotier", "hamachi", "radmin",
                "vpn", "wireguard", "tunnel", "bluetooth", "npcap", "loopback"
            };
            for (int i = 0; i < ignored.Length; i++)
            {
                if (combined.Contains(ignored[i])) return true;
            }
            return false;
        }

        /// <summary>
        /// Reads local network adapter to find current IP & subnet (e.g. 172.20.10.x, 192.168.1.x)
        /// </summary>
        public void DetectLocalNetwork()
        {
            try
            {
                string bestIp = "";
                int bestScore = int.MinValue;
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    var ipProps = ni.GetIPProperties();
                    bool hasIpv4Gateway = false;
                    foreach (GatewayIPAddressInformation gw in ipProps.GatewayAddresses)
                    {
                        if (gw.Address != null &&
                            gw.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !IPAddress.Any.Equals(gw.Address) &&
                            !IPAddress.Loopback.Equals(gw.Address))
                        {
                            hasIpv4Gateway = true;
                            break;
                        }
                    }

                    bool isVirtual = IsVirtualOrTunnelAdapter(ni);
                    int adapterScore = (isVirtual ? -100 : 0) + (hasIpv4Gateway ? 50 : 0);
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                    {
                        adapterScore += 20;
                    }

                    foreach (UnicastIPAddressInformation addr in ipProps.UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string ipStr = addr.Address.ToString();
                            if (!ipStr.StartsWith("127.") && !ipStr.StartsWith("169.254."))
                            {
                                if (adapterScore > bestScore)
                                {
                                    bestScore = adapterScore;
                                    bestIp = ipStr;
                                }
                                break;
                            }
                        }
                    }
                }

                currentLocalIp = !string.IsNullOrEmpty(bestIp) ? bestIp : "127.0.0.1";
                if (currentLocalIp.Contains("."))
                {
                    var parts = currentLocalIp.Split('.');
                    currentSubnetPrefix = $"{parts[0]}.{parts[1]}.{parts[2]}";
                }
                else
                {
                    currentSubnetPrefix = "";
                }

                Debug.Log($"[VResQ-Discovery] Active LAN IP: {currentLocalIp} | Subnet: {currentSubnetPrefix}.x");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VResQ-Discovery] DetectLocalNetwork error: {ex.Message}");
            }
        }

        #region UDP Beacon Listener (Port 8005)
        private void StartUdpBeaconListener()
        {
            try
            {
                _beaconClient = new UdpClient();
                _beaconClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _beaconClient.Client.Bind(new IPEndPoint(IPAddress.Any, 8005));

                _beaconThread = new Thread(UdpBeaconListenLoop) { IsBackground = true, Name = "VResqUdpBeaconListener" };
                _beaconThread.Start();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VResQ-Discovery] UDP Beacon bind on 8005 error: {ex.Message}");
            }
        }

        private void StopUdpBeaconListener()
        {
            var client = _beaconClient;
            _beaconClient = null;
            if (client != null)
            {
                try { client.Close(); } catch { }
                try { client.Dispose(); } catch { }
            }
        }

        private void UdpBeaconListenLoop()
        {
            IPEndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);
            while (_cts != null && !_cts.IsCancellationRequested)
            {
                var client = _beaconClient;
                if (client == null) break;
                try
                {
                    byte[] data = client.Receive(ref remoteEp);
                    if (data != null && data.Length > 0 && data.Length <= 2048)
                    {
                        string json = Encoding.UTF8.GetString(data);
                        _rawDiscoveryQueue.Enqueue(new RawDiscoveryItem
                        {
                            isBeacon = true,
                            json = json,
                            ip = remoteEp.Address.ToString(),
                            port = 8000
                        });
                    }
                }
                catch (SocketException)
                {
                    if (_cts == null || _cts.IsCancellationRequested) break;
                }
                catch (Exception)
                {
                    if (_cts == null || _cts.IsCancellationRequested) break;
                }
            }
        }

        private void ProcessBeaconJsonOnMainThread(string json, string sourceIp)
        {
            if (string.IsNullOrEmpty(json) || !json.Contains("vresq")) return;
            try
            {
                // Beacon schema: {"vresq": true, "node_uid": "...", "node_name": "...", "robot_id": "1", "role": "...", "port": 8000}
                var beacon = JsonUtility.FromJson<UdpBeaconPayload>(json);
                if (beacon != null && beacon.vresq)
                {
                    int rId = 1;
                    int.TryParse(beacon.robot_id, out rId);
                    int portVal = (beacon.port >= 1 && beacon.port <= 65535) ? beacon.port : 8000;
                    RegisterNode(new DiscoveredRobot
                    {
                        nodeUid = !string.IsNullOrEmpty(beacon.node_uid) ? beacon.node_uid : $"uid-{sourceIp}",
                        nodeName = !string.IsNullOrEmpty(beacon.node_name) ? beacon.node_name : $"Node {rId}",
                        robotId = rId > 0 ? rId : 1,
                        role = !string.IsNullOrEmpty(beacon.role) ? beacon.role : "robot",
                        ipAddress = sourceIp,
                        port = portVal,
                        discoveryMethod = "udp_beacon",
                        lastSeenTime = GetNowSeconds()
                    });
                }
            }
            catch (Exception) { }
        }

        [Serializable]
        private class UdpBeaconPayload
        {
            public bool vresq;
            public string node_uid;
            public string node_name;
            public string robot_id;
            public string cluster_id;
            public string role;
            public int port;
        }
        #endregion

        #region Background Periodic Discovery Loop
        private async Task BackgroundDiscoveryLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    // 1. Send mDNS Query
                    if (enableMdnsQuery)
                    {
                        SendMdnsQuery();
                    }

                    // 2. Perform Subnet Sweep across candidate IPs if on a known subnet
                    if (enableSubnetSweep && !string.IsNullOrEmpty(currentSubnetPrefix))
                    {
                        await SweepSubnetCandidatesAsync(token);
                    }
                }
                catch (Exception) { }

                await Task.Delay((int)(probeIntervalSeconds * 1000f), token);
            }
        }

        private void SendMdnsQuery()
        {
            try
            {
                using (var udp = new UdpClient())
                {
                    udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    udp.EnableBroadcast = true;
                    // Standard DNS-SD PTR query packet for "_vresq._tcp.local"
                    byte[] query = BuildDnsSdQueryPacket("_vresq._tcp.local");
                    IPEndPoint mcastEp = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
                    udp.Send(query, query.Length, mcastEp);
                }
            }
            catch (Exception) { }
        }

        private static byte[] BuildDnsSdQueryPacket(string serviceType)
        {
            // Minimal binary DNS query packet for PTR question
            List<byte> bytes = new List<byte> { 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
            foreach (var part in serviceType.Split('.'))
            {
                if (string.IsNullOrEmpty(part)) continue;
                bytes.Add((byte)part.Length);
                bytes.AddRange(Encoding.ASCII.GetBytes(part));
            }
            bytes.Add(0x00);
            bytes.AddRange(new byte[] { 0x00, 0x0C, 0x00, 0x01 }); // QTYPE = PTR (12), QCLASS = IN (1)
            return bytes.ToArray();
        }

        private async Task SweepSubnetCandidatesAsync(CancellationToken token)
        {
            HashSet<string> candidateSet = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(currentSubnetPrefix))
            {
                for (int host = 1; host <= 20; host++)
                {
                    candidateSet.Add($"{currentSubnetPrefix}.{host}");
                }
                foreach (int extraHost in new[] { 50, 82, 100, 122, 138, 149 })
                {
                    candidateSet.Add($"{currentSubnetPrefix}.{extraHost}");
                }
            }

            candidateSet.Remove(currentLocalIp);

            List<Task> tasks = new List<Task>(candidateSet.Count);
            foreach (string ip in candidateSet)
            {
                tasks.Add(ProbeCandidateIpAsync(ip, 8000, token));
            }
            await Task.WhenAll(tasks);

            // If no robot answered priority candidates yet, run a bounded /24 fallback sweep in waves of 48.
            if (_discoveredNodes.IsEmpty && !string.IsNullOrEmpty(currentSubnetPrefix) && !token.IsCancellationRequested)
            {
                List<string> remaining = new List<string>(230);
                for (int host = 1; host <= 254; host++)
                {
                    string ip = $"{currentSubnetPrefix}.{host}";
                    if (ip != currentLocalIp && !candidateSet.Contains(ip))
                    {
                        remaining.Add(ip);
                    }
                }

                const int batchSize = 48;
                for (int i = 0; i < remaining.Count && !token.IsCancellationRequested; i += batchSize)
                {
                    int count = Math.Min(batchSize, remaining.Count - i);
                    List<Task> batch = new List<Task>(count);
                    for (int j = 0; j < count; j++)
                    {
                        batch.Add(ProbeCandidateIpAsync(remaining[i + j], 8000, token));
                    }
                    await Task.WhenAll(batch);
                    if (!_discoveredNodes.IsEmpty) break;
                }
            }
        }

        private async Task ProbeCandidateIpAsync(string ip, int port, CancellationToken token)
        {
            try
            {
                string url = $"http://{ip}:{port}/api/system";
                using (var res = await _probeHttpClient.GetAsync(url, token))
                {
                    if (res.IsSuccessStatusCode)
                    {
                        string body = await res.Content.ReadAsStringAsync();
                        _rawDiscoveryQueue.Enqueue(new RawDiscoveryItem
                        {
                            isBeacon = false,
                            json = body,
                            ip = ip,
                            port = port
                        });
                    }
                }
            }
            catch (Exception) { }
        }

        private void ProcessSystemPayloadOnMainThread(string json, string ip, int port)
        {
            if (string.IsNullOrEmpty(json) || !json.Contains("identity")) return;
            try
            {
                var sys = JsonUtility.FromJson<SystemInfoPayload>(json);
                if (sys != null && sys.identity != null)
                {
                    int rId = sys.identity.robot_id > 0 ? sys.identity.robot_id : 1;
                    RegisterNode(new DiscoveredRobot
                    {
                        nodeUid = !string.IsNullOrEmpty(sys.identity.node_uid) ? sys.identity.node_uid : $"uid-{ip}",
                        nodeName = !string.IsNullOrEmpty(sys.identity.node_name) ? sys.identity.node_name : $"Node {rId}",
                        robotId = rId,
                        role = !string.IsNullOrEmpty(sys.identity.role) ? sys.identity.role : "robot",
                        ipAddress = ip,
                        port = port,
                        discoveryMethod = "subnet_sweep",
                        lastSeenTime = GetNowSeconds()
                    });
                }
            }
            catch (Exception) { }
        }

        [Serializable]
        private class SystemIdentityPayload
        {
            public string node_name;
            public string node_uid;
            public int robot_id;
            public string role;
        }

        [Serializable]
        private class SystemInfoPayload
        {
            public string build_version;
            public string hw_mode;
            public SystemIdentityPayload identity;
        }
        #endregion

        private void RegisterNode(DiscoveredRobot node)
        {
            if (node == null || string.IsNullOrEmpty(node.ipAddress)) return;

            string key = !string.IsNullOrEmpty(node.nodeUid) ? node.nodeUid : node.ipAddress;
            node.lastSeenTime = GetNowSeconds();

            if (!string.IsNullOrWhiteSpace(node.nodeUid))
            {
                bool accepted = VResqNodeRegistry.Shared.ReportDiscovery(
                    node.nodeUid,
                    node.nodeName,
                    node.robotId,
                    0,
                    node.role,
                    node.ipAddress,
                    node.port > 0 ? node.port : 8000,
                    node.discoveryMethod,
                    VResqNodeRegistry.NowRealtime());

                if (!accepted)
                {
                    Debug.LogWarning($"[VResQ Discovery] Duplicate UID conflict on {node.nodeUid} from {node.ipAddress}:{node.port} — blocking silent endpoint merge.");
                    return;
                }
            }

            _discoveredNodes[key] = node;
        }

        /// <summary>
        /// Automatically populates VResqFrameworkConfig & switches VResqClient to the active leader
        /// without requiring any user input or hardcoded IP.
        /// </summary>
        private void SyncDiscoveredToFrameworkConfig()
        {
            var cfg = VResqFrameworkConfig.Instance;
            if (cfg == null || cfg.Profile == null) return;

            if (_cachedList.Count == 0) return;

            var endpoints = new List<RobotNodeEndpoint>(cfg.Profile.fleetNodes ?? Array.Empty<RobotNodeEndpoint>());
            foreach (var d in _cachedList)
            {
                if (string.IsNullOrWhiteSpace(d.ipAddress)) continue;
                MergeEndpoint(endpoints, d);
            }
            cfg.Profile.fleetNodes = endpoints.ToArray();
            cfg.NotifyConfigChanged();
        }

        public static void MergeEndpoint(List<RobotNodeEndpoint> endpoints, DiscoveredRobot found)
        {
            if (endpoints == null || found == null || string.IsNullOrWhiteSpace(found.ipAddress)) return;
            var regEntry = !string.IsNullOrWhiteSpace(found.nodeUid) ? VResqNodeRegistry.Shared.GetNode(found.nodeUid) : null;
            if (regEntry != null && regEntry.hasDuplicateUidConflict)
            {
                // Phase P1: Never silently overwrite an endpoint during an active duplicate-UID conflict.
                return;
            }
            var existing = endpoints.Find(n => n != null &&
                ((!string.IsNullOrEmpty(found.nodeUid) && n.nodeUid == found.nodeUid) ||
                 (string.IsNullOrEmpty(n.nodeUid) && n.ipAddress == found.ipAddress && n.port == found.port)));
            if (existing == null) { existing = new RobotNodeEndpoint(); endpoints.Add(existing); }
            existing.nodeUid = found.nodeUid;
            existing.displayName = found.nodeName;
            existing.roleLabel = found.role;
            existing.ipAddress = found.ipAddress;
            existing.port = found.port;
            existing.isOnline = true;
        }
    }
}
