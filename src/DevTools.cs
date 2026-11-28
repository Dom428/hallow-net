// Hallow Net - "HallowNet.exe --net-check": a developer's read-only look at this PC's network, printing numbers only (no addresses,
// no Wi-Fi name, no adapter names). It reads the adapters, counters, connection tables and Wi-Fi state, and pings ONLY the default
// gateway (5 pings). Nothing else is sent, nothing is changed.
using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;

namespace HallowNet
{
    public static class DevTools
    {
        public static int NetCheck()
        {
            var o = Family.ConsoleOut();
            var net = new RealNet();
            var ads = net.Adapters();
            o.WriteLine("adapters: " + ads.Count + " (" + string.Join(", ", ads.GroupBy(a => a.Kind).Select(g => g.Count() + " " + g.Key)) + "), up: " + ads.Count(a => a.Up) + ", with 64-bit counters: " + ads.Count(a => a.HasCounters));
            foreach (var a in ads.Where(x => x.Up))
                o.WriteLine("  up: " + a.Kind + ", link " + (a.SpeedBps / 1e6) + " Mbps, IPv4 gateway: " + (a.Gateway4 != null ? "yes" : "no") + ", DNS servers: " + a.Dns.Count + ", counters: " + (a.HasCounters ? "yes" : "no"));
            // the GetIfTable2 offsets against .NET's own (32/64-bit) statistics for the same adapters
            foreach (var a in ads.Where(x => x.Up && x.HasCounters))
            {
                try
                {
                    var nic = NetworkInterface.GetAllNetworkInterfaces().First(n => n.Id == a.Id);
                    var s = nic.GetIPStatistics();
                    double diff = Math.Abs((double)a.InOctets - s.BytesReceived);
                    o.WriteLine("  counter check (" + a.Kind + "): GetIfTable2 vs .NET bytes received differ by " + (diff < 1e6 ? Math.Round(diff / 1024) + " KB" : Math.Round(diff / 1e6) + " MB") + " (small = the offsets are right)");
                }
                catch { }
            }
            int idx = net.PublicIndex(System.Net.IPAddress.Parse("1.1.1.1"));
            var act = ads.FirstOrDefault(a => a.Index == idx && a.Up);
            o.WriteLine("public-facing adapter (routing lookup, no packet sent): " + (act == null ? "none" : act.Kind));
            var before = ads.Where(a => a.HasCounters).ToDictionary(a => a.Id, a => new[] { a.InOctets, a.OutOctets });
            Thread.Sleep(2000);
            foreach (var a in net.Adapters().Where(x => x.Up && x.HasCounters && before.ContainsKey(x.Id)))
                o.WriteLine("  speed over 2 s (" + a.Kind + "): " + Engine.Speed((a.InOctets - before[a.Id][0]) / 2048.0) + " down, " + Engine.Speed((a.OutOctets - before[a.Id][1]) / 2048.0) + " up");
            var phys = act != null && act.Kind == Kinds.Vpn ? ads.FirstOrDefault(a => a.Up && a.Kind != Kinds.Vpn && a.Gateway4 != null) : act;
            var gw = phys == null ? null : phys.Gateway4;
            if (gw != null)
            {
                var p = new RealPinger(); int ok = 0; var ms = new System.Collections.Generic.List<double>();
                for (int i = 0; i < 5; i++) { var r = p.Send(gw, 64, 1000, null); ms.Add(r.Status == PingStatus.Ok ? r.Ms : double.NaN); if (r.Status == PingStatus.Ok) ok++; Thread.Sleep(300); }
                var st = PingStats.Compute(ms);
                o.WriteLine("gateway ping (5 x ICMP to the default gateway only): " + ok + "/5 replied, p50 " + Classifier.Ms(st.P50) + ", p95 " + Classifier.Ms(st.P95) + ", jitter " + Classifier.Ms(st.Jitter));
                // the TTL path on the gateway itself: TTL 1 to the gateway must answer as a normal reply
                var t1 = p.Send(gw, 1, 1000, null);
                o.WriteLine("  TTL-1 ping to the gateway: " + t1.Status);
            }
            else o.WriteLine("gateway ping: no IPv4 gateway");
            if (phys != null && phys.Kind == Kinds.WiFi)
            {
                var w = net.Wifi(phys, false);
                if (w.Hidden != null) o.WriteLine("Wi-Fi: details withheld by Windows (location access for desktop apps is off)");
                else o.WriteLine("Wi-Fi: connected " + w.Connected + ", signal " + w.SignalPct + "%, RSSI " + w.Rssi + " dBm, band " + (w.Band ?? "?") + ", channel " + w.Channel + ", frequency " + w.FrequencyMHz + " MHz, link " + Math.Round(w.RxMbps) + "/" + Math.Round(w.TxMbps) + " Mbps, " + (w.Phy ?? "?"));
            }
            else o.WriteLine("Wi-Fi: not the active link");
            var tcp = net.Tcp(); var udp = net.Udp();
            o.WriteLine("TCP rows: " + tcp.Count + " (established " + tcp.Count(c => c.Established) + ", listening " + tcp.Count(c => c.State == 2) + ", IPv6 " + tcp.Count(c => c.Local.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) + "), UDP endpoints: " + udp.Count);
            o.WriteLine("processes with connections: " + tcp.Select(c => c.Pid).Concat(udp.Select(u => u.Pid)).Distinct().Count());
            int tried = 0, got = 0;
            foreach (var c in tcp.Where(c => c.Established && c.Local.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Take(20)) { tried++; ulong i, x; if (net.TcpBytes(c, out i, out x)) got++; }
            o.WriteLine("extended TCP statistics (read-only): " + got + " of " + tried + " connections have collection on");
            return 0;
        }
    }
}
