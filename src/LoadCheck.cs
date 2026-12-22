// Hallow Net 1.4 - "Check under load" (bufferbloat): how much does ping rise while a big download runs? The user starts the download
// (a Steam update, a game install) - Hallow Net never starts one and never uses a speed-test server. It pings the router and the public
// target twice a second: first idle (or it reuses the last quiet 20 seconds of the always-on pings from before the download started),
// then 30 seconds with the download running, while it reads the adapter's receive counter to see that a download really ran.
// Grade = the rise of the median ping to the public target (the router when the public target is off):
//   A under 5 ms · B under 30 ms · C under 60 ms · D under 200 ms · F 200 ms or more (or most pings lost under load)
// Where: if the router's own rise is at least half the public target's, the queue that fills up is at home (Wi-Fi / LAN / the router
// itself); otherwise it's beyond the router - the internet line (the modem / ISP side). Under 500 KB/s received on average during the
// loaded part = "no download was running", and no grade is given.
// 1.5: the same check while the user's OWN upload runs (a cloud backup, a video upload) - the adapter's send counter instead of the
// receive counter; under 100 KB/s sent on average = "no upload was running". Hallow Net never uploads anything itself either.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;

namespace HallowNet
{
    // the adapter's received / sent bytes so far (null = can't read it now). The app reads the public-facing adapter; tests use a fake.
    public interface ITrafficCounter { ulong? ReceivedBytes(); ulong? SentBytes(); }

    public class AdapterTraffic : ITrafficCounter
    {
        readonly INet net; readonly Func<string> activeId;
        public AdapterTraffic(INet n, Func<string> active) { net = n; activeId = active; }
        public ulong? ReceivedBytes() { return Read(false); }
        public ulong? SentBytes() { return Read(true); }   // 1.5: the upload check
        ulong? Read(bool sent)
        {
            try
            {
                var id = activeId(); if (id == null) return null;
                var a = net.Adapters().FirstOrDefault(x => x != null && x.Id == id && x.HasCounters);
                return a == null ? (ulong?)null : sent ? a.OutOctets : a.InOctets;
            }
            catch { return null; }
        }
    }

    public static class LoadWhere { public const string None = "none", Home = "home", Line = "line", Unknown = "unknown"; }

    public class LoadResult
    {
        public HopStats IdleRouter, IdlePublic, LoadedRouter, LoadedPublic;
        // AvgDownKBps / PeakDownKBps / IdleDownKBps: the direction checked - received for a download check, sent for an upload check (1.5)
        public double RiseMs = double.NaN, RouterRiseMs = double.NaN, AvgDownKBps = double.NaN, PeakDownKBps = double.NaN, IdleDownKBps = double.NaN;
        public bool Upload;                  // 1.5: an upload check (the send counter)
        public string Grade;                 // "A".."F", null = no grade (no download, nothing answered)
        public string Where = LoadWhere.Unknown;
        public bool NoLoad, ReusedIdle, BusyIdle, MostLost, WiFi;
        public string Title, Text;
        public List<string> Lines = new List<string>();
        public DateTime When;
    }

    public static class LoadGrades
    {
        public const double A = 5, B = 30, C = 60, D = 200;   // rise in ms: under A = "A", under B = "B", ... 200 or more = "F"
        public const double LoadKBps = 500;                     // average received while loaded below this = no download ran
        public const double QuietKBps = 200;                    // a reused idle window must stay below this every second
        public const double MostLostPct = 50;                   // this much loss to the public target under load = F
        public const double UpLoadKBps = 100;                   // 1.5: average sent while loaded below this = no upload ran (upload lines are slower)
        public const double QuietUpKBps = 50;                   // 1.5: an upload check's reused idle window also stays below this sent, every second
        public static double MinKBps(bool upload) { return upload ? UpLoadKBps : LoadKBps; }
        public static string Of(double riseMs)
        {
            if (double.IsNaN(riseMs)) return null;
            if (riseMs < A) return "A"; if (riseMs < B) return "B"; if (riseMs < C) return "C"; if (riseMs < D) return "D";
            return "F";
        }
        public static string Word(string g)
        {
            switch (g) { case "A": return "great"; case "B": return "good"; case "C": return "okay"; case "D": return "poor"; case "F": return "bad"; default: return "-"; }
        }
    }

