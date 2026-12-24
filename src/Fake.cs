// Hallow Net - the made-up network for test mode (HALLOW_NET_TESTDIR) and --snap: adapters whose counters tick, connection tables
// of invented apps, a Wi-Fi link and a pinger that answers from a script. Remote addresses are from the documentation ranges
// (192.0.2.x, 198.51.100.x, 203.0.113.x) - nothing here ever sends a packet.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace HallowNet
{
    public class FakeAdapter { public AdapterInfo Info; public double DownKBps, UpKBps; public double In, Out; }

    public class FakeNet : INet
    {
        public readonly List<FakeAdapter> List = new List<FakeAdapter>();
        public readonly List<TcpConn> TcpRows = new List<TcpConn>();
        public readonly List<UdpEp> UdpRows = new List<UdpEp>();
        public readonly Dictionary<int, Tuple<string, string>> Procs = new Dictionary<int, Tuple<string, string>>();
        public WifiInfo WifiNow = new WifiInfo { Connected = true, SignalPct = 78, Rssi = -58, Channel = 44, FrequencyMHz = 5220, Band = "5 GHz", Phy = "Wi-Fi 6 (802.11ax)", RxMbps = 864.6, TxMbps = 720.6 };
        public string Ssid = "Made-up network";
        public string PublicId;                 // which adapter is public-facing (null = the first one that's up)
        public bool Auto = true;                // counters follow the clock (test mode / snaps); tests set false and call Advance
        public Func<DateTime> Clock = () => DateTime.UtcNow;
        DateTime last = DateTime.MinValue;
        public bool EStats;                     // pretend extended TCP statistics are switched on

        public static IPAddress A(string s) { return IPAddress.Parse(s); }
        public static FakeNet Sample()
        {
            var n = new FakeNet();
            n.List.Add(new FakeAdapter { Info = new AdapterInfo { Id = "{F0000000-0000-0000-0000-000000000001}", Index = 12, Name = "Wi-Fi", Description = "Made-up Wi-Fi 6 adapter", Kind = Kinds.WiFi, Up = true, SpeedBps = 864600000,
                Gateways = { A("192.168.1.1") }, Dns = { A("192.168.1.1") }, Addresses = { A("192.168.1.42") }, HasCounters = true }, DownKBps = 420, UpKBps = 38, In = 8.2e9, Out = 1.1e9 });
            n.List.Add(new FakeAdapter { Info = new AdapterInfo { Id = "{F0000000-0000-0000-0000-000000000002}", Index = 7, Name = "Ethernet", Description = "Made-up 2.5GbE controller", Kind = Kinds.Ethernet, Up = false, SpeedBps = 0, HasCounters = true }, In = 1.0e6, Out = 2.0e5 });
            n.PublicId = n.List[0].Info.Id;
            // made-up apps (pids, names, paths) and their connections
            Action<int, string, string> proc = (pid, name, path) => n.Procs[pid] = Tuple.Create(name, path);
            proc(4, "System", null);
            proc(2100, "VALORANT-Win64-Shipping", @"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe");
            proc(2200, "steam", @"C:\Program Files (x86)\Steam\steam.exe");
            proc(2300, "Discord", @"C:\Users\Alex\AppData\Local\Discord\app-1.0.9200\Discord.exe");
            proc(2400, "firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe");
            proc(2401, "firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe");
            proc(2500, "Spotify", @"C:\Users\Alex\AppData\Roaming\Spotify\Spotify.exe");
            proc(2600, "OneDrive", @"C:\Users\Alex\AppData\Local\Microsoft\OneDrive\OneDrive.exe");
            proc(1100, "svchost", @"C:\Windows\System32\svchost.exe");
            Action<int, string, int, int> tcp = (pid, remote, rport, state) => n.TcpRows.Add(new TcpConn { Pid = pid, Local = A("192.168.1.42"), LocalPort = 50000 + n.TcpRows.Count, Remote = A(remote), RemotePort = rport, State = state });
            tcp(2100, "203.0.113.50", 7081, 5); tcp(2100, "198.51.100.77", 443, 5);
            tcp(2200, "198.51.100.20", 443, 5); tcp(2200, "198.51.100.21", 443, 5); tcp(2200, "198.51.100.22", 27030, 5);
            tcp(2300, "192.0.2.80", 443, 5); tcp(2300, "192.0.2.81", 443, 5);
            for (int i = 0; i < 6; i++) tcp(i % 2 == 0 ? 2400 : 2401, "198.51.100." + (100 + i), 443, i == 5 ? 8 : 5);
            tcp(2500, "192.0.2.150", 4070, 5); tcp(2600, "192.0.2.200", 443, 5); tcp(1100, "192.0.2.10", 443, 5);
            n.TcpRows.Add(new TcpConn { Pid = 1100, Local = A("0.0.0.0"), LocalPort = 135, Remote = A("0.0.0.0"), RemotePort = 0, State = 2 });
            Action<int, int> udp = (pid, port) => n.UdpRows.Add(new UdpEp { Pid = pid, Local = A("0.0.0.0"), LocalPort = port });
            udp(2100, 61234); udp(2100, 61235); udp(2300, 50100); udp(2300, 50101); udp(2300, 50102); udp(1100, 5353); udp(1100, 5355); udp(2500, 57621);
            return n;
        }
        public FakeAdapter Get(string id) { return List.FirstOrDefault(a => a.Info.Id == id); }
        public void Advance(double seconds)
        {
            lock (List)
                foreach (var a in List) if (a.Info.Up) { a.In += a.DownKBps * 1024 * seconds; a.Out += a.UpKBps * 1024 * seconds; }
        }
        public List<AdapterInfo> Adapters()
        {
            if (Auto)
            {
                var now = Clock();
                if (last != DateTime.MinValue) { var s = (now - last).TotalSeconds; if (s > 0) { foreach (var a in List) { a.DownKBps = Wobble(a.DownKBps, now); } Advance(s); } }
                last = now;
            }
            lock (List)
                return List.Select(a => { var i = a.Info; i.InOctets = (ulong)a.In; i.OutOctets = (ulong)a.Out; return i; }).ToList();
        }
        static double Wobble(double v, DateTime now) { if (v <= 0) return v; var t = now.Ticks / 1e7; return Math.Max(40, 420 + 260 * Math.Sin(t / 7.0) + 140 * Math.Sin(t / 2.3)); }
        public bool NoV4Route, NoV6Route = true;  // 1.5: the made-up routing table - by default IPv4 only (like FakeNet's adapters)
        public readonly List<HostRoute> Routes = new List<HostRoute>(); public IPAddress Peer;   // 1.6: a made-up VPN server and the host route to it
        public List<HostRoute> HostRoutes() { return Routes.ToList(); }
        public IPAddress VpnPeer() { return Peer; }
        public int PublicIndex(IPAddress target)
        {
            var host = Routes.FirstOrDefault(r => r.Dest.Equals(target)); if (host != null) return host.Index;
            bool v6 = target != null && target.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
            if (v6 ? NoV6Route : NoV4Route) return -1;
            var a = PublicId != null ? Get(PublicId) : List.FirstOrDefault(x => x.Info.Up); return a == null ? -1 : a.Info.Index;
        }
        public List<TcpConn> Tcp() { lock (TcpRows) return TcpRows.ToList(); }
        public List<UdpEp> Udp() { lock (UdpRows) return UdpRows.ToList(); }
        public WifiInfo Wifi(AdapterInfo a, bool includeName)
        {
            if (a == null || a.Kind != Kinds.WiFi) return new WifiInfo();
            var w = WifiNow; return new WifiInfo { Connected = w.Connected, SignalPct = w.SignalPct, Rssi = w.Rssi, Channel = w.Channel, FrequencyMHz = w.FrequencyMHz, Band = w.Band, Phy = w.Phy, RxMbps = w.RxMbps, TxMbps = w.TxMbps, Hidden = w.Hidden, Ssid = includeName ? Ssid : null };
        }
        public bool TcpBytes(TcpConn c, out ulong inBytes, out ulong outBytes)
        {
            inBytes = outBytes = 0; if (!EStats || c == null) return false;
            inBytes = (ulong)(c.RemotePort * 1000 + c.LocalPort); outBytes = (ulong)(c.LocalPort * 10); return true;
        }
        public string ProcessName(int pid, out string path) { Tuple<string, string> t; path = null; if (!Procs.TryGetValue(pid, out t)) return null; path = t.Item2; return t.Item1; }

        // the made-up helper stream (test mode): the game's UDP match traffic, Steam downloading, Discord voice
        public static IEnumerable<NetEvent> HelperEvents(Random r)
        {
            for (int i = 0; i < 30; i++) yield return new NetEvent { Pid = 2100, Bytes = (uint)(900 + r.Next(300)), Send = i % 3 == 0, Udp = true, Remote = A("203.0.113.50"), RemotePort = 7081 };
            for (int i = 0; i < 40; i++) yield return new NetEvent { Pid = 2200, Bytes = 64000, Send = false, Udp = false, Remote = A("198.51.100.20"), RemotePort = 443 };
            for (int i = 0; i < 10; i++) yield return new NetEvent { Pid = 2300, Bytes = 1200, Send = i % 2 == 0, Udp = true, Remote = A("192.0.2.90"), RemotePort = 50004 };
            yield return new NetEvent { Pid = 2400, Bytes = (uint)r.Next(20000), Send = false, Udp = false, Remote = A("198.51.100.101"), RemotePort = 443 };
        }
    }

    // a pinger that answers from a script: per address a function of the probe number (NaN = lost); TTL-limited probes walk a fixed path
    public class FakePinger : IPinger
    {
        public readonly Dictionary<string, Func<int, double>> Script = new Dictionary<string, Func<int, double>>();
        public readonly List<IPAddress> Path = new List<IPAddress>();      // hop 1, hop 2, ... toward any target not on it
        readonly Dictionary<string, int> seq = new Dictionary<string, int>();
        public Func<IPAddress, bool> OutsideWorks = s => true;            // source-bound probes (outside a VPN tunnel)
        public double OutsideMs = 14;
        public readonly List<string> Log = new List<string>();
        public PingResult Send(IPAddress dest, int ttl, int timeoutMs, IPAddress source)
        {
            if (dest == null) return PingResult.Lost;
            int k; lock (seq) { seq.TryGetValue(dest.ToString(), out k); seq[dest.ToString()] = k + 1; }
            lock (Log) { Log.Add(dest + " ttl " + ttl + (source != null ? " from " + source : "")); if (Log.Count > 5000) Log.RemoveAt(0); }
            if (source != null) return OutsideWorks(source) ? new PingResult { Status = PingStatus.Ok, Ms = OutsideMs + (k % 3) * 0.5, From = dest } : PingResult.Lost;
            int at = Path.FindIndex(p => p.Equals(dest));
            int hops = at >= 0 ? at + 1 : Path.Count + 1;
            if (ttl < hops)
            {
                var hop = Path[ttl - 1]; Func<int, double> hf; double ms = Script.TryGetValue(hop.ToString(), out hf) ? hf(k) : 5 * ttl;
                return double.IsNaN(ms) ? PingResult.Lost : new PingResult { Status = PingStatus.TtlExpired, Ms = ms, From = hop };
            }
            Func<int, double> f;
            if (!Script.TryGetValue(dest.ToString(), out f)) return PingResult.Lost;
            var v = f(k);
            return double.IsNaN(v) ? PingResult.Lost : new PingResult { Status = PingStatus.Ok, Ms = v, From = dest };
        }

        // scenarios for test mode, --snap and the tests: "good", "wifi", "isp", "internet", "game", "vpn"
        public static FakePinger Scenario(string kind)
        {
            var p = new FakePinger();
            p.Path.Add(FakeNet.A("192.168.1.1")); p.Path.Add(FakeNet.A("100.64.12.1")); p.Path.Add(FakeNet.A("198.51.100.1")); p.Path.Add(FakeNet.A("198.51.100.9"));
            Func<double, double, Func<int, double>> steady = (b, w) => k => b + w * ((k * 7919) % 10) / 10.0;
            Func<Func<int, double>, int, Func<int, double>> lossy = (f, every) => k => k % every == every - 1 ? double.NaN : f(k);
            Func<Func<int, double>, int, double, Func<int, double>> spiky = (f, every, high) => k => k % every == every - 1 ? high + (k % 5) * 10 : f(k);
            p.Script["192.168.1.1"] = steady(2.5, 2);
            p.Script["192.168.1.53"] = steady(3.2, 2);
            p.Script["100.64.12.1"] = steady(9, 3);
            p.Script["198.51.100.1"] = steady(12, 3);
            p.Script["198.51.100.9"] = steady(13, 3);
            p.Script["1.1.1.1"] = steady(15, 3);
            p.Script["203.0.113.50"] = steady(34, 4);
            p.Script["10.5.0.1"] = steady(22, 3);
            switch (kind)
            {
                case "wifi":
                    p.Script["192.168.1.1"] = lossy(spiky(steady(6, 8), 6, 95), 12);
                    p.Script["100.64.12.1"] = lossy(spiky(steady(14, 8), 6, 110), 12);
                    p.Script["1.1.1.1"] = lossy(spiky(steady(20, 8), 6, 120), 12);
                    p.Script["203.0.113.50"] = lossy(spiky(steady(40, 8), 6, 140), 12);
                    break;
                case "isp":
                    p.Script["100.64.12.1"] = lossy(spiky(steady(12, 6), 5, 160), 9);
                    p.Script["198.51.100.1"] = lossy(spiky(steady(15, 6), 5, 165), 9);
                    p.Script["1.1.1.1"] = lossy(spiky(steady(18, 6), 5, 170), 9);
                    p.Script["203.0.113.50"] = lossy(spiky(steady(38, 6), 5, 190), 9);
                    break;
                case "internet":
                    p.Script["1.1.1.1"] = lossy(spiky(steady(18, 5), 4, 220), 8);
                    break;
                case "game":
                    p.Script["203.0.113.50"] = lossy(spiky(steady(34, 4), 5, 180), 10);
                    break;
                case "vpn":
                    p.Path.Clear(); p.Path.Add(FakeNet.A("10.5.0.1")); p.Path.Add(FakeNet.A("198.51.100.200")); p.Path.Add(FakeNet.A("198.51.100.1")); p.Path.Add(FakeNet.A("198.51.100.9"));
                    p.Script["198.51.100.200"] = steady(26, 3);
                    p.Script["1.1.1.1"] = steady(58, 3); p.Script["203.0.113.50"] = steady(76, 4);
                    p.OutsideMs = 15;
                    break;
                case "spiky":   // the live ping page: steady with a couple of spikes and a short loss burst
                    p.Script["203.0.113.50"] = k => k % 113 == 60 ? 210 : k % 151 == 100 ? 160 : (k % 170 >= 140 && k % 170 < 143) ? double.NaN : 33 + ((k * 7919) % 10) * 0.5;
                    p.Script["1.1.1.1"] = k => k % 113 == 60 ? 95 : 15 + ((k * 31) % 10) * 0.4;
                    break;
            }
            return p;
        }
    }
}
