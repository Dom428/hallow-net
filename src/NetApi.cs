// Hallow Net - the network layer. Everything here works WITHOUT admin and only reads:
//   adapters     NetworkInterface (names, kinds, gateways, DNS, link speed) + GetIfTable2 (64-bit byte counters, every second)
//   public-facing GetBestInterface(<public target>) - a routing-table lookup, no packet is sent
//   connections  GetExtendedTcpTable / GetExtendedUdpTable (owner PID; TCP has the remote address, UDP only the local port)
//   TCP bytes    GetPerTcpConnectionEStats, read-only - only gives numbers if something with admin already switched collection on
//                (Hallow Net never calls SetPerTcpConnectionEStats)
//   Wi-Fi        WlanQueryInterface (signal, PHY, rates, channel, RSSI) + WlanGetNetworkBssList (the channel's frequency -> band).
//                Windows 11 hides Wi-Fi details from desktop apps when location access is off; then we say so.
// INet is what the app and the tests use; FakeNet (Fake.cs) is the made-up one for test mode and --snap.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace HallowNet
{
    public static class Kinds { public const string Ethernet = "ethernet", WiFi = "wifi", Vpn = "vpn", Cellular = "cellular", Other = "other"; }

    public class AdapterInfo
    {
        public string Id;                 // the interface GUID ("{...}")
        public int Index;                 // IPv4 interface index (0 = none)
        public string Name, Description, Kind = Kinds.Other;
        public bool Up, HallowVpn;
        public string Shown { get { return HallowVpn ? "Hallow VPN" : Name; } }   // 1.1.1: Hallow VPN's adapters by Hallow's name on screen
        public long SpeedBps;
        public ulong InOctets, OutOctets;
        public bool HasCounters;
        public List<IPAddress> Gateways = new List<IPAddress>(), Dns = new List<IPAddress>(), Addresses = new List<IPAddress>();
        public IPAddress Gateway4 { get { return Gateways.FirstOrDefault(g => g.AddressFamily == AddressFamily.InterNetwork && !g.Equals(IPAddress.Any)); } }
        public IPAddress Address4 { get { return Addresses.FirstOrDefault(g => g.AddressFamily == AddressFamily.InterNetwork); } }
        public string KindWord { get { return Kind == Kinds.WiFi ? "Wi-Fi" : Kind == Kinds.Ethernet ? "Ethernet" : Kind == Kinds.Vpn ? (HallowVpn ? "Hallow VPN" : "VPN") : Kind == Kinds.Cellular ? "Mobile" : "Network"; } }
    }

    public class WifiInfo
    {
        public bool Connected;
        public string Ssid;               // only filled when the user ticked "show network name"
        public int SignalPct = -1, Rssi, Channel, FrequencyMHz;
        public string Band, Phy;
        public double RxMbps, TxMbps;
        public string Hidden;             // why Windows didn't give details (location access off), null = fine
        internal byte[] Bssid;            // only to find the connected access point in the BSS list - never shown or saved
    }

    public class TcpConn
    {
        public int Pid, LocalPort, RemotePort, State;
        public IPAddress Local, Remote;
        public bool Established { get { return State == 5; } }
        public static string StateName(int s)
        {
            switch (s) { case 1: return "closed"; case 2: return "listening"; case 3: return "connecting"; case 4: return "connecting"; case 5: return "connected"; case 6: case 7: case 8: case 9: case 10: case 11: return "closing"; default: return "other"; }
        }
    }
    public class UdpEp { public int Pid, LocalPort; public IPAddress Local; }

    public interface INet
    {
        List<AdapterInfo> Adapters();
        int PublicIndex(IPAddress target);                                 // -1 = no route
        List<TcpConn> Tcp();
        List<UdpEp> Udp();
        WifiInfo Wifi(AdapterInfo a, bool includeName);
        bool TcpBytes(TcpConn c, out ulong inBytes, out ulong outBytes);   // false = not available (collection is off - the usual case)
        string ProcessName(int pid, out string path);
        List<HostRoute> HostRoutes();                                      // 1.6: the routing table's single-address routes (read only)
        IPAddress VpnPeer();                                               // 1.6: the server of Windows' own VPN connection, null = none / not known
    }

    public static class Addr
    {
        public static bool IsLoopback(IPAddress a) { return a == null || IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any) || a.Equals(IPAddress.IPv6None); }
        public static bool IsPrivate(IPAddress a)
        {
            if (a == null) return false;
            if (a.AddressFamily == AddressFamily.InterNetworkV6) { var b6 = a.GetAddressBytes(); return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || (b6[0] & 0xFE) == 0xFC; }
            var b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }
        public static bool IsCgnat(IPAddress a) { if (a == null || a.AddressFamily != AddressFamily.InterNetwork) return false; var b = a.GetAddressBytes(); return b[0] == 100 && b[1] >= 64 && b[1] <= 127; }
        public static bool IsMulticast(IPAddress a)
        {
            if (a == null) return false;
            if (a.AddressFamily == AddressFamily.InterNetworkV6) return a.IsIPv6Multicast;
            var b = a.GetAddressBytes(); return b[0] >= 224 || (b[0] == 255);
        }
        // somewhere on the internet (not this PC, not the LAN, not multicast)
        public static bool IsPublic(IPAddress a) { return a != null && !IsLoopback(a) && !IsPrivate(a) && !IsMulticast(a) && !IsCgnat(a); }
        public static int Port(uint netOrder) { return (int)(((netOrder & 0xFF) << 8) | ((netOrder >> 8) & 0xFF)); }
        public static IPAddress V4(uint raw) { return new IPAddress((long)raw); }
    }

    public class RealNet : INet
    {
        // ---------------- adapters
        List<NetworkInterface> layout; DateTime layoutAt = DateTime.MinValue;
        readonly object gate = new object();
        public RealNet() { try { NetworkChange.NetworkAddressChanged += (s, e) => { layoutAt = DateTime.MinValue; }; } catch { } }

        public List<AdapterInfo> Adapters()
        {
            List<NetworkInterface> nics;
            lock (gate)
            {
                if (layout == null || (DateTime.UtcNow - layoutAt).TotalSeconds > 5) { try { layout = NetworkInterface.GetAllNetworkInterfaces().ToList(); } catch { layout = new List<NetworkInterface>(); } layoutAt = DateTime.UtcNow; }
                nics = layout;
            }
            var counters = IfTable();
            var list = new List<AdapterInfo>();
            foreach (var n in nics)
            {
                try
                {
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var a = new AdapterInfo { Id = n.Id, Name = n.Name, Description = n.Description, Up = n.OperationalStatus == OperationalStatus.Up };
                    try { a.SpeedBps = n.Speed; } catch { }
                    a.Kind = KindOf(n.NetworkInterfaceType, n.Name, n.Description);
                    a.HallowVpn = IsHallowVpn(n.Name);
                    if (a.HallowVpn) a.Kind = Kinds.Vpn;
                    try
                    {
                        var ip = n.GetIPProperties();
                        foreach (var g in ip.GatewayAddresses) a.Gateways.Add(g.Address);
                        foreach (var d in ip.DnsAddresses) a.Dns.Add(d);
                        foreach (var u in ip.UnicastAddresses) a.Addresses.Add(u.Address);
                        try { var v4 = ip.GetIPv4Properties(); if (v4 != null) a.Index = v4.Index; } catch { }
                    }
                    catch { }
                    ulong[] c; Guid g2;
                    if (Guid.TryParse(n.Id, out g2) && counters.TryGetValue(g2, out c)) { a.InOctets = c[0]; a.OutOctets = c[1]; a.HasCounters = true; }
                    list.Add(a);
                }
                catch { }
            }
            return list;
        }
        public static bool IsHallowVpn(string name) { return string.Equals(name, "Hallow VPN", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "HallowNordLynx", StringComparison.OrdinalIgnoreCase); }
        public static string KindOf(NetworkInterfaceType t, string name, string desc)
        {
            if (IsHallowVpn(name)) return Kinds.Vpn;
            var d = ((desc ?? "") + " " + (name ?? "")).ToLowerInvariant();
            if (t == NetworkInterfaceType.Wireless80211) return Kinds.WiFi;
            if (t == NetworkInterfaceType.Ppp || t == NetworkInterfaceType.Tunnel || d.Contains("wireguard") || d.Contains("wintun") || d.Contains("tap-windows") || d.Contains("vpn") || d.Contains("openvpn") || d.Contains("nordlynx") || d.Contains("tailscale") || d.Contains("zerotier")) return Kinds.Vpn;
            if (t == NetworkInterfaceType.Wman || t == NetworkInterfaceType.Wwanpp || t == NetworkInterfaceType.Wwanpp2) return Kinds.Cellular;
            if (t == NetworkInterfaceType.Ethernet || t == NetworkInterfaceType.GigabitEthernet || t == NetworkInterfaceType.FastEthernetT || t == NetworkInterfaceType.FastEthernetFx || t == NetworkInterfaceType.Ethernet3Megabit) return Kinds.Ethernet;
            return Kinds.Other;
        }

        [DllImport("iphlpapi.dll")] static extern int GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi.dll")] static extern void FreeMibTable(IntPtr table);
        // MIB_IF_ROW2 is 1352 bytes on x64 and x86: InterfaceGuid at 12, InOctets at 1208, OutOctets at 1280 (see README "How it measures")
        public const int RowSize = 1352, GuidAt = 12, InAt = 1208, OutAt = 1280, FlagsAt = 1152;
        static Dictionary<Guid, ulong[]> IfTable()
        {
            var r = new Dictionary<Guid, ulong[]>();
            IntPtr t;
            if (GetIfTable2(out t) != 0 || t == IntPtr.Zero) return r;
            try
            {
                int n = Marshal.ReadInt32(t);
                if (n < 0 || n > 4096) return r;
                for (int i = 0; i < n; i++)
                {
                    var row = t + 8 + i * RowSize;
                    var gb = new byte[16]; Marshal.Copy(row + GuidAt, gb, 0, 16); var g = new Guid(gb);
                    byte flags = Marshal.ReadByte(row + FlagsAt);
                    if ((flags & 2) != 0) continue;   // FilterInterface - a filter driver's view of the same adapter
                    ulong inO = (ulong)Marshal.ReadInt64(row + InAt), outO = (ulong)Marshal.ReadInt64(row + OutAt);
                    ulong[] have;
                    if (!r.TryGetValue(g, out have) || (flags & 1) != 0) r[g] = new[] { inO, outO };
                }
            }
            finally { FreeMibTable(t); }
            return r;
        }

        [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint dest, out uint index);
        // 1.5: IPv6 targets: GetBestInterfaceEx with a SOCKADDR_IN6 (28 bytes: family 23, port, flow info, address at 8, scope id) - also
        // only a routing-table lookup, no packet
        [DllImport("iphlpapi.dll")] static extern int GetBestInterfaceEx(byte[] destAddr, out uint index);
        public int PublicIndex(IPAddress target)
        {
            try
            {
                if (target != null && target.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    var sa = new byte[28]; sa[0] = 23; sa[1] = 0;   // AF_INET6, little-endian
                    Array.Copy(target.GetAddressBytes(), 0, sa, 8, 16);
                    uint i6; return GetBestInterfaceEx(sa, out i6) == 0 ? (int)i6 : -1;
                }
                if (target == null || target.AddressFamily != AddressFamily.InterNetwork) target = IPAddress.Parse("1.1.1.1");
                uint idx; var b = target.GetAddressBytes();
                return GetBestInterface(BitConverter.ToUInt32(b, 0), out idx) == 0 ? (int)idx : -1;
            }
            catch { return -1; }
        }

        public List<HostRoute> HostRoutes() { try { return VpnServer.ReadRoutes(); } catch { return new List<HostRoute>(); } }
        public IPAddress VpnPeer() { try { return VpnServer.ReadPeer(); } catch { return null; } }

        // ---------------- connections
        [DllImport("iphlpapi.dll", SetLastError = true)] static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);
        [DllImport("iphlpapi.dll", SetLastError = true)] static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);
        delegate uint TableFn(IntPtr table, ref int size, bool order, int af, int cls, uint reserved);
        static byte[] Table(TableFn f, int af, int cls)
        {
            int size = 0;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                f(IntPtr.Zero, ref size, false, af, cls, 0);
                if (size <= 0) return null;
                size += 4096;
                var buf = Marshal.AllocHGlobal(size);
                try
                {
                    var rc = f(buf, ref size, false, af, cls, 0);
                    if (rc == 0) { var b = new byte[size]; Marshal.Copy(buf, b, 0, size); return b; }
                    if (rc != 122) return null;   // ERROR_INSUFFICIENT_BUFFER: the table grew - try again
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            return null;
        }
        public List<TcpConn> Tcp()
        {
            var l = new List<TcpConn>();
            var b = Table(GetExtendedTcpTable, 2, 5);   // AF_INET, TCP_TABLE_OWNER_PID_ALL
            if (b != null) l.AddRange(ParseTcp4(b));
            b = Table(GetExtendedTcpTable, 23, 5);
            if (b != null) l.AddRange(ParseTcp6(b));
            return l;
        }
        public List<UdpEp> Udp()
        {
            var l = new List<UdpEp>();
            var b = Table(GetExtendedUdpTable, 2, 1);   // UDP_TABLE_OWNER_PID
            if (b != null) l.AddRange(ParseUdp4(b));
            b = Table(GetExtendedUdpTable, 23, 1);
            if (b != null) l.AddRange(ParseUdp6(b));
            return l;
        }
        // the table layouts (also used by the tests on hand-made bytes)
        public static List<TcpConn> ParseTcp4(byte[] b)
        {
            var l = new List<TcpConn>(); int n = BitConverter.ToInt32(b, 0);
            for (int i = 0; i < n && 4 + (i + 1) * 24 <= b.Length; i++)
            {
                int o = 4 + i * 24;
                l.Add(new TcpConn { State = BitConverter.ToInt32(b, o), Local = Addr.V4(BitConverter.ToUInt32(b, o + 4)), LocalPort = Addr.Port(BitConverter.ToUInt32(b, o + 8)),
                    Remote = Addr.V4(BitConverter.ToUInt32(b, o + 12)), RemotePort = Addr.Port(BitConverter.ToUInt32(b, o + 16)), Pid = BitConverter.ToInt32(b, o + 20) });
            }
            return l;
        }
        public static List<TcpConn> ParseTcp6(byte[] b)
        {
            var l = new List<TcpConn>(); int n = BitConverter.ToInt32(b, 0);
            for (int i = 0; i < n && 4 + (i + 1) * 56 <= b.Length; i++)
            {
                int o = 4 + i * 56;
                var la = new byte[16]; Array.Copy(b, o, la, 0, 16); var ra = new byte[16]; Array.Copy(b, o + 24, ra, 0, 16);
                l.Add(new TcpConn { Local = new IPAddress(la), LocalPort = Addr.Port(BitConverter.ToUInt32(b, o + 20)), Remote = new IPAddress(ra), RemotePort = Addr.Port(BitConverter.ToUInt32(b, o + 44)),
                    State = BitConverter.ToInt32(b, o + 48), Pid = BitConverter.ToInt32(b, o + 52) });
            }
            return l;
        }
        public static List<UdpEp> ParseUdp4(byte[] b)
        {
            var l = new List<UdpEp>(); int n = BitConverter.ToInt32(b, 0);
            for (int i = 0; i < n && 4 + (i + 1) * 12 <= b.Length; i++) { int o = 4 + i * 12; l.Add(new UdpEp { Local = Addr.V4(BitConverter.ToUInt32(b, o)), LocalPort = Addr.Port(BitConverter.ToUInt32(b, o + 4)), Pid = BitConverter.ToInt32(b, o + 8) }); }
            return l;
        }
        public static List<UdpEp> ParseUdp6(byte[] b)
        {
            var l = new List<UdpEp>(); int n = BitConverter.ToInt32(b, 0);
            for (int i = 0; i < n && 4 + (i + 1) * 28 <= b.Length; i++) { int o = 4 + i * 28; var la = new byte[16]; Array.Copy(b, o, la, 0, 16); l.Add(new UdpEp { Local = new IPAddress(la), LocalPort = Addr.Port(BitConverter.ToUInt32(b, o + 20)), Pid = BitConverter.ToInt32(b, o + 24) }); }
            return l;
        }

        // ---------------- TCP extended statistics, read-only (IPv4)
        [StructLayout(LayoutKind.Sequential)] struct MIB_TCPROW { public uint State, LocalAddr, LocalPort, RemoteAddr, RemotePort; }
        [DllImport("iphlpapi.dll")] static extern uint GetPerTcpConnectionEStats(ref MIB_TCPROW row, int type, IntPtr rw, uint rwVer, uint rwSize, IntPtr ros, uint rosVer, uint rosSize, IntPtr rod, uint rodVer, uint rodSize);
        public const int EStatsRodSize = 96;   // TCP_ESTATS_DATA_ROD_v0: DataBytesOut at 0, DataBytesIn at 16
        public bool TcpBytes(TcpConn c, out ulong inBytes, out ulong outBytes)
        {
            inBytes = outBytes = 0;
            if (c == null || c.Local == null || c.Remote == null || c.Local.AddressFamily != AddressFamily.InterNetwork) return false;
            var row = new MIB_TCPROW { State = (uint)c.State, LocalAddr = BitConverter.ToUInt32(c.Local.GetAddressBytes(), 0), RemoteAddr = BitConverter.ToUInt32(c.Remote.GetAddressBytes(), 0),
                LocalPort = (uint)(((c.LocalPort & 0xFF) << 8) | ((c.LocalPort >> 8) & 0xFF)), RemotePort = (uint)(((c.RemotePort & 0xFF) << 8) | ((c.RemotePort >> 8) & 0xFF)) };
            var rw = Marshal.AllocHGlobal(8); var rod = Marshal.AllocHGlobal(128);
            try
            {
                Marshal.WriteInt64(rw, 0);
                if (GetPerTcpConnectionEStats(ref row, 1, rw, 0, 1, IntPtr.Zero, 0, 0, rod, 0, EStatsRodSize) != 0) return false;
                if (Marshal.ReadByte(rw) == 0) return false;   // collection is off for this connection
                outBytes = (ulong)Marshal.ReadInt64(rod, 0); inBytes = (ulong)Marshal.ReadInt64(rod, 16);
                return true;
            }
            catch { return false; }
            finally { Marshal.FreeHGlobal(rw); Marshal.FreeHGlobal(rod); }
        }

        // ---------------- processes
        public string ProcessName(int pid, out string path)
        {
            path = null;
            if (pid == 0) return "System Idle";
            if (pid == 4) return "System";
            try { using (var p = Process.GetProcessById(pid)) { path = Native.ExePath(pid); return p.ProcessName; } }
            catch { return null; }
        }

        // ---------------- Wi-Fi (wlanapi)
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int clientVersion, IntPtr reserved, out int negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr handle, ref Guid iface, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr valueType);
        [DllImport("wlanapi.dll")] static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid iface, IntPtr ssid, int bssType, bool secure, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);
        IntPtr wlan;

        public WifiInfo Wifi(AdapterInfo a, bool includeName)
        {
            var w = new WifiInfo();
            Guid g; if (a == null || !Guid.TryParse(a.Id, out g)) return w;
            try
            {
                if (wlan == IntPtr.Zero) { int v; if (WlanOpenHandle(2, IntPtr.Zero, out v, out wlan) != 0) { wlan = IntPtr.Zero; w.Hidden = "Windows' Wi-Fi service didn't answer."; return w; } }
                int size; IntPtr data;
                int rc = WlanQueryInterface(wlan, ref g, 7, IntPtr.Zero, out size, out data, IntPtr.Zero);   // wlan_intf_opcode_current_connection
                if (rc == 5) { w.Hidden = HiddenText; return w; }
                if (rc != 0) return w;   // not connected (ERROR_INVALID_STATE)
                try
                {
                    var buf = new byte[Math.Min(size, 1024)]; Marshal.Copy(data, buf, 0, buf.Length);
                    ParseConnection(buf, w, includeName);
                }
                finally { WlanFreeMemory(data); }
                if (WlanQueryInterface(wlan, ref g, 8, IntPtr.Zero, out size, out data, IntPtr.Zero) == 0) { try { w.Channel = Marshal.ReadInt32(data); } finally { WlanFreeMemory(data); } }
                if (WlanQueryInterface(wlan, ref g, 0x10000102, IntPtr.Zero, out size, out data, IntPtr.Zero) == 0) { try { w.Rssi = Marshal.ReadInt32(data); } finally { WlanFreeMemory(data); } }
                w.FrequencyMHz = Frequency(g, w.Bssid); w.Bssid = null;
                w.Band = Band(w.FrequencyMHz, w.Channel, w.Phy);
                if (w.Connected && w.SignalPct == 0 && w.Channel == 0 && w.RxMbps == 0) w.Hidden = HiddenText;
            }
            catch { }
            return w;
        }
        public const string HiddenText = "Windows only gives Wi-Fi details (signal, channel, network name) to desktop apps when location access is on: Settings > Privacy & security > Location > \"Let desktop apps access your location\". Hallow Net never changes that.";

        // WLAN_CONNECTION_ATTRIBUTES: isState 0, mode 4, profile name 8 (WCHAR[256]); association at 520: SSID length 520, SSID 524 (32),
        // BSS type 556, BSSID 560 (6), PHY type 568, PHY index 572, signal quality 576, rx rate 580 (kbps), tx rate 584 (kbps)
        public static void ParseConnection(byte[] b, WifiInfo w, bool includeName)
        {
            if (b == null || b.Length < 588) return;
            w.Connected = BitConverter.ToInt32(b, 0) == 1;   // wlan_interface_state_connected
            int len = Math.Min(32, BitConverter.ToInt32(b, 520));
            if (includeName && len > 0) w.Ssid = System.Text.Encoding.UTF8.GetString(b, 524, len);
            w.Phy = PhyName(BitConverter.ToInt32(b, 568));
            w.SignalPct = BitConverter.ToInt32(b, 576);
            w.RxMbps = BitConverter.ToInt32(b, 580) / 1000.0; w.TxMbps = BitConverter.ToInt32(b, 584) / 1000.0;
            w.Bssid = new byte[6]; Array.Copy(b, 560, w.Bssid, 0, 6);
        }
        public static string PhyName(int t)
        {
            switch (t) { case 4: return "Wi-Fi 1/2 (802.11a)"; case 5: return "802.11b"; case 6: return "802.11g"; case 7: return "Wi-Fi 4 (802.11n)"; case 8: return "Wi-Fi 5 (802.11ac)"; case 9: return "802.11ad"; case 10: return "Wi-Fi 6 (802.11ax)"; case 11: return "Wi-Fi 7 (802.11be)"; default: return null; }
        }
        // the connected access point's centre frequency (WLAN_BSS_ENTRY is 360 bytes: BSSID at 40, centre frequency in kHz at 92)
        int Frequency(Guid g, byte[] bssid)
        {
            IntPtr list;
            if (bssid == null || bssid.All(x => x == 0)) return 0;
            try
            {
                if (WlanGetNetworkBssList(wlan, ref g, IntPtr.Zero, 1, false, IntPtr.Zero, out list) != 0) return 0;
                try
                {
                    int n = Marshal.ReadInt32(list, 4);
                    for (int i = 0; i < n && i < 512; i++)
                    {
                        var e = list + 8 + i * 360; var id = new byte[6]; Marshal.Copy(e + 40, id, 0, 6);
                        if (id.SequenceEqual(bssid)) return Marshal.ReadInt32(e, 92) / 1000;
                    }
                    return 0;
                }
                finally { WlanFreeMemory(list); }
            }
            catch { return 0; }
        }
        // the band: from the frequency when it agrees with the channel, else from the channel number (6 GHz channel numbers overlap 2.4 / 5 GHz
        // ones, so without the frequency a Wi-Fi 6E / 7 link on an unusual channel is a best guess)
        public static string Band(int mhz, int channel, string phy)
        {
            if (mhz >= 5925 && mhz <= 7125 && ChannelOf(mhz) == channel) return "6 GHz";
            if (mhz >= 4900 && mhz < 5925 && ChannelOf(mhz) == channel) return "5 GHz";
            if (mhz >= 2400 && mhz < 2500 && ChannelOf(mhz) == channel) return "2.4 GHz";
            if (channel <= 0) return null;
            if (channel <= 14) return "2.4 GHz";
            bool five = (channel >= 32 && channel <= 68) || (channel >= 96 && channel <= 144) || (channel >= 149 && channel <= 177);
            if (five) return "5 GHz";
            return phy != null && (phy.Contains("ax") || phy.Contains("be")) ? "6 GHz" : "5 GHz";
        }
        public static int ChannelOf(int mhz)
        {
            if (mhz == 2484) return 14;
            if (mhz >= 2412 && mhz < 2484) return (mhz - 2407) / 5;
            if (mhz >= 5955 && mhz <= 7115) return (mhz - 5950) / 5;
            if (mhz >= 5000 && mhz < 5925) return (mhz - 5000) / 5;
            return 0;
        }
    }
}