    public static class LoadClassifier
    {
        static double Z(double v) { return double.IsNaN(v) ? 0 : v; }
        static string Ms(double v) { return Classifier.Ms(v); }
        static string Plus(double v) { return double.IsNaN(v) ? "-" : (v >= 0 ? "+" : "-") + Ms(Math.Abs(v)); }

        public static LoadResult Classify(HopStats idleGw, HopStats idlePub, HopStats loadGw, HopStats loadPub, double avgKBps, double peakKBps, double idleKBps, bool reusedIdle, bool wifi)
        {
            return Classify(idleGw, idlePub, loadGw, loadPub, avgKBps, peakKBps, idleKBps, reusedIdle, wifi, false);
        }
        // 1.5: upload = the user's own upload was measured (the send counter) - the same grades, its own words and "no upload" threshold
        public static LoadResult Classify(HopStats idleGw, HopStats idlePub, HopStats loadGw, HopStats loadPub, double avgKBps, double peakKBps, double idleKBps, bool reusedIdle, bool wifi, bool upload)
        {
            var r = new LoadResult { IdleRouter = idleGw, IdlePublic = idlePub, LoadedRouter = loadGw, LoadedPublic = loadPub, AvgDownKBps = avgKBps, PeakDownKBps = peakKBps, IdleDownKBps = idleKBps, ReusedIdle = reusedIdle, WiFi = wifi, Upload = upload };
            double min = LoadGrades.MinKBps(upload);
            r.BusyIdle = !reusedIdle && !double.IsNaN(idleKBps) && idleKBps >= min;
            Lines(r);
            if (double.IsNaN(avgKBps) || avgKBps < min)
            {
                r.NoLoad = true; r.Where = LoadWhere.Unknown;
                r.Title = upload ? "No upload was running, so this can't tell" : "No download was running, so this can't tell";
                r.Text = upload
                    ? "Only " + Engine.Speed(Z(avgKBps)) + " went out on average during the loaded part" + (double.IsNaN(avgKBps) ? " (the adapter's counter couldn't be read)" : "") + ". Start a big upload first - a cloud backup, a video upload or a big folder syncing - wait until it's at full speed, then click Check upload again."
                    : "Only " + Engine.Speed(Z(avgKBps)) + " came in on average during the loaded part" + (double.IsNaN(avgKBps) ? " (the adapter's counter couldn't be read)" : "") + ". Start something big first - a Steam update or a game install - wait until it's at full speed, then click Check download again.";
                return r;
            }
            bool pubIdle = idlePub != null && idlePub.Answers, gwIdle = idleGw != null && idleGw.Answers;
            // which target the grade follows: the public target (what a game feels), else the router
            HopStats idle = pubIdle ? idlePub : gwIdle ? idleGw : null, loaded = pubIdle ? loadPub : gwIdle ? loadGw : null;
            if (idle == null)
            {
                r.Title = "Nothing answered when idle";
                r.Text = "Neither your router nor the public target answered ping before the download, so there's nothing to compare. Check that you're online and that ping isn't blocked, then try again.";
                return r;
            }
            if (gwIdle && loadGw != null && loadGw.Answers) r.RouterRiseMs = loadGw.S.P50 - idleGw.S.P50;
            if (loaded == null || !loaded.Measured || !loaded.Answers || Z(loaded.S.LossPct) >= LoadGrades.MostLostPct)
            {
                r.MostLost = true; r.Grade = "F";
                bool gwLost = loadGw == null || !loadGw.Answers || Z(loadGw.S.LossPct) >= LoadGrades.MostLostPct;
                r.Where = !gwIdle ? LoadWhere.Unknown : gwLost ? LoadWhere.Home : LoadWhere.Line;
                r.Title = "Grade F: most pings were lost under load";
                r.Text = (loaded == null || !loaded.Answers ? "No ping got an answer" : Classifier.Pct(loaded.S.LossPct) + " of pings were lost") + " while the " + Thing(r) + " ran (" + Engine.Speed(avgKBps) + "), against " + Ms(idle.S.P50) + " when idle. " + WhereText(r) + " A game would freeze or disconnect like this." + Busy(r);
                return r;
            }
            r.RiseMs = Math.Max(0, loaded.S.P50 - idle.S.P50);
            r.Grade = LoadGrades.Of(r.RiseMs);
            if (r.Grade == "A") r.Where = LoadWhere.None;
            else if (!pubIdle || double.IsNaN(r.RouterRiseMs)) r.Where = pubIdle ? LoadWhere.Unknown : LoadWhere.Home;
            else r.Where = r.RouterRiseMs >= 0.5 * r.RiseMs ? LoadWhere.Home : LoadWhere.Line;
            r.Title = "Grade " + r.Grade + ": ping " + (r.Grade == "A" ? "barely moves under load (" + Plus(r.RiseMs) + ")" : "rises " + Ms(r.RiseMs) + " under load");
            r.Text = "Idle, " + (pubIdle ? "the public target" : "your router") + " answered in " + Ms(idle.S.P50) + "; with the " + Thing(r) + " running at " + Engine.Speed(avgKBps) + " it took " + Ms(loaded.S.P50) + " (95% within " + Ms(loaded.S.P95) + ")" +
                (Z(loaded.S.LossPct) >= 1 ? ", and " + Classifier.Pct(loaded.S.LossPct) + " of pings were lost" : "") + ". That's " + LoadGrades.Word(r.Grade) + ". " + WhereText(r) + Busy(r);
            return r;
        }

