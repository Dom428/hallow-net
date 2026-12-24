// Hallow Net 1.6 - which address the VPN's own server has, only when that's certain. Windows reaches it outside the tunnel through the
// physical adapter: it keeps a host route (/32) to it. While nothing answers through the VPN, a ping to exactly this address tells
// "the tunnel has trouble" from "the line or the server". Read only - no route, VPN or firewall rule is changed, no admin.
// Certain = all of these, else null (and nothing is pinged):
//   - Windows' own VPN connection list has exactly one connection, connected, and names its server (WireGuard tunnels aren't in it)
//   - the routing table has exactly one host route to that address, on the physical adapter, by way of its own gateway
// Before every ping the engine asks the routing table again that this address still leaves through the physical adapter.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace HallowNet
{
    public class HostRoute { public IPAddress Dest, NextHop; public int Index; }

    public static class VpnServer
    {
        public static IPAddress Find(IPAddress peer, IEnumerable<HostRoute> routes, AdapterInfo physical)
        {
            if (peer == null || peer.AddressFamily != AddressFamily.InterNetwork || !Addr.IsPublic(peer)) return null;
            if (physical == null || !physical.Up || physical.Kind == Kinds.Vpn || physical.Gateway4 == null || physical.Index <= 0) return null;
            var to = (routes ?? new HostRoute[0]).Where(r => r != null && peer.Equals(r.Dest)).ToList();
            return to.Count == 1 && to[0].Index == physical.Index && physical.Gateway4.Equals(to[0].NextHop) ? peer : null;
        }

        // ---------------- the routing table (GetIpForwardTable: 56 bytes a row - destination 0, mask 4, next hop 12, interface 16)
        [DllImport("iphlpapi.dll")] static extern int GetIpForwardTable(IntPtr table, ref int size, bool order);
        public static List<HostRoute> ReadRoutes()
        {
            int size = 0; GetIpForwardTable(IntPtr.Zero, ref size, false);
            if (size <= 0 || size > 16 << 20) return new List<HostRoute>();
            size += 1024; var p = Marshal.AllocHGlobal(size);
            try { if (GetIpForwardTable(p, ref size, false) != 0) return new List<HostRoute>(); var b = new byte[size]; Marshal.Copy(p, b, 0, size); return ParseRoutes(b); }
            finally { Marshal.FreeHGlobal(p); }
        }
        public static List<HostRoute> ParseRoutes(byte[] b)
        {
            var l = new List<HostRoute>(); if (b == null || b.Length < 4) return l;
            int n = BitConverter.ToInt32(b, 0);
            for (int i = 0; i < n && 4 + (i + 1) * 56 <= b.Length; i++)
            {
                int o = 4 + i * 56; if (BitConverter.ToUInt32(b, o + 4) != 0xFFFFFFFF) continue;   // only host routes
                l.Add(new HostRoute { Dest = Addr.V4(BitConverter.ToUInt32(b, o)), NextHop = Addr.V4(BitConverter.ToUInt32(b, o + 12)), Index = BitConverter.ToInt32(b, o + 16) });
            }
            return l;
        }

        // ---------------- Windows' own VPN connections (RASCONNW: 1388 bytes on x64, the handle at 4; RASCONNSTATUSW: 608 bytes, state
        // at 4, the server's end at 584: kind 1 = IPv4, address at 588)
        const int ConnSize = 1388, StatusSize = 608, Connected = 0x2000;
        [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)] static extern uint RasEnumConnectionsW(IntPtr conns, ref int size, out int count);
        [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)] static extern uint RasGetConnectStatusW(IntPtr conn, IntPtr status);
        public static IPAddress ReadPeer()
        {
            if (IntPtr.Size != 8) return null;
            int size = ConnSize, n; var c = Marshal.AllocHGlobal(ConnSize); var s = Marshal.AllocHGlobal(StatusSize);
            try
            {
                Marshal.Copy(new byte[ConnSize], 0, c, ConnSize); Marshal.WriteInt32(c, ConnSize);
                if (RasEnumConnectionsW(c, ref size, out n) != 0 || n != 1) return null;   // none, or more than one (then the buffer is too small)
                Marshal.Copy(new byte[StatusSize], 0, s, StatusSize); Marshal.WriteInt32(s, StatusSize);
                if (RasGetConnectStatusW(Marshal.ReadIntPtr(c, 4), s) != 0) return null;
                var b = new byte[StatusSize]; Marshal.Copy(s, b, 0, StatusSize); return ParsePeer(b);
            }
            finally { Marshal.FreeHGlobal(c); Marshal.FreeHGlobal(s); }
        }
        public static IPAddress ParsePeer(byte[] b)
        {
            if (b == null || b.Length != StatusSize || BitConverter.ToInt32(b, 4) != Connected || BitConverter.ToInt32(b, 584) != 1) return null;
            var a = Addr.V4(BitConverter.ToUInt32(b, 588)); return a.Equals(IPAddress.Any) ? null : a;
        }
    }
}
