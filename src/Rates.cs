// Hallow Net - download / upload speed from the adapters' byte counters. A counter can wrap (32-bit counters on old drivers wrap at
// 4 GB, 64-bit ones practically never), reset (the adapter was disabled / the driver restarted) or vanish (USB adapter pulled, VPN
// tunnel gone). A wrap is counted; a reset or an impossible jump gives no reading for that second instead of a fake spike.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HallowNet
{
    // a fixed-size history of numbers (newest last); NaN = no reading
    public class Ring
    {
        readonly double[] buf; int start, count;
        public Ring(int size) { buf = new double[size]; }
        public int Count { get { return count; } }
        public int Capacity { get { return buf.Length; } }
        public void Add(double v) { lock (buf) { if (count < buf.Length) buf[(start + count++) % buf.Length] = v; else { buf[start] = v; start = (start + 1) % buf.Length; } } }
        public double[] ToArray() { lock (buf) { var a = new double[count]; for (int i = 0; i < count; i++) a[i] = buf[(start + i) % buf.Length]; return a; } }
        public double Last { get { lock (buf) return count == 0 ? double.NaN : buf[(start + count - 1) % buf.Length]; } }
        public void Clear() { lock (buf) { start = count = 0; } }
    }

    public class RateMeter
    {
        ulong lastIn, lastOut; DateTime lastT; bool have;
        public double DownBps, UpBps, Seconds;   // bytes per second over the last update, and how long that was
        public bool Valid;              // false = no reading this time (first sample, reset, impossible jump)
        public int Resets, Wraps;
        public bool Counter32;          // the counters are 32-bit (old drivers / GetIfEntry); GetIfTable2's are 64-bit
        public double LinkBps;          // the adapter's link speed in bits/s (0 = unknown): a "wrap" faster than 1.5x this is a reset
        // 100 Gbit/s is more than any home link; anything faster between two readings is a counter reset, not traffic
        public const double MaxBytesPerSecond = 100e9 / 8;

        public bool Update(DateTime t, ulong inO, ulong outO)
        {
            Valid = false;
            if (!have) { have = true; lastIn = inO; lastOut = outO; lastT = t; return false; }
            var secs = (t - lastT).TotalSeconds;
            if (secs <= 0.05) return false;   // too soon (or the clock went back) - keep the old baseline
            bool okIn, okOut; bool wIn, wOut;
            var cap = LinkBps > 0 ? Math.Min(MaxBytesPerSecond, LinkBps * 1.5 / 8) : MaxBytesPerSecond;
            var dIn = Delta(lastIn, inO, secs, Counter32, cap, out okIn, out wIn); var dOut = Delta(lastOut, outO, secs, Counter32, cap, out okOut, out wOut);
            lastIn = inO; lastOut = outO; lastT = t;
            if (!okIn || !okOut) { Resets++; return false; }
            if (wIn || wOut) Wraps++;
            DownBps = dIn / secs; UpBps = dOut / secs; Seconds = secs; Valid = true;
            return true;
        }
        // bytes between two readings of one counter. ok = false: a reset / impossible jump (no reading). capBps: the most a wrap may add
        // per second (a backwards step that would need more is a reset).
        public static ulong Delta(ulong prev, ulong now, double seconds, bool bits32, double capBps, out bool ok, out bool wrapped)
        {
            wrapped = false; ok = true;
            var max = MaxBytesPerSecond * Math.Max(seconds, 1);
            if (now >= prev)
            {
                var d = now - prev;
                if (d > max) { ok = false; return 0; }
                return d;
            }
            // went backwards: a wrap if that's plausible for this counter's width, else a reset
            ulong w;
            if (bits32) { if (prev > uint.MaxValue || now > uint.MaxValue) { ok = false; return 0; } w = (ulong)uint.MaxValue - prev + now + 1; }
            else w = ulong.MaxValue - prev + now + 1;
            if (w <= capBps * Math.Max(seconds, 1)) { wrapped = true; return w; }
            ok = false; return 0;
        }
    }
    public class AdapterRates
    {
        public readonly RateMeter Meter = new RateMeter();
        public readonly Ring Down = new Ring(300), Up = new Ring(300);   // KB/s, one per second (5 minutes)
        public AdapterInfo Info;
        public double TotalDownBytes, TotalUpBytes;                     // this session
    }

    // every adapter's speed, plus the "active" one: whichever adapter is public-facing that second
    public class RateBook
    {
        public readonly Dictionary<string, AdapterRates> All = new Dictionary<string, AdapterRates>();
        public readonly Ring ActiveDown = new Ring(300), ActiveUp = new Ring(300);
        public string ActiveId;
        public readonly List<string> Events = new List<string>();      // "switched to Ethernet" etc. (for the timeline)
        public double ActiveDownKBps { get { var v = ActiveDown.Last; return double.IsNaN(v) ? 0 : v; } }
        public double ActiveUpKBps { get { var v = ActiveUp.Last; return double.IsNaN(v) ? 0 : v; } }

        public void Update(DateTime t, List<AdapterInfo> adapters, string activeId)
        {
            lock (All)
            {
                var seen = new HashSet<string>();
                foreach (var a in adapters)
                {
                    if (a == null || a.Id == null || !a.HasCounters) continue;
                    seen.Add(a.Id);
                    AdapterRates r;
                    if (!All.TryGetValue(a.Id, out r)) { r = new AdapterRates(); All[a.Id] = r; }
                    r.Info = a; r.Meter.LinkBps = a.SpeedBps > 0 && a.SpeedBps < 1000000000000L ? a.SpeedBps : 0;
                    if (r.Meter.Update(t, a.InOctets, a.OutOctets))
                    {
                        r.Down.Add(r.Meter.DownBps / 1024); r.Up.Add(r.Meter.UpBps / 1024);
                        r.TotalDownBytes += r.Meter.DownBps * r.Meter.Seconds; r.TotalUpBytes += r.Meter.UpBps * r.Meter.Seconds;
                    }
                    else r.Down.Add(double.NaN);
                    if (!r.Meter.Valid) r.Up.Add(double.NaN);
                }
                foreach (var gone in All.Keys.Where(k => !seen.Contains(k)).ToList()) All.Remove(gone);   // pulled out / tunnel closed
                if (activeId != ActiveId)
                {
                    AdapterRates nr;
                    if (ActiveId != null && activeId != null && All.TryGetValue(activeId, out nr)) Events.Add("switched to " + nr.Info.KindWord);
                    else if (activeId == null && ActiveId != null) Events.Add("no connection");
                    ActiveId = activeId;
                }
                AdapterRates act;
                if (activeId != null && All.TryGetValue(activeId, out act) && act.Meter.Valid) { ActiveDown.Add(act.Meter.DownBps / 1024); ActiveUp.Add(act.Meter.UpBps / 1024); }
                else { ActiveDown.Add(double.NaN); ActiveUp.Add(double.NaN); }
            }
        }
        public AdapterRates Get(string id) { lock (All) { AdapterRates r; return id != null && All.TryGetValue(id, out r) ? r : null; } }
        public List<AdapterRates> List() { lock (All) return All.Values.ToList(); }
    }
}