        static string Thing(LoadResult r) { return r.Upload ? "upload" : "download"; }
        static string Busy(LoadResult r) { return r.BusyIdle ? " (Something was already " + (r.Upload ? "uploading" : "downloading") + " during the idle part, so the real rise is probably bigger - pause it next time until Hallow Net says go.)" : ""; }

        static string WhereText(LoadResult r)
        {
            switch (r.Where)
            {
                case LoadWhere.None: return "Your connection keeps its queues short - " + (r.Upload ? "uploads" : "downloads") + " and games get along fine.";
                case LoadWhere.Home:
                    return "It starts at your router (" + Plus(r.RouterRiseMs) + " there): " + (r.WiFi ? "the Wi-Fi link to this PC fills up. A cable, 5 GHz / 6 GHz or sitting closer to the router helps." : "the home network or the router itself fills up. Try another cable or port, or a router that copes better with load.");
                case LoadWhere.Line:
                    return "Your router stays quick (" + Plus(r.RouterRiseMs) + " there), so the queue is beyond it - on the internet line (bufferbloat at the modem or the ISP). A router with Smart Queue / SQM (fq_codel, cake), or limiting " + (r.Upload ? "uploads to a bit below your line's upload speed" : "downloads to a bit below your line's speed") + ", fixes most of it.";
                default:
                    return "Where it starts couldn't be split out (your router wasn't measured).";
            }
        }

        static void Lines(LoadResult r)
        {
            Action<string, HopStats, HopStats> line = (name, idle, loaded) =>
            {
                if (idle == null && loaded == null) return;
                Func<HopStats, string> one = h => h == null || !h.Measured ? "-" : !h.Answers ? "no answer" : Ms(h.S.P50) + (Z(h.S.LossPct) > 0 ? " (" + Classifier.Pct(h.S.LossPct) + " lost)" : "");
                string rise = idle != null && idle.Answers && loaded != null && loaded.Answers ? ", " + Plus(loaded.S.P50 - idle.S.P50) : "";
                r.Lines.Add(name + ": " + one(idle) + " idle, " + one(loaded) + " under load" + rise);
            };
            line(r.WiFi ? "Your router (over Wi-Fi)" : "Your router", r.IdleRouter, r.LoadedRouter);
            line("Public target" + (r.IdlePublic != null && r.IdlePublic.Label != null ? " (" + r.IdlePublic.Label + ")" : ""), r.IdlePublic, r.LoadedPublic);
            r.Lines.Add((r.Upload ? "Upload" : "Download") + " while loaded: " +(double.IsNaN(r.AvgDownKBps) ? "couldn't be read" : Engine.Speed(r.AvgDownKBps) + " on average, " + Engine.Speed(r.PeakDownKBps) + " at most"));
            r.Lines.Add(r.ReusedIdle ? "Idle readings: the last quiet 20 seconds from before the " + Thing(r) + " (Hallow Net pings all the time)" : "Idle readings: measured just now (" + (double.IsNaN(r.IdleDownKBps) ? "traffic unknown" : Engine.Speed(r.IdleDownKBps) + (r.Upload ? " going out" : " coming in")) + ")");
        }

