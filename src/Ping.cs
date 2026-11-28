// Hallow Net - ping without admin. IPv4: IcmpSendEcho2Ex (iphlpapi) - the same call Windows' ping.exe uses; it takes a TTL (for the
// tiny traceroute in Diagnose) and a source address (to measure outside a VPN tunnel). IPv6: .NET's Ping (Icmp6SendEcho2 inside).
// Statistics: p50 / p95 (nearest rank), jitter = mean absolute difference between consecutive replies, loss %, and spikes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace HallowNet
{
    public enum PingStatus { Ok, Timeout, TtlExpired, Unreachable, Error }
    public struct PingResult
    {
        public PingStatus Status; public double Ms; public IPAddress From;
        public static PingResult Lost { get { return new PingResult { Status = PingStatus.Timeout, Ms = double.NaN }; } }
    }
    public interface IPinger { PingResult Send(IPAddress dest, int ttl, int timeoutMs, IPAddress source); }

    public class RealPinger : IPinger
    {
        [DllImport("iphlpapi.dll", SetLastError = true)] static extern IntPtr IcmpCreateFile();
        [DllImport("iphlpapi.dll")] static extern bool IcmpCloseHandle(IntPtr h);
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint IcmpSendEcho2Ex(IntPtr h, IntPtr evt, IntPtr apc, IntPtr ctx, uint source, uint dest, byte[] data, ushort size, ref IpOptions opts, IntPtr reply, uint replySize, uint timeout);
        [StructLayout(LayoutKind.Sequential)] struct IpOptions { public byte Ttl, Tos, Flags, OptionsSize; public IntPtr OptionsData; }
        static readonly byte[] Payload = System.Text.Encoding.ASCII.GetBytes("HallowNet-ping-32-bytes-payload!");
        // ICMP_ECHO_REPLY (x64): Address 0, Status 4, RoundTripTime 8, DataSize 12, Reserved 14, Data 16, Options 24 -> 40 bytes
        public const int ReplySize = 40;

        public PingResult Send(IPAddress dest, int ttl, int timeoutMs, IPAddress source)
        {
            if (dest == null) return new PingResult { Status = PingStatus.Error, Ms = double.NaN };
            if (dest.AddressFamily == AddressFamily.InterNetworkV6) return Send6(dest, ttl, timeoutMs);
            var h = IcmpCreateFile();
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return new PingResult { Status = PingStatus.Error, Ms = double.NaN };
            int bufSize = ReplySize + Payload.Length + 8 + 64;
            var buf = Marshal.AllocHGlobal(bufSize);
            try
            {
                var opts = new IpOptions { Ttl = (byte)Math.Max(1, Math.Min(255, ttl)) };
                uint src = source != null && source.AddressFamily == AddressFamily.InterNetwork ? BitConverter.ToUInt32(source.GetAddressBytes(), 0) : 0;
                var sw = Stopwatch.StartNew();
                uint n = IcmpSendEcho2Ex(h, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, src, BitConverter.ToUInt32(dest.GetAddressBytes(), 0), Payload, (ushort)Payload.Length, ref opts, buf, (uint)bufSize, (uint)timeoutMs);
                double ms = sw.Elapsed.TotalMilliseconds;
                if (n == 0)
                {
                    int err = Marshal.GetLastWin32Error();
                    return new PingResult { Status = err == 11010 ? PingStatus.Timeout : StatusOf((uint)err), Ms = double.NaN };
                }
                uint status = (uint)Marshal.ReadInt32(buf, 4); uint rtt = (uint)Marshal.ReadInt32(buf, 8);
                var from = new IPAddress((long)(uint)Marshal.ReadInt32(buf, 0));
                var st = StatusOf(status);
                // the stopwatch includes a little call overhead; Windows' own number is whole milliseconds - use it once it's >= 1
                double v = rtt >= 1 ? Math.Min(rtt, ms) : Math.Min(ms, 1.0);
                return new PingResult { Status = st, Ms = st == PingStatus.Ok || st == PingStatus.TtlExpired ? v : double.NaN, From = from };
            }
            catch { return new PingResult { Status = PingStatus.Error, Ms = double.NaN }; }
            finally { Marshal.FreeHGlobal(buf); IcmpCloseHandle(h); }
        }
        public static PingStatus StatusOf(uint s)
        {
            if (s == 0) return PingStatus.Ok;
            if (s == 11013 || s == 11014) return PingStatus.TtlExpired;   // IP_TTL_EXPIRED_TRANSIT / _REASSEM
            if (s == 11010) return PingStatus.Timeout;
            if (s >= 11002 && s <= 11005) return PingStatus.Unreachable;
            return PingStatus.Error;
        }
        static PingResult Send6(IPAddress dest, int ttl, int timeoutMs)
        {
            try
            {
                using (var p = new System.Net.NetworkInformation.Ping())
                {
                    var r = p.Send(dest, timeoutMs, Payload, new System.Net.NetworkInformation.PingOptions(Math.Max(1, ttl), false));
                    switch (r.Status)
                    {
                        case System.Net.NetworkInformation.IPStatus.Success: return new PingResult { Status = PingStatus.Ok, Ms = Math.Max(r.RoundtripTime, 0.5), From = r.Address };
                        case System.Net.NetworkInformation.IPStatus.TtlExpired: case System.Net.NetworkInformation.IPStatus.TimeExceeded: return new PingResult { Status = PingStatus.TtlExpired, Ms = Math.Max(r.RoundtripTime, 0.5), From = r.Address };
                        case System.Net.NetworkInformation.IPStatus.TimedOut: return PingResult.Lost;
                        default: return new PingResult { Status = PingStatus.Unreachable, Ms = double.NaN };
                    }
                }
            }
            catch { return new PingResult { Status = PingStatus.Error, Ms = double.NaN }; }
        }
    }

    public class PingStats
    {
        public int Sent, Lost, Spikes;
        public double P50 = double.NaN, P95 = double.NaN, Jitter = double.NaN, Min = double.NaN, Max = double.NaN;
        public double LossPct { get { return Sent == 0 ? double.NaN : 100.0 * Lost / Sent; } }
        public bool Replied { get { return Sent > Lost; } }
        public static PingStats Compute(IList<double> ms)
        {
            var s = new PingStats();
            if (ms == null) return s;
            s.Sent = ms.Count; var ok = new List<double>(); double jit = 0; int pairs = 0; double prev = double.NaN;
            foreach (var v in ms)
            {
                if (double.IsNaN(v)) { s.Lost++; continue; }
                ok.Add(v);
                if (!double.IsNaN(prev)) { jit += Math.Abs(v - prev); pairs++; }
                prev = v;
            }
            if (ok.Count == 0) return s;
            ok.Sort();
            s.P50 = Percentile(ok, 50); s.P95 = Percentile(ok, 95); s.Min = ok[0]; s.Max = ok[ok.Count - 1];
            s.Jitter = pairs == 0 ? 0 : jit / pairs;
            return s;
        }
        // nearest rank on sorted values
        public static double Percentile(List<double> sorted, double p)
        {
            if (sorted.Count == 0) return double.NaN;
            int rank = (int)Math.Ceiling(p / 100.0 * sorted.Count);
            return sorted[Math.Max(0, Math.Min(sorted.Count - 1, rank - 1))];
        }
    }

    public class PingSample { public DateTime T; public double Ms; public bool Spike; }

    public static class TargetKeys { public const string Router = "router", Dns = "dns", Public = "public", Game = "game"; }

    // one target's replies (newest last, 10 minutes at one a second)
    public class PingSeries
    {
        public readonly string Key; public string Label; public IPAddress Target; public string How;   // How: game target's source
        readonly List<PingSample> samples = new List<PingSample>();
        public const int Keep = 600;
        public int SpikeMs = 80;
        public DateTime? LastSpikeAt; public double LastSpikeMs, LastSpikeUsual;
        int lostRun;
        public PingSeries(string key, string label, IPAddress target) { Key = key; Label = label; Target = target; }

        public PingSample Add(DateTime t, double ms)
        {
            var s = new PingSample { T = t, Ms = ms };
            lock (samples)
            {
                if (double.IsNaN(ms))
                {
                    lostRun++;
                    if (lostRun == 3 && samples.Any(x => !double.IsNaN(x.Ms))) { s.Spike = true; LastSpikeAt = t; LastSpikeMs = double.NaN; LastSpikeUsual = Usual(); }
                }
                else
                {
                    lostRun = 0;
                    var usual = Usual();
                    if (!double.IsNaN(usual) && ms >= usual + SpikeMs && ms >= usual * 2) { s.Spike = true; LastSpikeAt = t; LastSpikeMs = ms; LastSpikeUsual = usual; }
                }
                samples.Add(s);
                if (samples.Count > Keep) samples.RemoveRange(0, samples.Count - Keep);
            }
            return s;
        }
        // the median of the last 30 replies before this one (needs 5)
        double Usual()
        {
            var ok = new List<double>();
            for (int i = samples.Count - 1; i >= 0 && ok.Count < 30; i--) if (!double.IsNaN(samples[i].Ms)) ok.Add(samples[i].Ms);
            if (ok.Count < 5) return double.NaN;
            ok.Sort(); return PingStats.Percentile(ok, 50);
        }
        public List<PingSample> Samples(int lastSeconds, DateTime now)
        {
            lock (samples) return samples.Where(x => (now - x.T).TotalSeconds <= lastSeconds).ToList();
        }
        public List<PingSample> All() { lock (samples) return samples.ToList(); }
        public PingStats Stats(int lastSeconds, DateTime now)
        {
            var l = Samples(lastSeconds, now);
            var st = PingStats.Compute(l.Select(x => x.Ms).ToList()); st.Spikes = l.Count(x => x.Spike); return st;
        }
        // asked at least 10 times and never answered: the target doesn't answer ping (common for game servers) - not "loss"
        public bool NoReply { get { lock (samples) return samples.Count >= 10 && samples.All(x => double.IsNaN(x.Ms)); } }
        public double LastMs { get { lock (samples) return samples.Count == 0 ? double.NaN : samples[samples.Count - 1].Ms; } }
        public int Count { get { lock (samples) return samples.Count; } }
    }

    // the targets pinged all the time (one thread each in the app; tests call ProbeAll directly)
    public class PingBook : IDisposable
    {
        public readonly Dictionary<string, PingSeries> Series = new Dictionary<string, PingSeries>();
        public IPinger Pinger; public Func<DateTime> Now = () => DateTime.Now;
        public int IntervalMs = 1000, TimeoutMs = 1000; public int SpikeMs = 80;
        readonly Dictionary<string, Thread> threads = new Dictionary<string, Thread>();
        volatile bool stopping; public bool Threads;
        public event Action<PingSeries, PingSample> Sampled;

        public PingBook(IPinger p) { Pinger = p; }

        // sets the target for a key (null = stop pinging it). A new address starts a new series.
        public void Set(string key, string label, IPAddress target, string how)
        {
            lock (Series)
            {
                PingSeries s;
                if (target == null) { Series.Remove(key); return; }
                if (Series.TryGetValue(key, out s) && s.Target.Equals(target)) { s.Label = label; s.How = how; return; }
                Series[key] = new PingSeries(key, label, target) { How = how, SpikeMs = SpikeMs };
                if (Threads && !stopping && !threads.ContainsKey(key)) StartThread(key);
            }
        }
        public PingSeries Get(string key) { lock (Series) { PingSeries s; return Series.TryGetValue(key, out s) ? s : null; } }
        public List<PingSeries> List() { lock (Series) return Series.Values.ToList(); }

        public void Probe(string key)
        {
            var s = Get(key); if (s == null) return;
            var r = Pinger.Send(s.Target, 64, TimeoutMs, null);
            var cur = Get(key); if (cur != s) return;   // the target changed while we waited
            var sample = s.Add(Now(), r.Status == PingStatus.Ok ? r.Ms : double.NaN);
            var h = Sampled; if (h != null) try { h(s, sample); } catch { }
        }
        public void ProbeAll() { foreach (var s in List()) Probe(s.Key); }

        public void StartThreads()
        {
            Threads = true;
            lock (Series) foreach (var k in Series.Keys.ToList()) if (!threads.ContainsKey(k)) StartThread(k);
        }
        void StartThread(string key)
        {
            var t = new Thread(() =>
            {
                var sw = new Stopwatch();
                while (!stopping)
                {
                    if (Get(key) == null) break;
                    sw.Restart();
                    try { Probe(key); } catch { }
                    var rest = IntervalMs - (int)sw.ElapsedMilliseconds;
                    if (rest > 0) Thread.Sleep(rest);
                }
                lock (Series) threads.Remove(key);
            }) { IsBackground = true, Name = "ping " + key, Priority = ThreadPriority.AboveNormal };
            threads[key] = t; t.Start();
        }
        public void Dispose() { stopping = true; }
    }
}