        public static string Short(LoadResult r)
        {
            if (r == null) return "";
            if (r.NoLoad) return r.Upload ? "no upload was running" : "no download was running";
            if (r.Grade == null) return r.Title;
            var where = r.Where == LoadWhere.Home ? " (at home)" : r.Where == LoadWhere.Line ? " (the internet line)" : "";
            return "grade " + r.Grade + (r.MostLost ? ", most pings lost" : ", +" + Ms(r.RiseMs)) + where;
        }
    }

    // the last quiet stretch of the always-on pings: a window where the adapter received under QuietKBps every second
    public static class IdleWindow
    {
        // perSecondKBps: one reading a second, newest last, the last one at 'now'. Returns the window's end, or null.
        public static DateTime? Find(double[] perSecondKBps, DateTime now, int seconds, double quietKBps)
        {
            if (perSecondKBps == null) return null;
            int run = 0;
            for (int i = perSecondKBps.Length - 1; i >= 0; i--)
            {
                var v = perSecondKBps[i];
                if (!double.IsNaN(v) && v < quietKBps) { run++; if (run >= seconds) { int endIdx = i + seconds - 1; return now.AddSeconds(-(perSecondKBps.Length - 1 - endIdx)); } }
                else run = 0;
            }
            return null;
        }
        // 1.5: the upload check wants seconds quiet both ways: 0 where down < quietDown AND up < quietUp, NaN otherwise (aligned on the newest)
        public static double[] Both(double[] down, double[] up, double quietDown, double quietUp)
        {
            if (down == null || up == null) return null;
            int n = Math.Min(down.Length, up.Length); var r = new double[n];
            for (int i = 0; i < n; i++)
            {
                double d = down[down.Length - n + i], u = up[up.Length - n + i];
                r[i] = !double.IsNaN(d) && !double.IsNaN(u) && d < quietDown && u < quietUp ? 0 : double.NaN;
            }
            return r;
        }
        public static List<double> Take(List<PingSample> samples, DateTime end, int seconds)
        {
            if (samples == null) return null;
            return samples.Where(s => s.T <= end && (end - s.T).TotalSeconds < seconds).Select(s => s.Ms).ToList();
        }
    }

    // the run: idle part (skipped when idle readings were handed in), then the loaded part
    public class LoadCheckRun
    {
        public IPinger Pinger; public ITrafficCounter Traffic; public Func<DateTime> Now = () => DateTime.Now;
        public IPAddress Router, Public; public string PublicLabel = "1.1.1.1"; public bool WiFi;
        public bool Upload;   // 1.5: the user's own upload (the send counter) instead of a download
        public int IdleSeconds = 20, LoadSeconds = 30, EveryMs = 500, TimeoutMs = 1000;
        public List<double> ReuseRouter, ReusePublic;   // the quiet window from the always-on pings (null = measure idle)
        public volatile int Progress; public volatile string Step = ""; public volatile bool Loaded;
        public LoadResult Result;
        public bool Fast;   // tests / snaps: no sleeping, each round counts as EveryMs

        public bool Reusing { get { return ReusePublic != null || ReuseRouter != null; } }

        public void Run()
        {
            Progress = 0;
            List<double> ig, ip; double idleKBps = double.NaN, peak;
            int idleShare = Reusing ? 0 : 40;
            if (Reusing) { ig = ReuseRouter; ip = ReusePublic; }
            else
            {
                Step = "Measuring idle first - keep the " + (Upload ? "upload" : "download") + " paused for " + IdleSeconds + " seconds";
                double ipk; Phase(IdleSeconds, 0, idleShare, out ig, out ip, out idleKBps, out ipk);
            }
            Loaded = true;
            Step = "Under load - start your " + (Upload ? "upload" : "download") + " now if it isn't running (" + LoadSeconds + " seconds)";
            List<double> lg, lp; double avg;
            Phase(LoadSeconds, idleShare, 100 - idleShare, out lg, out lp, out avg, out peak);
            Func<string, string, IPAddress, List<double>, HopStats> hop = (k, label, ipa, l) => ipa == null || l == null ? null : HopStats.Of(k, label, ipa, l);
            Result = LoadClassifier.Classify(hop("gw", "your router", Router, ig), hop("pub", PublicLabel, Public, ip), hop("gw", "your router", Router, lg), hop("pub", PublicLabel, Public, lp), avg, peak, idleKBps, Reusing, WiFi, Upload);
            Result.When = Now(); Step = "Done"; Progress = 100;
        }

        void Phase(int seconds, int from, int share, out List<double> gw, out List<double> pub, out double avgKBps, out double peakKBps)
        {
            var g = new List<double>(); var p = new List<double>();
            int rounds = Math.Max(1, seconds * 1000 / EveryMs);
            var sw = Stopwatch.StartNew();
            ulong? first = Read(), prev = first; double prevT = 0; double peak = double.NaN, total = 0, totalT = 0;
            for (int i = 0; i < rounds; i++)
            {
                var start = sw.Elapsed.TotalMilliseconds;
                if (Fast) { if (Router != null) g.Add(One(Router)); if (Public != null) p.Add(One(Public)); }
                else
                {
                    double a = double.NaN, b = double.NaN;
                    var ta = Router == null ? null : new Thread(() => { a = One(Router); }) { IsBackground = true };
                    var tb = Public == null ? null : new Thread(() => { b = One(Public); }) { IsBackground = true };
                    if (ta != null) ta.Start(); if (tb != null) tb.Start();
                    if (ta != null) ta.Join(TimeoutMs + 500); if (tb != null) tb.Join(TimeoutMs + 500);
                    if (Router != null) g.Add(a); if (Public != null) p.Add(b);
                    var rest = EveryMs - (int)(sw.Elapsed.TotalMilliseconds - start);
                    if (rest > 0) Thread.Sleep(rest);
                }
                // the adapter's received bytes this round (a counter that went backwards = reset: that round doesn't count)
                double t = Fast ? (i + 1) * EveryMs / 1000.0 : sw.Elapsed.TotalSeconds;
                var cur = Read();
                if (cur.HasValue && prev.HasValue && cur.Value >= prev.Value && t > prevT)
                {
                    double kb = (cur.Value - prev.Value) / 1024.0, dt = t - prevT;
                    total += kb; totalT += dt;
                    var rate = kb / dt; if (double.IsNaN(peak) || rate > peak) peak = rate;
                }
                prev = cur; prevT = t;
                Progress = from + share * (i + 1) / rounds;
            }
            gw = g; pub = p;
            avgKBps = totalT > 0 ? total / totalT : double.NaN; peakKBps = peak;
        }
        ulong? Read() { try { return Traffic == null ? null : Upload ? Traffic.SentBytes() : Traffic.ReceivedBytes(); } catch { return null; } }
        double One(IPAddress ip)
        {
            try { var r = Pinger.Send(ip, 64, TimeoutMs, null); return r.Status == PingStatus.Ok ? r.Ms : double.NaN; }
            catch { return double.NaN; }
        }
    }

    // test mode, --snap and the tests: receive / send counters that grow by a set rate per read (KB/s, given each EveryMs round)
    public class FakeTraffic : ITrafficCounter
    {
        public double Bytes; public Func<int, double> KBpsAt = k => 0; public double SecondsPerRead = 0.5; public bool Broken; int reads;
        public double UpBytes; public Func<int, double> UpKBpsAt = k => 0; int upReads;   // 1.5: the send counter
        public ulong? ReceivedBytes()
        {
            if (Broken) return null;
            lock (this) { Bytes += KBpsAt(reads++) * 1024 * SecondsPerRead; return (ulong)Bytes; }
        }
        public ulong? SentBytes()
        {
            if (Broken) return null;
            lock (this) { UpBytes += UpKBpsAt(upReads++) * 1024 * SecondsPerRead; return (ulong)UpBytes; }
        }
        public int Reads { get { return reads; } }
        public int UpReads { get { return upReads; } }
    }
}
