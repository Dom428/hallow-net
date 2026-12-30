// Hallow Net unit tests. Strict rules: HALLOW_NET_TESTDIR = test mode (data and history in a temp folder, its own pipe, no tray, no
// toasts, no update check, the helper never elevates), a fake network layer everywhere, and the only real packets are ICMP echoes to
// 127.0.0.1 and ::1. The helper is exercised in-process with made-up events over a real pipe; ETW is never started. Every file a test
// makes is deleted again by name - never a recursive delete.
//   tests\NetTests.exe
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;

namespace HallowNet.Tests
{
    public static partial class Run   // 1.6: the outage log's tests are in OutageTests.cs
    {
        static int pass, fail;
        static void Ok(bool c, string name) { if (c) { pass++; Console.WriteLine("ok   " + name); } else { fail++; Console.WriteLine("FAIL " + name); } }
        static bool Near(double a, double b, double tol) { return Math.Abs(a - b) <= tol; }
        static string Dir;
        static readonly List<string> madeFiles = new List<string>(), madeDirs = new List<string>();
        static IPAddress A(string s) { return IPAddress.Parse(s); }

        [STAThread]
        public static int Main(string[] args)
        {
            Dir = Path.Combine(Path.GetTempPath(), "HallowNetTest" + Process.GetCurrentProcess().Id);
            Environment.SetEnvironmentVariable("HALLOW_NET_TESTDIR", Dir);
            Environment.SetEnvironmentVariable("HALLOW_SYSTEM_LIGHT", "0");
            Directory.CreateDirectory(Dir); madeDirs.Add(Dir);
            try
            {
                Ok(Paths.TestMode && Paths.Dir == Dir && Paths.LocalDir == Dir && Paths.HistoryFile.StartsWith(Dir), "test mode is on (data and history in the temp folder)");
                RateMath();
                PingMath();
                RealPingLoopback();
                Classifier_();
                DiagnosisRuns();
                LoadChecks();
                LoadChecks15();
                LoadBooks();
                PublicPicks();
                OutageLogic();
                OutageFile();
                OutageReports();
                OutageEngine();
                VpnSilenceLogic();
                VpnServerRoute();
                VpnSilenceEngine();
                ToastActions();
                GamePicking();
                TablesAndWifi();
                HelperParsing();
                HelperPipe();
                AlertQueue();
                HistoryRollup();
                GameHistory();
                UploadLimits();
                ReportScrub();
                SiblingsRead();
                EngineRun();
                AppHistory_();
                UdpMatch();
                TraceRightsCheck();
                PipeAndStatus();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Program.LoadTheme(app);
                Pages();
                NewPages();
                Pages13();
                Pages14();
                Pages15();
                Pages16();
            }
            catch (Exception e) { fail++; Console.WriteLine("FAIL exception: " + e); }
            Cleanup();
            Console.WriteLine(pass + " passed, " + fail + " failed");
            return fail == 0 ? 0 : 1;
        }

        // ---------------- counters -> rates
        static void RateMath()
        {
            bool ok, wr;
            Ok(RateMeter.Delta(1000, 5000, 1, false, RateMeter.MaxBytesPerSecond, out ok, out wr) == 4000 && ok && !wr, "rates: a normal step");
            Ok(RateMeter.Delta(uint.MaxValue - 99, 400, 1, true, 1e9, out ok, out wr) == 500 && ok && wr, "rates: a 32-bit counter wraps (counted, not lost)");
            Ok(RateMeter.Delta(ulong.MaxValue - 9, 20, 1, false, 1e9, out ok, out wr) == 30 && ok && wr, "rates: a 64-bit counter wraps");
            RateMeter.Delta(5000000000, 1000, 1, false, 1e9, out ok, out wr); Ok(!ok, "rates: a 64-bit counter going back to small = a reset (no reading)");
            RateMeter.Delta(3000000000, 1000, 1, false, 1e9, out ok, out wr); Ok(!ok, "rates: a 64-bit counter under 4 GB going back is a reset, not a 32-bit wrap");
            RateMeter.Delta(3000000000, 1000, 1, true, 125e6, out ok, out wr); Ok(!ok, "rates: a 32-bit 'wrap' faster than the link allows = a reset");
            RateMeter.Delta(0, (ulong)(RateMeter.MaxBytesPerSecond * 3), 1, false, 1e9, out ok, out wr); Ok(!ok, "rates: an impossible jump forward = no reading");
            var m = new RateMeter(); var t0 = new DateTime(2026, 11, 28, 12, 0, 0);
            Ok(!m.Update(t0, 1000, 100), "rates: the first sample only sets the baseline");
            Ok(m.Update(t0.AddSeconds(2), 1000 + 2048 * 2, 100 + 1024 * 2) && Near(m.DownBps, 2048, 0.01) && Near(m.UpBps, 1024, 0.01), "rates: bytes / seconds between samples");
            Ok(!m.Update(t0.AddSeconds(2.01), 99999, 99999), "rates: a second sample too soon is ignored");
            Ok(!m.Update(t0.AddSeconds(3), 10, 10) && m.Resets == 1, "rates: reset -> no reading, counted");
            Ok(m.Update(t0.AddSeconds(4), 10 + 512, 10) && Near(m.DownBps, 512, 0.01), "rates: carries on from the new baseline after a reset");

            var book = new RateBook(); var net = FakeNet.Sample(); net.Auto = false;
            var wifi = net.List[0]; var eth = net.List[1]; wifi.DownKBps = 100; wifi.UpKBps = 10;
            var t = t0;
            for (int i = 0; i < 3; i++) { net.Advance(1); t = t.AddSeconds(1); book.Update(t, net.Adapters(), wifi.Info.Id); }
            Ok(Near(book.ActiveDownKBps, 100, 0.5) && Near(book.ActiveUpKBps, 10, 0.5), "rate book: the active adapter's KB/s");
            Ok(Near(book.Get(wifi.Info.Id).TotalDownBytes, 2 * 100 * 1024, 2), "rate book: session totals (first sample is the baseline)");
            // switch to Ethernet
            eth.Info.Up = true; eth.DownKBps = 900; net.PublicId = eth.Info.Id;
            net.Advance(1); t = t.AddSeconds(1); book.Update(t, net.Adapters(), eth.Info.Id);
            Ok(book.Events.Contains("switched to Ethernet"), "rate book: switching adapters is noted");
            Ok(double.IsNaN(book.ActiveDown.Last) || book.ActiveDown.Last >= 0, "rate book: no fake spike on the switch");
            net.Advance(1); t = t.AddSeconds(1); book.Update(t, net.Adapters(), eth.Info.Id);
            Ok(Near(book.ActiveDownKBps, 900, 1), "rate book: the new active adapter's speed");
            // the Wi-Fi adapter disappears (USB pulled)
            net.List.Remove(wifi); net.Advance(1); t = t.AddSeconds(1); book.Update(t, net.Adapters(), eth.Info.Id);
            Ok(book.Get(wifi.Info.Id) == null && book.List().Count == 1, "rate book: a vanished adapter is dropped");
            net.List.Add(wifi); wifi.In = 50; net.Advance(1); t = t.AddSeconds(1); book.Update(t, net.Adapters(), eth.Info.Id);
            Ok(book.Get(wifi.Info.Id) != null && !book.Get(wifi.Info.Id).Meter.Valid, "rate book: a returning adapter starts from a fresh baseline");
            var r = new Ring(3); r.Add(1); r.Add(2); r.Add(3); r.Add(4);
            Ok(r.ToArray().SequenceEqual(new double[] { 2, 3, 4 }) && r.Last == 4, "ring: keeps the newest");
        }

        // ---------------- ping statistics
        static void PingMath()
        {
            var ms = new List<double> { 10, 12, double.NaN, 11, 30, 10, double.NaN, 13, 12, 11 };
            var s = PingStats.Compute(ms);
            Ok(s.Sent == 10 && s.Lost == 2 && Near(s.LossPct, 20, 1e-9), "ping stats: loss %");
            Ok(s.P50 == 11 && s.P95 == 30, "ping stats: p50 / p95 by nearest rank (8 replies: 4th and 8th)");
            // jitter over consecutive replies: |12-10| + |11-12| + |30-11| + |10-30| + |13-10| + |12-13| + |11-12| = 2+1+19+20+3+1+1 = 47 over 7
            Ok(Near(s.Jitter, 47.0 / 7, 1e-9), "ping stats: jitter = mean absolute difference of consecutive replies");
            var all = Enumerable.Range(1, 100).Select(x => (double)x).ToList();
            var s2 = PingStats.Compute(all);
            Ok(s2.P50 == 50 && s2.P95 == 95 && s2.Min == 1 && s2.Max == 100, "ping stats: 1..100 -> p50 50, p95 95");
            var none = PingStats.Compute(new List<double> { double.NaN, double.NaN });
            Ok(!none.Replied && double.IsNaN(none.P50) && none.LossPct == 100, "ping stats: all lost");
            Ok(PingStats.Compute(new List<double>()).Sent == 0 && double.IsNaN(PingStats.Compute(new List<double>()).LossPct), "ping stats: nothing sent");

            var t = new DateTime(2026, 11, 28, 20, 0, 0);
            var ser = new PingSeries("game", "x", A("203.0.113.50")) { SpikeMs = 80 };
            for (int i = 0; i < 10; i++) ser.Add(t.AddSeconds(i), 30 + i % 3);
            var sp = ser.Add(t.AddSeconds(10), 200);
            Ok(sp.Spike && ser.LastSpikeMs == 200 && Near(ser.LastSpikeUsual, 31, 1), "spike: 200 ms against a usual 31 ms");
            var notSp = ser.Add(t.AddSeconds(11), 90);
            Ok(!notSp.Spike, "spike: 90 ms isn't (under usual + 80)");
            var ser2 = new PingSeries("public", "x", A("1.1.1.1")) { SpikeMs = 80 };
            for (int i = 0; i < 10; i++) ser2.Add(t.AddSeconds(i), 150);
            Ok(!ser2.Add(t.AddSeconds(10), 240).Spike, "spike: must also be double the usual (240 vs 150 isn't)");
            ser.Add(t.AddSeconds(12), double.NaN); ser.Add(t.AddSeconds(13), double.NaN); var third = ser.Add(t.AddSeconds(14), double.NaN);
            Ok(third.Spike && double.IsNaN(ser.LastSpikeMs), "spike: 3 lost in a row is marked");
            var st = ser.Stats(60, t.AddSeconds(15));
            Ok(st.Spikes == 2 && st.Lost == 3, "series stats: spikes and losses in the window");
            var dead = new PingSeries("game", "x", A("203.0.113.9"));
            for (int i = 0; i < 12; i++) dead.Add(t.AddSeconds(i), double.NaN);
            Ok(dead.NoReply, "a target that never answered = 'doesn't answer ping' (not loss)");
            var book = new PingBook(FakePinger.Scenario("good")) { Now = () => t };
            book.Set("router", "Your router", A("192.168.1.1"), null); book.Set("public", "P", A("1.1.1.1"), null);
            for (int i = 0; i < 5; i++) book.ProbeAll();
            Ok(book.Get("router").Count == 5 && book.Get("public").Count == 5, "ping book: probes every target");
            book.Set("public", "P", A("1.0.0.1"), null);
            Ok(book.Get("public").Count == 0, "ping book: a new address starts a new series");
            book.Set("public", null, null, null);
            Ok(book.Get("public") == null, "ping book: null stops a target");
        }

        // ---------------- the only real packets: loopback
        static void RealPingLoopback()
        {
            var p = new RealPinger();
            var r4 = p.Send(A("127.0.0.1"), 64, 1000, null);
            Ok(r4.Status == PingStatus.Ok && r4.Ms >= 0 && r4.Ms < 50, "real ICMP (IcmpSendEcho2Ex): 127.0.0.1 answers (" + r4.Status + ", " + Math.Round(r4.Ms, 2) + " ms)");
            var t1 = p.Send(A("127.0.0.1"), 1, 1000, null);
            Ok(t1.Status == PingStatus.Ok, "real ICMP: TTL 1 to 127.0.0.1 still answers (no hop in between)");
            var src = p.Send(A("127.0.0.1"), 64, 1000, A("127.0.0.1"));
            Ok(src.Status == PingStatus.Ok, "real ICMP: with a source address (the outside-the-VPN probe)");
            var r6 = p.Send(A("::1"), 64, 1000, null);
            Ok(r6.Status == PingStatus.Ok, "real ICMP: ::1 answers (" + r6.Status + ")");
            Ok(RealPinger.StatusOf(11013) == PingStatus.TtlExpired && RealPinger.StatusOf(11010) == PingStatus.Timeout && RealPinger.StatusOf(11003) == PingStatus.Unreachable, "ICMP status codes");
        }

        // ---------------- the diagnosis classifier on made-up hop data
        static HopStats H(string label, params double[] ms) { return HopStats.Of(label, label, A("192.0.2.1"), ms.ToList()); }
        static double[] Steady(double b, double w, int n) { return Enumerable.Range(0, n).Select(i => b + w * ((i * 7) % 5) / 5.0).ToArray(); }
        static double[] With(double[] v, int every, double val) { var r = v.ToArray(); for (int i = every - 1; i < r.Length; i += every) r[i] = val; return r; }
        static void Classifier_()
        {
            Func<DiagInput> good = () => new DiagInput { WiFi = true, Gateway = H("gw", Steady(3, 2, 40)), IspHop = H("isp", Steady(10, 3, 40)), Public = H("1.1.1.1", Steady(15, 3, 40)), Game = H("game", Steady(35, 4, 40)) };
            var v = Classifier.Classify(good());
            Ok(v.Kind == VerdictKinds.Good && v.Lines.Count == 4, "classifier: all steady -> good (4 lines)");
            var d = good(); d.Gateway = H("gw", With(With(Steady(6, 8, 40), 6, 95), 12, double.NaN)); d.IspHop = H("isp", With(Steady(14, 8, 40), 12, double.NaN)); d.Public = H("p", With(Steady(20, 8, 40), 12, double.NaN));
            v = Classifier.Classify(d);
            Ok(v.Kind == VerdictKinds.WiFi && v.Text.Contains("Wi-Fi") || v.Text.Contains("router"), "classifier: router lossy / slow on Wi-Fi -> Wi-Fi");
            Ok(v.Kind == VerdictKinds.WiFi, "classifier: verdict kind wifi");
            d.WiFi = false; v = Classifier.Classify(d);
            Ok(v.Kind == VerdictKinds.Home, "classifier: same on a cable -> between PC and router");
            d = good(); d.IspHop = H("isp", With(With(Steady(12, 6, 40), 5, 160), 9, double.NaN)); d.Public = H("p", With(With(Steady(18, 6, 40), 5, 170), 9, double.NaN)); d.Game = H("g", With(With(Steady(38, 6, 40), 5, 190), 9, double.NaN));
            v = Classifier.Classify(d);
            Ok(v.Kind == VerdictKinds.Isp, "classifier: loss / spikes from the ISP hop onwards -> ISP");
            d = good(); d.IspHop = H("isp", With(Steady(12, 6, 40), 4, 220));
            v = Classifier.Classify(d);
            Ok(v.Kind == VerdictKinds.Good, "classifier: a slow ISP hop that the public target doesn't share is ignored (ICMP deprioritised)");
            d = good(); d.IspHop = H("isp", With(Steady(12, 3, 40), 5, double.NaN));
            Ok(Classifier.Classify(d).Kind == VerdictKinds.Good, "classifier: loss only at the ISP hop (not carried on) is ignored");
            d = good(); d.Public = H("p", With(With(Steady(18, 5, 40), 4, 220), 8, double.NaN));
            Ok(Classifier.Classify(d).Kind == VerdictKinds.Internet, "classifier: only the public target is bad -> past your ISP");
            d = good(); d.Game = H("g", With(With(Steady(34, 4, 40), 5, 180), 10, double.NaN));
            v = Classifier.Classify(d);
            Ok(v.Kind == VerdictKinds.Game, "classifier: only the game server is bad -> the game");
            d = good(); d.Game = H("g", Steady(120, 3, 40));
            Ok(Classifier.Classify(d).Kind == VerdictKinds.Good, "classifier: a far but steady game server isn't a fault");
            d = good(); d.Game = H("g", Enumerable.Repeat(double.NaN, 40).ToArray());
            v = Classifier.Classify(d);
            Ok(v.Kind == VerdictKinds.Good && v.Text.Contains("doesn't answer ping") && v.Lines.Any(l => l.Contains("doesn't answer ping")), "classifier: a game server that ignores ping is never '100% loss'");
            d = good(); d.VpnOn = true; d.Public = H("p", Steady(58, 3, 40)); d.PublicOutsideVpn = H("po", Steady(15, 3, 40)); d.VpnFirstHop = H("vpn", Steady(22, 3, 40));
            v = Classifier.Classify(d);
            Ok(v.Kind == VerdictKinds.Vpn && Near(v.VpnAddsMs, 43, 2) && v.VpnNote.Contains("without it"), "classifier: VPN adds ~43 ms -> VPN verdict with the difference");
            d.PublicOutsideVpn = H("po", Enumerable.Repeat(double.NaN, 40).ToArray());
            v = Classifier.Classify(d);
            Ok(double.IsNaN(v.VpnAddsMs) && v.VpnNote.Contains("kill switch") && v.Kind == VerdictKinds.Good, "classifier: can't ping outside the tunnel -> says so (kill switch), no made-up number");
            d = good(); d.VpnOn = true; d.Public = H("p", Steady(18, 3, 40)); d.PublicOutsideVpn = H("po", Steady(15, 3, 40));
            v = Classifier.Classify(d);
            Ok(v.Kind == VerdictKinds.Good && v.VpnAddsMs < 25 && v.VpnNote != null, "classifier: a VPN that adds little -> good, with the note");
            var off = new DiagInput { Gateway = H("gw", double.NaN, double.NaN), Public = H("p", double.NaN) };
            Ok(Classifier.Classify(off).Kind == VerdictKinds.Offline, "classifier: nothing answers -> offline");
        }

        static void DiagnosisRuns()
        {
            Func<string, DiagnosisRun> run = k => Snaps.Verdict(k);
            foreach (var k in new[] { "good", "wifi", "isp", "internet", "game", "vpn" })
            {
                var d = run(k);
                Ok(d.Result != null && d.Result.Kind == k && d.Progress == 100, "20-second check on the '" + k + "' script -> " + (d.Result == null ? "null" : d.Result.Kind));
            }
            var g = run("good");
            Ok(g.IspHopIp != null && g.IspHopIp.ToString() == "100.64.12.1" && g.Hops.Count == 2, "tiny traceroute: skips your router, the CGNAT hop is your ISP's first router");
            var p = FakePinger.Scenario("good"); p.Path.Insert(1, A("192.168.0.1")); p.Script["192.168.0.1"] = x => 1;
            var d2 = new DiagnosisRun { Pinger = p, Fast = true, Seconds = 2, Gateway = A("192.168.1.1"), PublicTarget = A("1.1.1.1") }; d2.Run();
            Ok(d2.IspHopIp.ToString() == "100.64.12.1", "tiny traceroute: a second home router (double NAT) is skipped too");
            var v = run("vpn");
            Ok(v.VpnHopIp != null && v.VpnHopIp.ToString() == "10.5.0.1" && v.IspHopIp.ToString() == "198.51.100.200", "tiny traceroute with the VPN: hop 1 is the VPN server");
            Ok(p.Log.All(l => !l.Contains(" from ")), "no source-bound probes without a VPN");
            var pv = FakePinger.Scenario("vpn"); var dv = new DiagnosisRun { Pinger = pv, Fast = true, Seconds = 2, Gateway = A("192.168.1.1"), PublicTarget = A("1.1.1.1"), VpnOn = true, OutsideSource = A("192.168.1.42") }; dv.Run();
            Ok(pv.Log.Any(l => l.Contains("from 192.168.1.42")), "with the VPN: the public target is also pinged from the physical adapter's address");
        }

        // ---------------- 1.4: check under load (bufferbloat) on scripted pings and a fake receive counter - no network, no download
        static void LoadChecks()
        {
            Ok(LoadGrades.Of(0) == "A" && LoadGrades.Of(4.9) == "A" && LoadGrades.Of(5) == "B" && LoadGrades.Of(29.9) == "B" && LoadGrades.Of(30) == "C" && LoadGrades.Of(59.9) == "C"
                && LoadGrades.Of(60) == "D" && LoadGrades.Of(199) == "D" && LoadGrades.Of(200) == "F" && LoadGrades.Of(900) == "F" && LoadGrades.Of(double.NaN) == null, "1.4 load: grades A <5, B <30, C <60, D <200, F 200+ ms");
            var good = Snaps.LoadCheck("good"); var g = good.Result;
            Ok(g != null && good.Progress == 100 && g.Grade == "A" && g.Where == LoadWhere.None && !g.NoLoad && !g.ReusedIdle && g.RiseMs < 5 && Near(g.AvgDownKBps, 6350, 200), "1.4 load: barely moves -> A, no verdict on where (" + (g == null ? "-" : g.Grade + ", +" + g.RiseMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms, " + Math.Round(g.AvgDownKBps) + " KB/s") + ")");
            Ok(g.IdleRouter.S.Sent == 40 && g.IdlePublic.S.Sent == 40 && g.LoadedPublic.S.Sent == 60 && g.LoadedRouter.S.Sent == 60, "1.4 load: 20 s idle and 30 s loaded, twice a second, router and public target");
            var line = Snaps.LoadCheck("line").Result;
            Ok(line.Grade == "C" && line.Where == LoadWhere.Line && line.RiseMs >= 30 && line.RouterRiseMs < 5 && line.Text.Contains("internet line") && line.Title.StartsWith("Grade C: ping rises"), "1.4 load: the router stays quick, the public target rises -> the internet line (" + line.Grade + ", +" + Math.Round(line.RiseMs) + " ms)");
            var home = Snaps.LoadCheck("home").Result;
            Ok(home.Where == LoadWhere.Home && home.RouterRiseMs >= 0.5 * home.RiseMs && home.Text.Contains("Wi-Fi"), "1.4 load: the router itself rises -> at home (the Wi-Fi) (" + home.Grade + ", router +" + Math.Round(home.RouterRiseMs) + " ms of +" + Math.Round(home.RiseMs) + ")");
            var bloat = Snaps.LoadCheck("bloat").Result;
            Ok(bloat.Grade == "F" && !bloat.MostLost && bloat.RiseMs >= 200 && bloat.Where == LoadWhere.Line, "1.4 load: a 200+ ms rise -> F");
            var lossy = Snaps.LoadCheck("lossy").Result;
            Ok(lossy.Grade == "D" && Near(lossy.LoadedPublic.S.LossPct, 20, 0.1) && !double.IsNaN(lossy.LoadedPublic.S.P50) && lossy.Text.Contains("of pings were lost"), "1.4 load: lost pings under load - the median uses the replies, the loss is said (" + lossy.Grade + ")");
            var lost = Snaps.LoadCheck("lost").Result;
            Ok(lost.Grade == "F" && lost.MostLost && lost.Where == LoadWhere.Line && lost.Title == "Grade F: most pings were lost under load", "1.4 load: most pings time out under load -> F, router fine -> the line");
            var none = Snaps.LoadCheck("none").Result;
            Ok(none.NoLoad && none.Grade == null && none.Title == "No download was running, so this can't tell" && LoadClassifier.Short(none) == "no download was running", "1.4 load: low traffic while loaded -> can't tell, no grade");
            // the receive counter can't be read -> no download seen
            var p1 = new FakePinger(); p1.Script["192.168.1.1"] = k => 3; p1.Script["1.1.1.1"] = k => 15;
            var r1 = new LoadCheckRun { Pinger = p1, Traffic = new FakeTraffic { Broken = true }, Fast = true, Router = A("192.168.1.1"), Public = A("1.1.1.1"), IdleSeconds = 2, LoadSeconds = 2 }; r1.Run();
            Ok(r1.Result.NoLoad && double.IsNaN(r1.Result.AvgDownKBps) && r1.Result.Text.Contains("couldn't be read"), "1.4 load: no counter -> can't tell, says why");
            // nothing answers even idle (every ping times out)
            var p2 = new FakePinger();
            var r2 = new LoadCheckRun { Pinger = p2, Traffic = new FakeTraffic { KBpsAt = k => 5000 }, Fast = true, Router = A("192.168.1.1"), Public = A("1.1.1.1"), IdleSeconds = 2, LoadSeconds = 2 }; r2.Run();
            Ok(r2.Result.Grade == null && r2.Result.Title == "Nothing answered when idle" && r2.Progress == 100, "1.4 load: every ping times out -> nothing to compare, no grade");
            // the public target is off: graded on the router, and the queue is at home
            var p3 = new FakePinger(); LoadCheckRun r3 = null; p3.Script["192.168.1.1"] = k => r3.Loaded ? 45 : 3;
            r3 = new LoadCheckRun { Pinger = p3, Traffic = new FakeTraffic { KBpsAt = k => 5000 }, Fast = true, Router = A("192.168.1.1"), IdleSeconds = 2, LoadSeconds = 2 }; r3.Run();
            Ok(r3.Result.Grade == "C" && r3.Result.Where == LoadWhere.Home && Near(r3.Result.RiseMs, 42, 0.01), "1.4 load: no public target -> the router's rise is graded (" + r3.Result.Grade + ")");
            // the idle readings handed in (the quiet window from the always-on pings): no idle pings, straight to the loaded part
            var p4 = new FakePinger(); p4.Script["192.168.1.1"] = k => 4; p4.Script["1.1.1.1"] = k => 40;
            var r4 = new LoadCheckRun { Pinger = p4, Traffic = new FakeTraffic { KBpsAt = k => 3000 }, Fast = true, Router = A("192.168.1.1"), Public = A("1.1.1.1"),
                ReuseRouter = Enumerable.Repeat(3.0, 20).ToList(), ReusePublic = Enumerable.Repeat(16.0, 18).Concat(new[] { double.NaN, double.NaN }).ToList() }; r4.Run();
            Ok(r4.Result.ReusedIdle && p4.Log.Count == 120 && r4.Result.Grade == "B" && Near(r4.Result.RiseMs, 24, 0.01) && r4.Result.Where == LoadWhere.Line && r4.Result.Lines.Any(x => x.StartsWith("Idle readings: the last quiet 20 seconds")), "1.4 load: reused idle readings -> only the 30 loaded seconds are pinged (" + p4.Log.Count + " pings, " + r4.Result.Grade + ")");
            // the direct classifier: the 50% rule between home and the line
            Func<double, double, HopStats> hs = (ms, n) => HopStats.Of("x", "x", A("1.1.1.1"), Enumerable.Repeat(ms, (int)n).ToList());
            var c1 = LoadClassifier.Classify(hs(2, 20), hs(15, 20), hs(22, 20), hs(55, 20), 4000, 5000, 10, false, false);
            var c2 = LoadClassifier.Classify(hs(2, 20), hs(15, 20), hs(19, 20), hs(55, 20), 4000, 5000, 10, false, false);
            Ok(c1.Where == LoadWhere.Home && c2.Where == LoadWhere.Line && c1.Text.Contains("home network"), "1.4 load: router rise 20 of 40 -> home; 17 of 40 -> the line");
            var c3 = LoadClassifier.Classify(hs(2, 20), hs(15, 20), hs(4, 20), hs(55, 20), 4000, 5000, 4000, false, false);
            Ok(c3.BusyIdle && c3.Text.Contains("already downloading"), "1.4 load: a download already running during the idle part is pointed out");
            // the quiet window in the per-second download readings
            var now = new DateTime(2026, 12, 20, 20, 0, 0);
            var quiet = Enumerable.Repeat(50.0, 30).Concat(Enumerable.Repeat(6000.0, 10)).ToArray();
            var end = IdleWindow.Find(quiet, now, 20, LoadGrades.QuietKBps);
            Ok(end.HasValue && end.Value == now.AddSeconds(-10), "1.4 load: the last quiet 20 seconds end where the download started");
            Ok(IdleWindow.Find(Enumerable.Repeat(6000.0, 300).ToArray(), now, 20, 200) == null && IdleWindow.Find(Enumerable.Repeat(50.0, 19).ToArray(), now, 20, 200) == null
                && IdleWindow.Find(Enumerable.Repeat(50.0, 15).Concat(new[] { double.NaN }).Concat(Enumerable.Repeat(50.0, 15)).ToArray(), now, 20, 200) == null, "1.4 load: no quiet window (busy, too short, a missing reading) -> measure idle");
            var samples = Enumerable.Range(0, 60).Select(i => new PingSample { T = now.AddSeconds(-59 + i), Ms = i }).ToList();
            var took = IdleWindow.Take(samples, now.AddSeconds(-10), 20);
            Ok(took.Count == 20 && took.First() == 30 && took.Last() == 49, "1.4 load: the window's pings are taken from the always-on series");
            // from the engine: quiet for a while, then the user's download - the quiet pings are reused, the result goes on the Timeline
            var t = new DateTime(2026, 12, 20, 20, 0, 0); FakeNet net; FakeProcesses procs;
            var fp = FakePinger.Scenario("good");
            var e = NewEngine(out net, out procs, () => t, fp); e.Games.Extra = () => new string[0];
            net.List[0].DownKBps = 40;
            for (int i = 0; i < 40; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); }
            net.List[0].DownKBps = 6000;
            for (int i = 0; i < 6; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); }
            e.FastLoad = true; e.Traffic = new FakeTraffic { KBpsAt = k => 6000 };
            fp.Script["1.1.1.1"] = k => 15 + (e.Load != null && e.Load.Loaded ? 70 : 0) + (k % 3);
            Ok(e.StartLoadCheck(true) && e.Load.Reusing && e.LastLoad != null && e.LastLoad.ReusedIdle && e.LastLoad.Grade == "D" && e.LastLoad.Where == LoadWhere.Line, "1.4 engine: the quiet seconds before the download are reused (" + (e.LastLoad == null ? "-" : e.LastLoad.Grade + ", " + e.LastLoad.Title) + ")");
            Ok(e.Alerts.List().Any(x => x.Kind == EventKinds.Diag && x.Text.StartsWith("Check under load: grade D")) && e.LoadList().Count == 1, "1.4 engine: the result is on the Timeline and in the session's list");
            for (int i = 0; i < 300; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); }
            Ok(e.StartLoadCheck(true) && !e.Load.Reusing && e.LastLoad.BusyIdle && e.LoadList().Count == 2, "1.4 engine: downloading the whole time -> measures idle first and says the download was already running");
            e.Traffic = new FakeTraffic { KBpsAt = k => 10 };
            Ok(e.StartLoadCheck(true) && e.LastLoad.NoLoad && e.Alerts.List().Any(x => x.Text == "Check under load: No download was running, so this can't tell."), "1.4 engine: no download -> says so on the Timeline");
            e.Dispose();
        }

        // ---------------- the game's server from made-up tables
        static void GamePicking()
        {
            var tcp = new List<TcpConn> {
                new TcpConn { Pid = 10, State = 5, Remote = A("198.51.100.77"), RemotePort = 443, Local = A("192.168.1.42") },
                new TcpConn { Pid = 10, State = 5, Remote = A("203.0.113.50"), RemotePort = 7081, Local = A("192.168.1.42") },
                new TcpConn { Pid = 10, State = 5, Remote = A("192.168.1.20"), RemotePort = 9000, Local = A("192.168.1.42") },
                new TcpConn { Pid = 10, State = 5, Remote = A("127.0.0.1"), RemotePort = 5000, Local = A("127.0.0.1") },
                new TcpConn { Pid = 10, State = 2, Remote = A("0.0.0.0"), RemotePort = 0, Local = A("0.0.0.0") },
                new TcpConn { Pid = 99, State = 5, Remote = A("192.0.2.80"), RemotePort = 7000, Local = A("192.168.1.42") } };
            var l = AppBook.GameTargets(new[] { 10 }, tcp, null);
            Ok(l.Count == 2 && l[0].Ip.ToString() == "203.0.113.50" && l[0].How == "tcp" && l[1].How == "web", "game target without the helper: a non-web TCP remote first, HTTPS last");
            Ok(!l.Any(x => x.Ip.ToString().StartsWith("192.168.") || x.Ip.ToString() == "127.0.0.1" || x.Ip.ToString() == "192.0.2.80"), "game target: never LAN, loopback, listening or another app's remotes");
            var web = AppBook.GameTargets(new[] { 10 }, tcp.Where(c => c.RemotePort == 443).ToList(), null);
            Ok(web.Count == 1 && web[0].How == "web" && web[0].Describe().Contains("login"), "game target: only HTTPS -> marked as probably a login / store server");
            var flows = new List<FlowBytes> {
                new FlowBytes { Pid = 10, Udp = true, Remote = A("203.0.113.60"), Port = 7100, In = 50000, Out = 20000 },
                new FlowBytes { Pid = 10, Udp = true, Remote = A("203.0.113.61"), Port = 7100, In = 500, Out = 200 },
                new FlowBytes { Pid = 10, Udp = true, Remote = A("192.0.2.53"), Port = 53, In = 90000, Out = 90000 },
                new FlowBytes { Pid = 10, Udp = true, Remote = A("10.0.0.5"), Port = 7100, In = 900000, Out = 900000 },
                new FlowBytes { Pid = 99, Udp = true, Remote = A("203.0.113.99"), Port = 7100, In = 9000000, Out = 9000000 } };
            l = AppBook.GameTargets(new[] { 10 }, tcp, flows);
            Ok(l[0].Ip.ToString() == "203.0.113.60" && l[0].How == "udp" && l[1].Ip.ToString() == "203.0.113.61", "game target with the helper: the busiest UDP remote first");
            Ok(!l.Any(x => x.Port == 53 || x.Ip.ToString() == "10.0.0.5" || x.Ip.ToString() == "203.0.113.99"), "game target with the helper: DNS, LAN and other apps left out");
            Ok(AppBook.GameTargets(new int[0], tcp, flows).Count == 0, "game target: no game -> none");

            // apps from the fake tables
            var net = FakeNet.Sample();
            var rows = AppBook.Build(net.Tcp(), net.Udp(), pid => { string p; var n = net.ProcessName(pid, out p); return Tuple.Create(n, p); }, null, null, k => k == "valorant-win64-shipping");
            var ff = rows.First(r => r.Key == "firefox");
            Ok(ff.Pids.Count == 2 && ff.Tcp == 6 && ff.RemoteHosts.Count == 6, "apps: firefox's two processes are one row");
            Ok(rows.First(r => r.Key == "svchost").Tcp == 1, "apps: listening sockets aren't counted as connections");
            Ok(rows.First(r => r.IsGame).Name == "VALORANT", "apps: the game is marked and named nicely");
            Ok(AppBook.Sort(rows, AppSorts.Connections)[0].IsGame, "apps: the game sorts first by connections");
            Ok(AppBook.Sort(rows, AppSorts.Name).Select(r => r.Name).SequenceEqual(rows.Select(r => r.Name).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)), "apps: sort by name");
            var frame = new HelperFrame { Seconds = 2, Procs = { new ProcBytes { Pid = 2200, In = 4096000, Out = 2048 }, new ProcBytes { Pid = 2400, In = 2048, Out = 0 }, new ProcBytes { Pid = 2401, In = 2048, Out = 0 } } };
            var totals = new Dictionary<int, long[]> { { 2200, new long[] { 9000000, 5000 } }, { 2400, new long[] { 100, 1 } }, { 2401, new long[] { 50, 1 } } };
            rows = AppBook.Build(net.Tcp(), net.Udp(), pid => { string p; var n = net.ProcessName(pid, out p); return Tuple.Create(n, p); }, frame, totals, null);
            var steam = rows.First(r => r.Key == "steam");
            Ok(Near(steam.DownBps, 2048000, 1) && steam.TotalDown == 9000000 && AppBook.Sort(rows, AppSorts.Down)[0] == steam, "apps with the helper: per-app speed (bytes / frame seconds) and totals, sort by download");
            Ok(rows.First(r => r.Key == "firefox").TotalDown == 150 && Near(rows.First(r => r.Key == "firefox").DownBps, 2048, 1), "apps with the helper: an app's processes add up");
        }

        // ---------------- table and Wi-Fi layouts on hand-made bytes
        static void TablesAndWifi()
        {
            var b = new List<byte>(); b.AddRange(BitConverter.GetBytes(1));
            b.AddRange(BitConverter.GetBytes(5)); b.AddRange(A("192.168.1.42").GetAddressBytes()); b.AddRange(BitConverter.GetBytes((uint)((0xC3 << 8) | 0x50) ));
            b.AddRange(A("203.0.113.50").GetAddressBytes()); b.AddRange(BitConverter.GetBytes((uint)0xBB01)); b.AddRange(BitConverter.GetBytes(4242));   // 443 in network order
            var t = RealNet.ParseTcp4(b.ToArray());
            Ok(t.Count == 1 && t[0].Pid == 4242 && t[0].Remote.ToString() == "203.0.113.50" && t[0].RemotePort == 443 && t[0].LocalPort == 0x50C3 && t[0].Established, "TCP table row (owner PID, ports in network order)" + (t.Count == 1 ? " " + t[0].Pid + " " + t[0].Remote + ":" + t[0].RemotePort + " local " + t[0].LocalPort + " state " + t[0].State : " count " + t.Count));
            var u = new List<byte>(); u.AddRange(BitConverter.GetBytes(1)); u.AddRange(A("0.0.0.0").GetAddressBytes()); u.AddRange(BitConverter.GetBytes((uint)((0x14 << 8) | 0xE9))); u.AddRange(BitConverter.GetBytes(77));
            var ur = RealNet.ParseUdp4(u.ToArray());
            Ok(ur.Count == 1 && ur[0].Pid == 77 && ur[0].LocalPort == 0xE914, "UDP table row (local port only - no remote)");
            Ok(RealNet.ParseTcp4(BitConverter.GetBytes(5)).Count == 0, "a truncated table reads as empty, not garbage");
            var w = new byte[600];
            BitConverter.GetBytes(1).CopyTo(w, 0); BitConverter.GetBytes(9).CopyTo(w, 520); Encoding.UTF8.GetBytes("HomeNet-5").CopyTo(w, 524);
            BitConverter.GetBytes(10).CopyTo(w, 568); BitConverter.GetBytes(81).CopyTo(w, 576); BitConverter.GetBytes(1201000).CopyTo(w, 580); BitConverter.GetBytes(960500).CopyTo(w, 584);
            var wi = new WifiInfo(); RealNet.ParseConnection(w, wi, false);
            Ok(wi.Connected && wi.SignalPct == 81 && Near(wi.RxMbps, 1201, 0.01) && wi.Phy.Contains("Wi-Fi 6") && wi.Ssid == null, "Wi-Fi: signal, PHY, rates - and no network name unless asked");
            var wn = new WifiInfo(); RealNet.ParseConnection(w, wn, true);
            Ok(wn.Ssid == "HomeNet-5", "Wi-Fi: the network name only with 'show network name'");
            Ok(RealNet.Band(5220, 44, null) == "5 GHz" && RealNet.Band(2437, 6, null) == "2.4 GHz" && RealNet.Band(6115, 33, "Wi-Fi 6 (802.11ax)") == "6 GHz" && RealNet.Band(0, 11, null) == "2.4 GHz" && RealNet.Band(0, 149, null) == "5 GHz", "Wi-Fi band from frequency / channel");
            Ok(RealNet.Band(2437, 44, null) == "5 GHz", "Wi-Fi band: a frequency that disagrees with the channel isn't trusted");
            Ok(RealNet.KindOf(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, "HallowNordLynx", "WireGuard Tunnel") == Kinds.Vpn && RealNet.IsHallowVpn("Hallow VPN") && RealNet.KindOf(System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211, "Wi-Fi", "x") == Kinds.WiFi, "adapter kinds (Hallow VPN's adapter names)");
            Ok(Addr.IsPublic(A("203.0.113.5")) && !Addr.IsPublic(A("10.1.2.3")) && !Addr.IsPublic(A("100.64.0.1")) && !Addr.IsPublic(A("224.0.0.251")) && !Addr.IsPublic(A("::1")) && !Addr.IsPublic(A("fe80::1")), "address classes");
            var s = new NetSettings { PublicTarget = "not an ip", CustomTarget = "x", Alerts = "loud", Helper = "always", SpikeMs = 0 }; s.Fix();
            Ok(s.PublicTarget == "1.1.1.1" && s.CustomTarget == null && s.Alerts == AlertModes.All && s.Helper == HelperModes.Off && s.SpikeMs == 80, "settings: bad values fall back (helper stays off)");
        }

        // ---------------- the helper: fake ETW events -> per-process totals; the protocol
        static void HelperParsing()
        {
            var ev = KernelNet.Parse(11, KernelNet.Make(2100, 1400, A("203.0.113.50"), 7081, A("192.168.1.42"), 61234));
            Ok(ev != null && ev.Pid == 2100 && ev.Bytes == 1400 && !ev.Send && !ev.Udp && ev.Remote.ToString() == "203.0.113.50" && ev.RemotePort == 7081, "kernel event 11 (TCPv4 received): pid, size, remote end");
            var e6 = KernelNet.Parse(58, KernelNet.Make(7, 99, A("2001:db8::5"), 3074, A("2001:db8::1"), 50000));
            Ok(e6 != null && e6.Udp && e6.Send && e6.Remote.ToString() == "2001:db8::5" && e6.RemotePort == 3074, "kernel event 58 (UDPv6 sent)");
            Ok(KernelNet.Parse(42, KernelNet.Make(1, 1, A("192.0.2.1"), 1, A("192.0.2.2"), 2)).Udp && KernelNet.Parse(10, KernelNet.Make(1, 1, A("192.0.2.1"), 1, A("192.0.2.2"), 2)).Send, "kernel events 42 / 10");
            Ok(KernelNet.Parse(12, KernelNet.Make(1, 1, A("192.0.2.1"), 1, A("192.0.2.2"), 2)) == null && KernelNet.Parse(10, new byte[10]) == null, "other events and short payloads are ignored");
            var agg = new Aggregator();
            foreach (var e in FakeNet.HelperEvents(new Random(1))) agg.Add(e);
            agg.Add(KernelNet.Parse(10, KernelNet.Make(2100, 500, A("203.0.113.50"), 7081, A("192.168.1.42"), 61234)));
            var t0 = DateTime.UtcNow; var f = agg.Take(t0.AddSeconds(1));
            var steam = f.Procs.First(p => p.Pid == 2200);
            Ok(steam.In == 40 * 64000 && steam.Out == 0, "aggregator: bytes per process (Steam received 2.56 MB)");
            var game = f.Procs.First(p => p.Pid == 2100);
            Ok(game.In + game.Out == FakeNet.HelperEvents(new Random(1)).Where(x => x.Pid == 2100).Sum(x => (long)x.Bytes) + 500, "aggregator: sends and receives both counted");
            Ok(f.Flows.Any(x => x.Pid == 2100 && x.Udp && x.Remote.ToString() == "203.0.113.50"), "aggregator: the game's UDP remote end is kept");
            Ok(agg.Take(t0.AddSeconds(2)).Procs.Count == 0, "aggregator: a frame empties it");
            agg.FlowsPerProc = 2; for (int i = 0; i < 10; i++) agg.Add(new NetEvent { Pid = 5, Bytes = (uint)(i + 1), Udp = true, Remote = A("203.0.113." + i), RemotePort = 1 });
            var f2 = agg.Take(t0.AddSeconds(3));
            Ok(f2.Flows.Count == 2 && f2.Flows[0].Remote.ToString() == "203.0.113.9", "aggregator: only the busiest remote ends per process");
            // protocol round trip
            var lines = HelperProtocol.Lines(f).ToList();
            var rd = new HelperProtocol.Reader(); HelperFrame back = null;
            foreach (var l in new[] { HelperProtocol.Hello("abc") }.Concat(lines)) { var x = rd.Feed(l); if (x != null) back = x; }
            Ok(rd.Hello == "1 abc" && back != null && back.Procs.Count == f.Procs.Count && back.Procs.Sum(p => p.In) == f.Procs.Sum(p => p.In) && back.Flows.Count == f.Flows.Count, "protocol: hello + a frame survive the trip");
            var rd2 = new HelperProtocol.Reader(); HelperFrame junk = null;
            foreach (var l in new[] { "f 1 0 0", "p notanumber 1 2", "p 5 -3 2", "r 5 x 1.2.3.4 1 1 1", "r 5 u not.an.ip 1 1 1", "r 5 u 203.0.113.1 99999 1 1", "rm -rf /", "p 6 10 20", "e" }) { var x = rd2.Feed(l); if (x != null) junk = x; }
            Ok(junk != null && junk.Procs.Count == 1 && junk.Procs[0].Pid == 6 && junk.Flows.Count == 0, "protocol: malformed lines are dropped, never trusted");
            Ok(rd2.Feed("err Windows refused") == null && rd2.Error == "Windows refused", "protocol: the helper's error words");
            Ok(HelperProtocol.ValidPipe("HallowNet.Helper.abcdef0123456789abcdef01") && !HelperProtocol.ValidPipe("HallowFamily.Net.x") && !HelperProtocol.ValidPipe("HallowNet.Helper.a b") && HelperProtocol.ValidToken(HelperProtocol.NewToken()) && !HelperProtocol.ValidToken("ABC"), "helper arguments are checked strictly");
            Ok(HelperMain.Run(new[] { "--helper", "bad name", "x", "1" }) == 2 && HelperMain.Run(new[] { "--helper" }) == 2, "the helper refuses bad arguments (and starts nothing)");
            // ETW layouts the helper relies on (checked against Windows' headers, and with --etl-check on real .etl files)
            Ok(EtwSession.PropsSize == 120 && EtwSession.LogfileSize == 448 && EtwSession.CallbackAt == 424 && EtwSession.RecDataAt == 96 && IntPtr.Size == 8, "ETW struct offsets (x64)");
            var props = EtwSession.MakeProps("HallowNet-PerApp");
            try
            {
                Ok(System.Runtime.InteropServices.Marshal.ReadInt32(props, 0) == EtwSession.PropsTotal && System.Runtime.InteropServices.Marshal.ReadInt32(props, 64) == 0x100 && System.Runtime.InteropServices.Marshal.ReadInt32(props, 116) == 120 &&
                    System.Runtime.InteropServices.Marshal.PtrToStringUni(props + 120) == "HallowNet-PerApp", "ETW session properties: size, real-time mode, name offset (built, never started here)");
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(props); }
        }

        static void HelperPipe()
        {
            // the pipe's security: exactly this user (allow) and the network (deny), nothing inherited
            var sec = HelperHost.Security();
            var rules = sec.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
            var me = WindowsIdentity.GetCurrent().User;
            Ok(rules.Count == 2 && rules.Any(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference.Equals(me) && r.PipeAccessRights.HasFlag(PipeAccessRights.FullControl))
                && rules.Any(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.NetworkSid, null))), "helper pipe ACL: only the current user, network denied");
            Ok(sec.AreAccessRulesProtected && !rules.Any(r => r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.WorldSid, null)) || r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null))), "helper pipe ACL: no Everyone / Users, no inherited entries");

            // end to end: Hallow Net's side + the helper's loop in-process, made-up events over a real pipe (nothing elevates)
            var host = new HelperHost { TestMode = true };
            var src = new FakeEventSource { EverySecond = () => FakeNet.HelperEvents(new Random(2)) };
            Thread helper = null; string seenArgs = null;
            host.Launch = (exe, a) =>
            {
                seenArgs = a; var p = a.Split(' ');
                helper = new Thread(() => HelperMain.Serve(p[1], p[2], src, () => true, DateTime.UtcNow.AddMinutes(1))) { IsBackground = true }; helper.Start();
                return null;
            };
            Ok(host.Start("HallowNet.exe") == null, "helper: starts (test mode, in-process)");
            Ok(seenArgs.Contains("--fake-etw") && seenArgs.StartsWith("--helper HallowNet.Helper.") && seenArgs.Contains(" " + Process.GetCurrentProcess().Id), "helper: test mode passes --fake-etw (never runas)");
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until && host.Frames < 2) Thread.Sleep(100);
            Ok(host.State == HelperStates.On && host.Frames >= 2, "helper: frames arrive over the pipe (" + host.Frames + ")");
            long[] st; lock (host.Totals) host.Totals.TryGetValue(2200, out st);
            Ok(st != null && st[0] >= 64000 * 40, "helper: per-process session totals add up (Steam " + (st == null ? 0 : st[0]) + " bytes)");
            host.Stop();
            Ok(helper.Join(4000), "helper: 'stop' ends the helper's loop");
            Ok(host.State == HelperStates.Off, "helper: off after stop");
            // something else answering with the wrong token is refused
            var h2 = new HelperHost { TestMode = true }; Thread fake = null;
            h2.Launch = (exe, a) => { var p = a.Split(' '); fake = new Thread(() => HelperMain.Serve(p[1], "0000000000000000000000000000000f", src, () => true, DateTime.UtcNow.AddSeconds(5))) { IsBackground = true }; fake.Start(); return null; };
            h2.Start("x"); until = DateTime.UtcNow.AddSeconds(6);
            while (DateTime.UtcNow < until && h2.State != HelperStates.Failed) Thread.Sleep(100);
            Ok(h2.State == HelperStates.Failed && h2.Problem.Contains("Something else"), "helper: a wrong token is refused");
            if (fake != null) fake.Join(3000);
            // the helper stops when Hallow Net is gone
            var h3 = new HelperHost { TestMode = true }; Thread t3 = null; bool alive = true;
            h3.Launch = (exe, a) => { var p = a.Split(' '); t3 = new Thread(() => HelperMain.Serve(p[1], p[2], new FakeEventSource(), () => alive, DateTime.UtcNow.AddMinutes(1))) { IsBackground = true }; t3.Start(); return null; };
            h3.Start("x"); until = DateTime.UtcNow.AddSeconds(5); while (DateTime.UtcNow < until && h3.State != HelperStates.On) Thread.Sleep(50);
            alive = false;
            Ok(t3.Join(4000), "helper: exits when Hallow Net's process is gone");
            h3.Stop();
            // a "no" at the UAC prompt
            var h4 = new HelperHost { Launch = (e, a) => "declined" };
            h4.Start("x");
            Ok(h4.State == HelperStates.Declined && h4.Problem.Contains("said no"), "helper: no at the Windows prompt -> stays off, says why");
        }

        // ---------------- alerts wait for the game
        static void AlertQueue()
        {
            var now = new DateTime(2026, 11, 28, 20, 0, 0); string mode = AlertModes.All;
            var a = new AlertCenter { Now = () => now, Mode = () => mode };
            var shown = new List<string>(); a.Toast = (t, x) => shown.Add(t + " | " + x);
            a.Raise(EventKinds.Spike, "Ping spike: 200 ms", true, true);
            a.Raise(EventKinds.Loss, "Losing 6%", true, true);
            a.Raise(EventKinds.Download, "Steam big download", true, true);
            a.Raise(EventKinds.Switch, "switched", false, true);
            Ok(shown.Count == 0 && a.Pending == 3 && a.List().Count == 4, "alerts: nothing pops up during a game; all on the timeline");
            a.GameEnded("VALORANT");
            Ok(shown.Count == 1 && shown[0].StartsWith("While you played VALORANT") && shown[0].Contains("1 ping spike") && shown[0].Contains("1 big download") && a.Pending == 0, "alerts: one summary when the game ends");
            a.GameEnded("VALORANT");
            Ok(shown.Count == 1, "alerts: no empty summary");
            a.Raise(EventKinds.Loss, "Losing 8%", true, false);
            Ok(shown.Count == 2 && shown[1].StartsWith("Losing packets"), "alerts: outside games a toast right away");
            now = now.AddMinutes(1); a.Raise(EventKinds.Loss, "Losing 9%", true, false);
            Ok(shown.Count == 2, "alerts: the same kind again within 5 minutes stays quiet");
            a.Raise(EventKinds.Spike, "spike", false, false);
            Ok(shown.Count == 2, "alerts: spikes outside games are timeline only");
            mode = AlertModes.AfterGames; now = now.AddMinutes(10); a.Raise(EventKinds.Offline, "No connection", true, false);
            Ok(shown.Count == 2, "alerts: 'only after games' -> no toast outside games");
            a.Raise(EventKinds.Spike, "s", true, true); a.GameEnded(null);
            Ok(shown.Count == 3 && shown[2].StartsWith("While you were in full screen |"), "alerts: 'only after games' still sums up the game");
            mode = AlertModes.None; a.Raise(EventKinds.Loss, "x", true, true); a.Raise(EventKinds.Offline, "y", true, false); a.GameEnded("G");
            Ok(shown.Count == 3 && a.List().Any(e => e.Text == "x"), "alerts: 'no alerts at all' -> no toasts, the timeline still records");
            var f = Path.Combine(Dir, "timeline.csv"); madeFiles.Add(f);
            a.Save(f); var b = new AlertCenter { Now = () => now }; b.Load(f);
            Ok(b.List().Count == a.List().Count && b.List().Any(e => e.DuringGame && e.Kind == EventKinds.Download), "timeline: saved and loaded (24 h)");
            var old = new AlertCenter { Now = () => now.AddHours(30) }; old.Load(f);
            Ok(old.List().Count == 0, "timeline: older than 24 hours is dropped");
        }

        // ---------------- history roll-up
        static void HistoryRollup()
        {
            var h = new HistoryBook(); var t = new DateTime(2026, 11, 28, 18, 0, 0, DateTimeKind.Utc);
            for (int s = 0; s < 60; s++) h.AddSecond(t.AddSeconds(s), s == 59 ? double.NaN : 10 + s % 10, 100, 10, false);
            for (int s = 60; s < 120; s++) h.AddSecond(t.AddSeconds(s), null, 300, 30, s > 100);
            h.AddSecond(t.AddSeconds(120), 20, 0, 0, false);
            var l = h.List();
            Ok(l.Count == 2, "history: one row per finished minute");
            Ok(l[0].PingP95 == 19 && Near(l[0].LossPct, 100.0 / 60, 1e-9) && Near(l[0].DownKBps, 100, 1e-9) && !l[0].Gaming, "history: p95, loss and average speed per minute");
            Ok(double.IsNaN(l[1].PingP95) && double.IsNaN(l[1].LossPct) && Near(l[1].DownKBps, 300, 1e-9) && l[1].Gaming, "history: a minute without pings has no ping numbers; gaming if any second was");
            h.Flush(); Ok(h.List().Count == 3, "history: flush rolls up the current minute");
            for (int m = 0; m < 1500; m++) h.AddSecond(t.AddMinutes(3 + m), 15, 1, 1, false);
            l = h.List();
            Ok(l.Count <= HistoryBook.KeepMinutes && l[0].Minute > HistoryBook.MinuteOf(t), "history: only the last 24 hours are kept");
            var f = Paths.HistoryFile; madeFiles.Add(f); madeFiles.Add(f + ".tmp");
            h.Save(f); var back = new HistoryBook(); back.Load(f, t.AddMinutes(1502));
            Ok(back.List().Count == h.List().Count && Near(back.List().Last().PingP95, 15, 0.01), "history: saved and loaded");
            var text = File.ReadAllText(f);
            Ok(!Regex.IsMatch(text, @"\d+\.\d+\.\d+\.\d+") && text.StartsWith("minute,ping_p95_ms"), "history file: numbers only, no addresses");
        }

        // ---------------- 1.2: ping history per game
        static void GameHistory()
        {
            var b = new GameHistoryBook(); var t = new DateTime(2026, 11, 28, 20, 0, 0, DateTimeKind.Utc);
            for (int s = 0; s < 180; s++) b.Second(t.AddSeconds(s), "game1", "Game One", SessionTargets.Server, new[] { new PingSample { T = t.AddSeconds(s), Ms = s == 90 ? 200 : s == 100 || s == 101 ? double.NaN : 30 + s % 3, Spike = s == 90 } });
            Ok(b.Current != null && b.Current.Name == "Game One" && b.List().Count == 0, "games: recording while the game runs, nothing listed yet");
            var d = b.End(t.AddSeconds(180));
            Ok(d != null && b.List().Count == 1 && d.Sent == 180 && d.Lost == 2 && d.Spikes == 1 && Near(d.LossPct, 100.0 * 2 / 180, 1e-9), "games: pings, losses and spikes per session");
            Ok(d.WorstMs == 200 && d.WorstAt == t.AddSeconds(90) && d.P50 == 31 && Near(d.AvgMs, 5687.0 / 178, 1e-9) && d.P95 == 32, "games: average, p50, p95 and the worst reply with its time");
            Ok(d.MinuteP95.Count == 3 && d.MinuteP95.All(x => x == 32) && d.Target == SessionTargets.Server && d.Length.TotalSeconds == 179, "games: the p95 of every minute, the target, the length");
            Ok(b.End(t.AddSeconds(200)) == null && b.List().Count == 1, "games: ending twice adds nothing");
            for (int s = 0; s < 20; s++) b.Second(t.AddHours(1).AddSeconds(s), "game1", "Game One", SessionTargets.Server, new[] { new PingSample { Ms = 30 } });
            Ok(b.End(t.AddHours(1).AddSeconds(20)) == null && b.List().Count == 1, "games: a session under 30 pings is dropped");
            // no server at first: the public target stands in, and is dropped once the server answers
            var t2 = t.AddHours(2);
            for (int s = 0; s < 10; s++) b.Second(t2.AddSeconds(s), "game2", "Game Two", SessionTargets.Public, new[] { new PingSample { Ms = 15 } });
            for (int s = 10; s < 70; s++) b.Second(t2.AddSeconds(s), "game2", "Game Two", SessionTargets.Server, new[] { new PingSample { Ms = 50 } });
            for (int s = 70; s < 75; s++) b.Second(t2.AddSeconds(s), "game2", "Game Two", SessionTargets.Public, new[] { new PingSample { Ms = 15 } });
            d = b.End(t2.AddSeconds(75));
            Ok(d != null && d.Sent == 60 && d.P50 == 50 && d.Target == SessionTargets.Server && d.Start == t2, "games: the server replaces the public stand-in and the two are never mixed");
            var t3 = t.AddHours(3);
            for (int s = 0; s < 40; s++) b.Second(t3.AddSeconds(s), "game3", null, SessionTargets.Public, new[] { new PingSample { Ms = 20 } });
            b.Second(t3.AddSeconds(41), "game1", "Game One", SessionTargets.Server, null);
            var g3 = b.List().LastOrDefault(x => x.Key == "game3");
            Ok(g3 != null && g3.Target == SessionTargets.Public && g3.Name == "Game3" && b.Current != null && b.Current.Key == "game1", "games: a server that never answered -> public target; switching games ends the session");
            b.Second(t3.AddMinutes(30), "game1", "Game One", SessionTargets.Server, new[] { new PingSample { Ms = 30 } });
            Ok(b.Current.Start == t3.AddMinutes(30), "games: a long gap (the PC slept) starts a new session");
            b.End(t3.AddMinutes(30));
            // summaries
            var sum = b.Summaries();
            Ok(sum.Count == 3 && sum[0].Key == "game3" && sum.First(x => x.Key == "game1").Sessions == 1 && sum.First(x => x.Key == "game2").Worst != null, "games: one summary per game, latest played first");
            var x2 = new GameSession { Key = "game1", Name = "Game One", Start = t.AddDays(1), End = t.AddDays(1).AddMinutes(2), Sent = 120, Lost = 0, AvgMs = 60, P50 = 60, P95 = 80, MinuteP95 = new List<double> { 70, 90 } };
            b.Sessions.Add(x2);
            var g1 = b.Summaries().First(x => x.Key == "game1");
            Ok(g1.Sessions == 2 && Near(g1.AvgMs, (5687.0 + 60 * 120) / (178 + 120), 1e-9) && g1.Worst == x2 && g1.P95 == 32 && Near(g1.LossPct, 100.0 * 2 / 300, 1e-9), "games: averages weighted by replies, the worst session, overall loss");
            var wm = GameHistoryBook.WorstMinutes(b.Of("game1"), 2);
            Ok(wm.Count == 2 && wm[0].P95 == 90 && wm[0].At == x2.Start.AddMinutes(1) && wm[1].P95 == 70, "games: the worst minutes, worst first");
            var hours = new double[24]; for (int h = 0; h < 24; h++) hours[h] = double.NaN; hours[18] = 30; hours[19] = 34; hours[20] = 50; hours[21] = 48; hours[22] = 30;
            double avg; Ok(GameHistoryBook.WorstHours(hours, out avg) == "20:00-22:00" && avg == 49, "games: the worst hours of the day (" + GameHistoryBook.WorstHours(hours, out avg) + ")");
            var bh = GameHistoryBook.ByHour(new[] { new GameSession { Start = new DateTime(2026, 11, 28, 20, 58, 0, DateTimeKind.Utc), MinuteP95 = new List<double> { 10, 20, 30, 40, 50, double.NaN } } }, x => x);
            Ok(double.IsNaN(bh[20]) && bh[21] == 40 && double.IsNaN(bh[5]), "games: average p95 per hour of the day (hours under 3 minutes left out)");
            Ok(GameHistoryBook.Duration(45) == "45 min" && GameHistoryBook.Duration(130) == "2 h 10 min" && GameHistoryBook.Duration(120) == "2 h", "games: durations in words");
            // games.csv
            var f = Paths.GamesFile; madeFiles.Add(f); madeFiles.Add(f + ".tmp");
            b.Sessions.Add(new GameSession { Key = "evil", Name = "A, \"B\";\nC", Start = t.AddDays(2), End = t.AddDays(2).AddMinutes(1), Sent = 60 });
            b.Save(f);
            var back = new GameHistoryBook(); back.Load(f, t.AddDays(3));
            var text = File.ReadAllText(f);
            Ok(back.List().Count == b.List().Count && back.Of("game1").Last().MinuteP95.SequenceEqual(new List<double> { 70, 90 }) && back.Of("game1").First().WorstAt == t.AddSeconds(90) && back.Of("game2")[0].Target == SessionTargets.Server, "games.csv: saved and loaded (sessions, minutes, worst time, target)");
            Ok(text.StartsWith(GameHistoryBook.Header) && !Regex.IsMatch(text, @"\d+\.\d+\.\d+\.\d+") && text.Split('\n').Where(l => l.Length > 0).All(l => l.Split(',').Length == 15), "games.csv: one clean line per session, no addresses");
            var old = new GameHistoryBook(); old.Load(f, t.AddDays(GameHistoryBook.KeepDays + 10));
            Ok(old.List().Count == 0, "games.csv: sessions older than " + GameHistoryBook.KeepDays + " days are dropped");
            // clear asks first in the window; here: clear and undo
            int n = b.List().Count;
            Ok(b.Clear() == n && b.List().Count == 0 && b.CanUndo && b.Undo() && b.List().Count == n && !b.CanUndo, "games: clear can be undone");
            // switched off: nothing recorded
            FakeNet net; FakeProcesses procs; var tt = new DateTime(2026, 11, 28, 21, 0, 0);
            var e = NewEngine(out net, out procs, () => tt, FakePinger.Scenario("good")); e.S.KeepGameHistory = false;
            e.Games.Extra = () => new[] { "valorant-win64-shipping" };
            for (int i = 0; i < 60; i++) { tt = tt.AddSeconds(1); net.Advance(1); e.Pings.ProbeAll(); e.Tick(); }
            Ok(e.GameBook.Current == null && e.GameBook.List().Count == 0, "games: \"Keep a ping history per game\" off -> nothing recorded");
            e.Dispose();
        }

        // ---------------- 1.2: upload limits (Windows QoS policies through UAC - never run here: a fake runner records the scripts)
        static void UploadLimits()
        {
            string why;
            Ok(QosLimits.ExeFor(@"C:\Users\Alex\AppData\Local\Microsoft\OneDrive\OneDrive.exe", "onedrive", out why) == "OneDrive.exe" && why == null, "limits: the exe name a policy matches");
            Ok(QosLimits.ExeFor(null, "system", out why) == null && why != null, "limits: no path -> can't be limited (says why)");
            Ok(QosLimits.ExeFor(@"C:\Windows\System32\svchost.exe", "svchost", out why) == null && why.Contains("Windows"), "limits: Windows' own processes are never limited");
            Ok(QosLimits.ExeFor(@"C:\x\a';calc.exe", "a", out why) == null && QosLimits.ExeFor(@"C:\x\b$(x).exe", "b", out why) == null && !QosLimits.Valid("x\".exe"), "limits: odd file names are refused (no way into the command)");
            var add = QosLimits.AddScript("OneDrive.exe", 1024);
            Ok(add.Contains("New-NetQosPolicy -Name 'Hallow Net - OneDrive.exe' -AppPathNameMatchCondition 'OneDrive.exe' -ThrottleRateActionBitsPerSecond 8388608 -PolicyStore ActiveStore") && add.Contains("exit 0") && add.Contains("Remove-NetQosPolicy"), "limits: the add script (ActiveStore, 1 MB/s = 8388608 bit/s, replaces an older one)");
            var rm = QosLimits.RemoveScript(new[] { "OneDrive.exe", "svchost.exe" });
            Ok(rm.Contains("Remove-NetQosPolicy -Name 'Hallow Net - OneDrive.exe' -PolicyStore ActiveStore") && !rm.Contains("svchost") && !rm.Contains("New-NetQosPolicy"), "limits: the remove script touches only Hallow Net's own policies");
            bool threw = false; try { QosLimits.AddScript("svchost.exe", 100); } catch (ArgumentException) { threw = true; }
            Ok(threw, "limits: an invalid exe never becomes a script");
            // old settings files load with safe defaults
            var sf = Path.Combine(Dir, "settings.json"); madeFiles.Add(sf); madeFiles.Add(sf + ".tmp");
            File.WriteAllText(sf, "{\"PublicOn\":true,\"PublicTarget\":\"1.1.1.1\",\"Alerts\":\"after\",\"Look\":\"dark\"}");
            var s1 = NetSettings.Load();
            Ok(s1.KeepGameHistory && s1.Limits != null && s1.Limits.Count == 0 && s1.Alerts == AlertModes.AfterGames, "settings: a 1.1 settings file loads (per-game history on, no limits)");
            File.WriteAllText(sf, "{\"Limits\":[{\"Exe\":\"svchost.exe\",\"KBps\":100},{\"Exe\":\"OBS64.exe\",\"KBps\":512},null,{\"Exe\":\"x.exe\",\"KBps\":0}]}");
            var s2 = NetSettings.Load();
            Ok(s2.Limits.Count == 1 && s2.Limits[0].Exe == "OBS64.exe", "settings: broken or unsafe limits are dropped on load");
            File.Delete(sf);
            // the controller in test mode: a fake runner, never runas
            var c = new Controller(false);
            var fake = c.Elevated as FakeElevated;
            Ok(fake != null, "limits: test mode never elevates (fake runner)");
            var bootNow = new DateTime(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc); var oldBoot = QosLimits.BootTime; QosLimits.BootTime = () => bootNow;
            string res = "unset";
            c.SetLimit("OneDrive.exe", "OneDrive", 1024, r => res = r);
            Ok(res == null && c.S.Limits.Count == 1 && c.S.Limits[0].KBps == 1024 && fake.Scripts.Count == 1 && fake.Scripts[0].Contains("New-NetQosPolicy") && c.E.Alerts.List().Any(x => x.Text.StartsWith("Upload limit for OneDrive")), "limits: added after Windows said yes, remembered, on the Timeline");
            c.SetLimit("OneDrive.exe", "OneDrive", 512, null);
            Ok(c.S.Limits.Count == 1 && c.S.Limits[0].KBps == 512 && c.LimitOf("onedrive.EXE") != null, "limits: changing replaces the old one");
            fake.Answer = 1223; c.SetLimit("OneDrive.exe", "OneDrive", 0, r => res = r);
            Ok(res == "declined" && c.S.Limits.Count == 1 && c.LimitProblem.Contains("said no"), "limits: you said no at the prompt -> nothing changes, and it says so");
            fake.Answer = 1; c.SetLimit("OBS64.exe", "OBS", 2048, r => res = r);
            Ok(res != null && c.S.Limits.Count == 1 && c.LimitProblem.StartsWith("Nothing was changed"), "limits: Windows refused -> nothing remembered");
            fake.Answer = 0; c.SetLimit("OBS64.exe", "OBS", 2048, null);
            c.RemoveAllLimits(r => res = r);
            Ok(res == null && c.S.Limits.Count == 0 && fake.Scripts.Last().Contains("OneDrive.exe") && fake.Scripts.Last().Contains("OBS64.exe"), "limits: remove all, in one Windows prompt");
            c.SetLimit("OneDrive.exe", "OneDrive", 1024, null);
            QosLimits.BootTime = () => bootNow.AddHours(5);   // Windows restarted
            c.ForgetEndedLimits();
            Ok(c.S.Limits.Count == 0 && c.E.Alerts.List().Any(x => x.Text.StartsWith("Upload limits ended with the Windows restart")), "limits: forgotten after a restart (ActiveStore policies end with it)");
            QosLimits.BootTime = oldBoot;
            var snap = new Controller(true); int before = ((FakeElevated)snap.Elevated).Scripts.Count;
            snap.SetLimit("OneDrive.exe", "OneDrive", 1024, r => res = r);
            Ok(res == "not now" && ((FakeElevated)snap.Elevated).Scripts.Count == before && snap.S.Limits.Count == 0, "limits: --snap never runs anything");
            c.StopForTests(); snap.StopForTests(); Family.Stopping = false;
            if (File.Exists(sf)) File.Delete(sf);
        }

        // ---------------- 1.2: the connection report never carries addresses or names
        static void ReportScrub()
        {
            var secrets = new[] { "Alex-PC", "Made-up network", "Alex" };
            var dirty = "ip 1.1.1.1 and 203.0.113.50:443, v6 2606:4700:4700::1111 and fe80::1%12, mac AA-BB-CC-DD-EE-FF / aa:bb:cc:dd:ee:ff, mail me@example.com, C:\\Users\\Alex\\x.txt, pc ALEX-pc, ssid made-up NETWORK, user alex.";
            var clean = ConnectionReport.Scrub(dirty, secrets);
            Ok(!Regex.IsMatch(clean, @"\d+\.\d+\.\d+\.\d+") && !clean.Contains("2606") && !clean.Contains("fe80") && !clean.ToLowerInvariant().Contains("aa-bb") && !clean.Contains("aa:bb") && !clean.Contains("@") && !clean.ToLowerInvariant().Contains("alex") && !clean.ToLowerInvariant().Contains("made-up"), "report: addresses, MACs, e-mail, user folders and names are scrubbed (" + clean + ")");
            Ok(Updater.Show(new Version(1, 4)) == "1.4" && Updater.Show(new Version(1, 4, 1)) == "1.4.1" && Updater.Show(new Version(1, 4, 0)) == "1.4", "updates: patch versions show as 1.4.1, others as 1.4");
            var keep = "At 21:40 on 2026-11-27: Wi-Fi 6 (802.11ax), 5 GHz, channel 44, Hallow Net 1.2, p95 38 ms, loss 0.2%.";
            Ok(ConnectionReport.Scrub(keep, secrets) == keep, "report: times, dates, versions and numbers are kept");
        }

        // ---------------- 1.2: the new screens draw, and the report from made-up data is clean
        static void NewPages()
        {
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                var c = Snaps.Seeded(); var mw = new MainWindow(c);
                Func<List<string>> draw = () =>
                {
                    var content = (UIElement)mw.Content; mw.Content = null; var host = new System.Windows.Controls.Border { Width = 900, Child = content };
                    host.Measure(new Size(900, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
                    var tx = Texts(host); mw.Content = host.Child; host.Child = null; return tx;
                };
                mw.Go("games"); var g = draw();
                Ok(mw.Page == "history" && mw.HistoryView == "games" && g.Contains("Per game") && g.Contains("VALORANT") && g.Contains("Counter-Strike 2") && g.Contains("WORST SESSION") && !g.Any(x => x.StartsWith("Couldn't draw")), "1.2: History > Per game lists every game (" + (light ? "light" : "dark") + ")");
                mw.HistoryGame = "valorant-win64-shipping"; mw.Refresh(); g = draw();
                Ok(g.Contains("WORST TIMES") && g.Contains("THE WORST MINUTES") && g.Contains("SESSIONS") && g.Contains("worst time of day".ToUpperInvariant()) && !g.Any(x => x.StartsWith("Couldn't draw")), "1.2: a game's sessions, averages and worst times (" + (light ? "light" : "dark") + ")");
                mw.Go("report"); g = draw();
                var rep = mw.ReportText;
                Ok(g.Contains("THE REPORT") && g.Contains("Save as a text file...") && rep.Contains("PING PER GAME") && rep.Contains("VALORANT: 10 sessions"), "1.2: the report page shows the whole report first (" + (light ? "light" : "dark") + ")");
                c.S.ShowNetworkName = true; c.E.Wifi = c.E.Net.Wifi(c.E.Physical, true); var r2 = c.Report();
                Ok(!Regex.IsMatch(r2, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}") && !r2.Contains("Made-up network") && !r2.Contains("192.168") && !r2.Contains("203.0.113") && (Environment.UserName.Length < 3 || !r2.ToLowerInvariant().Contains(Environment.UserName.ToLowerInvariant())) && !r2.ToLowerInvariant().Contains(Environment.MachineName.ToLowerInvariant()) && !r2.Contains("Alex"), "1.2: the report has no IPs, Wi-Fi name, user or PC name - even with the name shown");
                mw.Go("settings"); g = draw();
                Ok(g.Contains("UPLOAD LIMITS PER APP") && g.Any(x => x.StartsWith("OneDrive - at most 1.0 MB/s up")) && g.Contains("Keep a ping history per game"), "1.2: Settings shows the upload limits and the per-game history switch");
                mw.Go("apps"); mw.AppDetail = "onedrive"; mw.Refresh(); g = draw();
                Ok(g.Contains("Upload limit: 1.0 MB/s"), "1.2: an app with a limit says so on its page");
                mw.AppDetail = "svchost"; mw.Refresh(); g = draw();
                Ok(g.Contains("Limit uploads..."), "1.2: the limit button is on every app (greyed for Windows' own)");
                var dlg = LimitDialog.Build("OneDrive", "OneDrive.exe", 0, k => { }); var dt = Texts((DependencyObject)dlg.Content);
                Ok(dt.Any(x => x.StartsWith("Uploads only")) && dt.Any(x => x.Contains("-PolicyStore ActiveStore")) && dt.Any(x => x.Contains("restarts")), "1.2: the limit dialog explains uploads-only, admin, undo and shows the command");
                dlg.Close();
                mw.CloseForReal(); c.E.Dispose();
            }
            var cc = new Controller(true);
            Ok(cc.Command("open nowhere").Contains("games") && cc.Command("open nowhere").Contains("report"), "pipe: open knows games and report");
            cc.StopForTests(); Family.Stopping = false;
        }

        // ---------------- Hallow VPN / Torrents status.json
        static void SiblingsRead()
        {
            var vd = Path.Combine(Dir, "siblings"); var v = Path.Combine(vd, "HallowVPN"); var tr = Path.Combine(vd, "HallowTorrents");
            Directory.CreateDirectory(v); Directory.CreateDirectory(tr); madeDirs.Add(vd); madeDirs.Add(v); madeDirs.Add(tr);
            var vf = Path.Combine(v, "status.json"); var tf = Path.Combine(tr, "status.json"); madeFiles.Add(vf); madeFiles.Add(tf);
            Ok(!Siblings.Vpn().Running && !Siblings.Torrents().Running, "siblings: no status.json -> not running");
            var now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            File.WriteAllText(vf, "{\"app\":\"VPN\",\"updated\":\"" + now + "\",\"running\":true,\"connected\":true,\"protocol\":\"NordLynx\",\"server\":\"uk2187\"}");
            File.WriteAllText(tf, "{\"app\":\"Torrents\",\"updated\":\"" + now + "\",\"running\":true,\"downKBps\":1234.5,\"upKBps\":321,\"active\":2}");
            var vs = Siblings.Vpn(); var ts = Siblings.Torrents();
            Ok(vs.Running && vs.Connected && vs.Protocol == "NordLynx" && vs.Server == "uk2187", "siblings: Hallow VPN connected, protocol, server");
            Ok(ts.Running && Near(ts.DownKBps, 1234.5, 1e-9) && Near(ts.UpKBps, 321, 1e-9) && ts.Active == 2, "siblings: Hallow Torrents speeds");
            File.WriteAllText(vf, "{\"updated\":\"2020-01-01T00:00:00\",\"running\":true,\"connected\":true}");
            Ok(!Siblings.Vpn().Running, "siblings: a stale status.json counts as not running");
            File.WriteAllText(tf, "{\"updated\":\"" + now + "\",\"running\":false,\"downKBps\":5}");
            Ok(!Siblings.Torrents().Running, "siblings: running false");
            File.WriteAllText(tf, "not json");
            Ok(!Siblings.Torrents().Running, "siblings: a broken file is ignored");
        }

        // ---------------- the engine on the fake network with a fake clock
        static Engine NewEngine(out FakeNet net, out FakeProcesses procs, Func<DateTime> clock, FakePinger p)
        {
            net = FakeNet.Sample(); net.Auto = false; procs = new FakeProcesses();
            foreach (var kv in net.Procs) procs.Procs.Add(new ProcInfo { Pid = kv.Key, Name = kv.Value.Item1.ToLowerInvariant(), Path = kv.Value.Item2 });
            var s = new NetSettings(); s.Fix();
            var e = new Engine(s, net, p, procs) { Now = clock, FullScreenNow = () => false, VpnSource = () => new VpnState(), TorrentsSource = () => new TorrentsState() };
            return e;
        }
        static void EngineRun()
        {
            var t = new DateTime(2026, 11, 28, 21, 0, 0); FakeNet net; FakeProcesses procs;
            var e = NewEngine(out net, out procs, () => t, FakePinger.Scenario("spiky"));
            var shown = new List<string>(); e.Alerts.Toast = (a, b) => shown.Add(a);
            e.Games.Extra = () => new string[0];
            for (int i = 0; i < 3; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); }
            Ok(e.Active != null && e.Active.Kind == Kinds.WiFi && e.Physical == e.Active, "engine: the public-facing adapter (Wi-Fi)");
            Ok(Near(e.Rates.ActiveDownKBps, 420, 1), "engine: live download speed");
            Ok(e.Pings.Get(TargetKeys.Router).Target.ToString() == "192.168.1.1" && e.Pings.Get(TargetKeys.Public).Target.ToString() == "1.1.1.1" && e.Pings.Get(TargetKeys.Dns) != null, "engine: router, DNS and public targets");
            Ok(e.Pings.Get(TargetKeys.Game) == null && e.MainKey == TargetKeys.Public, "engine: no game -> no game target; public is the main one");
            e.S.PublicOn = false; e.UpdateTargets();
            Ok(e.Pings.Get(TargetKeys.Public) == null && e.MainKey == TargetKeys.Router, "engine: public target off -> not pinged");
            e.S.PublicOn = true;
            // a game starts: found by name, its server from the TCP table (no helper)
            e.Games.Extra = () => new[] { "valorant-win64-shipping" };
            for (int i = 0; i < 6; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); }
            Ok(e.GameKey == "valorant-win64-shipping" && e.Gaming && e.GameName == "VALORANT", "engine: the game is detected (" + e.GameName + ")");
            Ok(e.GameTarget != null && e.GameTarget.Ip.ToString() == "203.0.113.50" && e.GameTarget.How == "tcp", "engine: the game's server from its TCP connections");
            Ok(e.Pings.Get(TargetKeys.Game) != null && e.Pings.Get(TargetKeys.Game).Label == "VALORANT's server", "engine: the game's server is pinged");
            // play for a while: the scripted spikes and loss land on the timeline, nothing pops up
            for (int i = 0; i < 200; i++) { t = t.AddSeconds(1); net.Advance(1); e.Pings.ProbeAll(); e.Tick(); }
            Ok(e.MainKey == TargetKeys.Game, "engine: the game's server is the main target while it answers");
            var spikes = e.Alerts.List().Where(x => x.Kind == EventKinds.Spike).ToList();
            Ok(spikes.Count >= 1 && spikes.All(x => x.DuringGame) && shown.Count == 0, "engine: spikes during the game -> timeline only (" + spikes.Count + ")");
            // a big download while gaming (adapter level, no helper)
            net.List[0].DownKBps = 6000; for (int i = 0; i < 6; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); }
            var dl = e.Alerts.List().FirstOrDefault(x => x.Kind == EventKinds.Download);
            Ok(dl != null && dl.Text.Contains("per-app bandwidth") && shown.Count == 0, "engine: big download while gaming (adapter level, says how to see which app)");
            net.List[0].DownKBps = 400;
            // the game ends -> one summary toast
            e.Games.Extra = () => new string[0];
            for (int i = 0; i < 6; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); }
            Ok(!e.Gaming && shown.Count == 1 && shown[0].StartsWith("While you played VALORANT"), "engine: one summary toast after the game");
            var gs = e.GameBook.List();
            Ok(gs.Count == 1 && gs[0].Key == "valorant-win64-shipping" && gs[0].Name == "VALORANT" && gs[0].Target == SessionTargets.Server && gs[0].Sent >= 150 && !double.IsNaN(gs[0].P95) && gs[0].Spikes >= 1 && e.GameBook.Current == null, "engine 1.2: the game's session is in the per-game history when it ends (" + (gs.Count == 0 ? 0 : gs[0].Sent) + " pings)");
            Ok(e.Pings.Get(TargetKeys.Game) == null, "engine: the game's server isn't pinged after the game");
            // with the helper: per-app big download names the app
            var e2 = NewEngine(out net, out procs, () => t, FakePinger.Scenario("good"));
            e2.Games.Extra = () => new[] { "valorant-win64-shipping" }; e2.Helper.State = HelperStates.On;
            var agg = new Aggregator(); var rnd = new Random(5);
            for (int i = 0; i < 12; i++)
            {
                t = t.AddSeconds(1); net.Advance(1);
                foreach (var x in FakeNet.HelperEvents(rnd)) agg.Add(x);
                for (int k = 0; k < 40; k++) agg.Add(new NetEvent { Pid = 2200, Bytes = 64000, Remote = A("198.51.100.20"), RemotePort = 443 });   // Steam: 5 MB/s on top
                e2.Helper.Take(agg.Take(t.ToUniversalTime())); e2.Tick();
            }
            var d2 = e2.Alerts.List().FirstOrDefault(x => x.Kind == EventKinds.Download);
            Ok(d2 != null && d2.Text.StartsWith("Steam started a big download"), "engine with the helper: the big download names the app");
            Ok(e2.GameTarget != null && e2.GameTarget.How == "udp" && e2.GameTarget.Ip.ToString() == "203.0.113.50", "engine with the helper: the game's UDP server is found");
            // status numbers
            var st = e2.StatusNumbers(); var json = Family.Json(st);
            Ok(st.ContainsKey("pingMs") && st.ContainsKey("lossPct") && st.ContainsKey("downKBps") && (bool)st["helper"] && (bool)st["gameTarget"], "status: ping / loss / speeds / helper / game target");
            Ok(!Regex.IsMatch(json, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}") && !json.Contains("VALORANT") && !json.ToLowerInvariant().Contains("steam") && !json.Contains("Made-up network") && !json.Contains("Wi-Fi\""), "status: no IPs, no app / game names, no network name");
            e.Dispose(); e2.Dispose();
            // the diagnosis from the engine
            var e3 = NewEngine(out net, out procs, () => t, FakePinger.Scenario("isp"));
            e3.Tick(); e3.Tick();
            Ok(e3.StartDiagnosis(true) && e3.LastVerdict != null && e3.LastVerdict.Kind == VerdictKinds.Isp && e3.Alerts.List().Any(x => x.Kind == EventKinds.Diag), "engine: diagnose (fake ISP trouble) -> ISP, logged");
            e3.Dispose();
        }

        // ---------------- 1.3: per-app history (opt-in) from made-up helper frames
        static void AppHistory_()
        {
            var net = FakeNet.Sample();
            Func<int, Tuple<string, string>> names = pid => { string p; var n = net.ProcessName(pid, out p); return n == null ? null : Tuple.Create(n, p); };
            var t = new DateTime(2026, 11, 28, 20, 0, 10, DateTimeKind.Utc); long m0 = HistoryBook.MinuteOf(t);
            Func<HelperFrame> frame = () => new HelperFrame { Seconds = 1, Procs = {
                new ProcBytes { Pid = 2200, In = 600000, Out = 1000 }, new ProcBytes { Pid = 2400, In = 30000, Out = 1000 }, new ProcBytes { Pid = 2401, In = 30000, Out = 1000 },
                new ProcBytes { Pid = 2300, In = 20000, Out = 20000 }, new ProcBytes { Pid = 2500, In = 15000, Out = 100 }, new ProcBytes { Pid = 2600, In = 100, Out = 9000 },
                new ProcBytes { Pid = 4, In = 50, Out = 50 }, new ProcBytes { Pid = 9999, In = 10, Out = 0 }, new ProcBytes { Pid = 1100, In = 0, Out = 0 } } };
            var b = new AppHistoryBook();
            b.Add(t, frame(), names); b.Add(t.AddSeconds(1), frame(), names);
            Ok(b.List().Count == 0, "apps 1.3: nothing is kept until the minute is over");
            b.Add(t.AddSeconds(60), frame(), names);
            var first = b.List().Where(x => x.Minute == m0).ToList();
            Ok(first.Count == AppHistoryBook.TopPerMinute && first[0].Key == "steam" && first[0].In == 1200000 && first[0].Out == 2000, "apps 1.3: a minute keeps the busiest 5 apps, busiest first, bytes added up");
            var ff = first.FirstOrDefault(x => x.Key == "firefox");
            Ok(ff != null && ff.In == 120000 && ff.Name == "Firefox", "apps 1.3: an app's processes are one row with a readable name");
            Ok(!first.Any(x => x.Key == "system" || x.Key == "?" || x.Key == "svchost"), "apps 1.3: the 6th app and later (and silent ones) aren't kept");
            b.Tick(t.AddSeconds(125));
            Ok(b.List().Count(x => x.Minute == m0 + 1) == 5, "apps 1.3: the minute closes on the engine's tick even when no frame comes");
            Ok(Near(b.Series("steam", m0 + 2, 3)[0], 1202000 / 60.0 / 1024, 1e-6) && double.IsNaN(b.Series("steam", m0 + 2, 3)[2]) && double.IsNaN(b.Series("system", m0 + 2, 3)[0]), "apps 1.3: an app's KB/s per minute for the chart (gaps where it wasn't among the busiest)");
            var tot = b.Totals();
            Ok(tot[0].Key == "steam" && tot[0].Minutes == 2 && tot[0].In == 1800000 && tot[0].Busiest != null && tot[0].Busiest.Minute == m0, "apps 1.3: totals per app over the day, busiest first, with the busiest minute");
            Ok(b.MinuteCount == 2, "apps 1.3: minutes recorded");
            b.Add(t.AddHours(25), frame(), names); b.Tick(t.AddHours(25).AddMinutes(2));
            Ok(b.List().All(x => x.Minute > HistoryBook.MinuteOf(t.AddHours(1))), "apps 1.3: older than 24 hours is dropped");
            // apps.csv
            var f = Paths.AppsFile; madeFiles.Add(f); madeFiles.Add(f + ".tmp");
            b.Minutes.Add(new AppMinute { Minute = HistoryBook.MinuteOf(t.AddHours(25)) - 3, Key = "evil", Name = "A, \"B\";\nC", In = 5, Out = 6 });
            b.Save(f);
            var text = File.ReadAllText(f);
            var back = new AppHistoryBook(); back.Load(f, t.AddHours(25).AddMinutes(3));
            Ok(back.List().Count == b.List().Count && back.Totals().First().Key == b.Totals().First().Key && back.List().Any(x => x.Key == "evil" && x.In == 5), "apps.csv 1.3: saved and loaded");
            Ok(text.StartsWith(AppHistoryBook.Header) && !Regex.IsMatch(text, @"\d+\.\d+\.\d+\.\d+") && !text.Contains(@"C:\") && text.Split('\n').Where(l => l.Length > 0).All(l => l.Split(',').Length == 5), "apps.csv 1.3: one clean line per app per minute - no addresses, no paths");
            var old = new AppHistoryBook(); old.Load(f, t.AddHours(60));
            Ok(old.List().Count == 0, "apps.csv 1.3: nothing older than 24 hours is loaded");
            int cnt = b.List().Count;
            Ok(b.Clear() == cnt && b.List().Count == 0 && b.CanUndo && b.Undo() && b.List().Count == cnt && !b.CanUndo, "apps 1.3: delete can be undone");
            // settings: off by default, and off when an older settings file doesn't know it
            var sf = Path.Combine(Paths.Dir, "settings.json"); File.WriteAllText(sf, "{\"PublicOn\":true,\"KeepGameHistory\":true}");
            Ok(!new NetSettings().KeepAppHistory && !NetSettings.Load().KeepAppHistory && NetSettings.Load().KeepGameHistory, "apps 1.3: off by default and in older settings files");
            File.Delete(sf);
            // the engine: nothing recorded while it's off, the helper's frames rolled up when it's on
            FakeNet en; FakeProcesses procs; var tt = new DateTime(2026, 11, 28, 21, 0, 0);
            var e = NewEngine(out en, out procs, () => tt, FakePinger.Scenario("good")); e.Helper.State = HelperStates.On;
            var agg = new Aggregator(); var rnd = new Random(9);
            Action<int> run = secs => { for (int i = 0; i < secs; i++) { tt = tt.AddSeconds(1); en.Advance(1); foreach (var x in FakeNet.HelperEvents(rnd)) agg.Add(x); e.Helper.Take(agg.Take(tt.ToUniversalTime())); e.Tick(); } };
            run(130);
            Ok(e.AppHistory.List().Count == 0, "apps 1.3: \"Keep a per-app history\" off (the default) -> nothing recorded");
            e.S.KeepAppHistory = true; run(130);
            var rec = e.AppHistory.List();
            Ok(rec.Count >= 3 && rec.First().Key == "steam" && rec.Any(x => x.Key == "valorant-win64-shipping") && rec.All(x => x.Name != null && !x.Name.Contains("\\")), "apps 1.3: on + helper -> the busiest apps per minute (" + rec.Count + " rows)");
            Ok(!e.StatusNumbers().Values.Any(v => v is string && ((string)v).ToLowerInvariant().Contains("steam")), "apps 1.3: never in status numbers");
            e.Dispose();
        }

        // ---------------- 1.3: the game's UDP match socket without the helper (made-up tables only)
        static void UdpMatch()
        {
            var t0 = new DateTime(2026, 11, 28, 21, 0, 0); var pids = new[] { 10 };
            Func<int, int, string, UdpEp> u = (pid, port, local) => new UdpEp { Pid = pid, LocalPort = port, Local = A(local) };
            Func<int, string, int, int, TcpConn> c = (pid, remote, rport, lport) => new TcpConn { Pid = pid, State = 5, Remote = A(remote), RemotePort = rport, Local = A("192.168.1.42"), LocalPort = lport };
            var udp = new List<UdpEp> { u(10, 5000, "0.0.0.0"), u(10, 5353, "0.0.0.0"), u(99, 6000, "0.0.0.0") };
            var tcp = new List<TcpConn> { c(10, "198.51.100.77", 443, 40001), c(10, "203.0.113.50", 7081, 40002) };
            var w = new UdpWatch();
            Ok(w.Update(t0, "g", pids, udp, tcp) == null && w.Match == null, "udp 1.3: the first look only notes the start-up ports and connections");
            udp.Add(u(10, 61240, "0.0.0.0")); udp.Add(u(99, 61300, "0.0.0.0"));
            tcp.Add(c(10, "203.0.113.80", 7090, 40003)); tcp.Add(c(10, "198.51.100.90", 443, 40004)); tcp.Add(c(99, "203.0.113.99", 7000, 40005)); tcp.Add(c(10, "192.168.1.20", 9000, 40006));
            Ok(w.Update(t0.AddSeconds(5), "g", pids, udp, tcp) == null && w.Match == null, "udp 1.3: a new port must still be there at the next look");
            var g = w.Update(t0.AddSeconds(10), "g", pids, udp, tcp);
            Ok(w.Match != null && w.Match.LocalPort == 61240 && w.Match.Since == t0.AddSeconds(5), "udp 1.3: the game's new UDP port is its match socket (" + (w.Match == null ? "-" : w.Match.LocalPort.ToString()) + ")");
            Ok(g != null && g.Ip.ToString() == "203.0.113.80" && g.Port == 7090 && g.How == "match" && g.Describe().Contains("guess"), "udp 1.3: the non-web connection that opened with it is the likely match server");
            Ok(g != null && g.Ip.ToString() != "203.0.113.50" && g.Ip.ToString() != "198.51.100.90" && g.Ip.ToString() != "203.0.113.99", "udp 1.3: never a start-up connection, a web one, a LAN one or another app's");
            var merged = UdpWatch.Merge(AppBook.GameTargets(pids, tcp, null), g);
            Ok(merged[0] == g && merged.Count(x => x.Ip.Equals(g.Ip)) == 1 && merged.Any(x => x.How == "tcp"), "udp 1.3: the guess goes on top of the TCP candidates (no duplicate)");
            var flows = new List<FlowBytes> { new FlowBytes { Pid = 10, Udp = true, Remote = A("203.0.113.60"), Port = 7100, In = 5000, Out = 2000 } };
            var withHelper = AppBook.GameTargets(pids, tcp, flows);
            Ok(UdpWatch.Merge(withHelper, g).SequenceEqual(withHelper) && withHelper[0].How == "udp", "udp 1.3: with the helper's UDP view the guess isn't used");
            udp.RemoveAll(x => x.LocalPort == 61240);
            Ok(w.Update(t0.AddSeconds(15), "g", pids, udp, tcp) == null && w.Match == null, "udp 1.3: the match socket closes -> no match, no guess");
            Ok(w.Update(t0.AddSeconds(20), "other", pids, udp, tcp) == null && w.Match == null, "udp 1.3: another game starts afresh");
            // a connection that opened long after the socket isn't matched; loopback and short-lived ports never count
            var w2 = new UdpWatch(); var u2 = new List<UdpEp> { u(10, 5000, "0.0.0.0") }; var t2 = new List<TcpConn>();
            w2.Update(t0, "g", pids, u2, t2);
            u2.Add(u(10, 62000, "127.0.0.1")); u2.Add(u(10, 61500, "0.0.0.0"));
            w2.Update(t0.AddSeconds(5), "g", pids, u2, t2); w2.Update(t0.AddSeconds(10), "g", pids, u2, t2);
            Ok(w2.Match != null && w2.Match.LocalPort == 61500 && w2.Guess == null, "udp 1.3: a match socket with no connection -> no address guessed (loopback port ignored)");
            t2.Add(c(10, "203.0.113.81", 7090, 40010));
            Ok(w2.Update(t0.AddSeconds(100), "g", pids, u2, t2) == null && w2.Update(t0.AddSeconds(105), "g", pids, u2, t2) == null, "udp 1.3: a connection opened over 45 s later isn't taken for the match server");
            u2.Add(u(10, 61600, "0.0.0.0")); w2.Update(t0.AddSeconds(110), "g", pids, u2, t2); u2.RemoveAll(x => x.LocalPort == 61600); w2.Update(t0.AddSeconds(115), "g", pids, u2, t2);
            Ok(w2.Match != null && w2.Match.LocalPort == 61500, "udp 1.3: a port that's gone at the next look never counts");
            // the engine (no helper): the guess becomes the game's target and is pinged
            FakeNet net; FakeProcesses procs; var tt = new DateTime(2026, 11, 28, 21, 0, 0);
            var fp = FakePinger.Scenario("good"); fp.Script["203.0.113.80"] = k => 41;
            var e = NewEngine(out net, out procs, () => tt, fp);
            e.Games.Extra = () => new[] { "valorant-win64-shipping" };
            Action<int> run = secs => { for (int i = 0; i < secs; i++) { tt = tt.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); } };
            run(12);
            Ok(e.GameTarget != null && e.GameTarget.How == "tcp" && e.UdpGuess.Match == null, "engine 1.3: no new port -> the TCP target as before");
            lock (net.UdpRows) net.UdpRows.Add(new UdpEp { Pid = 2100, LocalPort = 61240, Local = A("0.0.0.0") });
            lock (net.TcpRows) net.TcpRows.Add(new TcpConn { Pid = 2100, State = 5, Remote = A("203.0.113.80"), RemotePort = 7090, Local = A("192.168.1.42"), LocalPort = 50990 });
            run(15);
            Ok(e.GameTarget != null && e.GameTarget.How == "match" && e.GameTarget.Ip.ToString() == "203.0.113.80" && e.Pings.Get(TargetKeys.Game) != null && e.Pings.Get(TargetKeys.Game).Target.ToString() == "203.0.113.80", "engine 1.3: the likely match server is pinged as the game's server");
            Ok(!Regex.IsMatch(Family.Json(e.StatusNumbers()), @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}"), "engine 1.3: still no address in the status numbers");
            e.Games.Extra = () => new string[0]; run(8);
            Ok(e.GameTarget == null && e.UdpGuess.Match == null, "engine 1.3: the game ends -> the match is forgotten");
            e.Dispose();
        }

        // ---------------- 1.3: Performance Log Users - detection only, from made-up group lists
        static void TraceRightsCheck()
        {
            Ok(!TraceRights.IsMember(new[] { "S-1-1-0", "S-1-5-32-545" }) && TraceRights.IsMember(new[] { "S-1-5-32-545", "S-1-5-32-559" }) && TraceRights.IsMember(new[] { " s-1-5-32-559 " }), "trace rights 1.3: Performance Log Users (S-1-5-32-559) is recognised");
            Ok(!TraceRights.IsMember(null) && !TraceRights.IsMember(new string[] { null, "" }) && !TraceRights.IsMember(new[] { "S-1-5-32-5590" }), "trace rights 1.3: nothing else counts");
            var keep = TraceRights.GroupSids;
            var c = new Controller(true);
            Ok(!TraceRights.CanTraceWithoutPrompt, "trace rights 1.3: test mode / --snap use a made-up group list (not this PC's token)");
            TraceRights.GroupSids = () => { throw new InvalidOperationException(); };
            Ok(!TraceRights.CanTraceWithoutPrompt, "trace rights 1.3: a failing lookup means no");
            // detection never changes how the helper starts: test mode still never elevates, and a real start still asks Windows
            var h = new HelperHost(); string args = null; h.TestMode = true; h.Launch = (exe, a) => { args = a; return "declined"; };
            TraceRights.GroupSids = () => new[] { TraceRights.PerformanceLogUsers };
            h.Start("HallowNet.exe");
            Ok(args != null && args.Contains("--fake-etw") && h.State == HelperStates.Declined, "trace rights 1.3: membership doesn't change how the helper starts");
            h.Dispose(); c.E.Dispose(); TraceRights.GroupSids = () => new string[0];
            GC.KeepAlive(keep);
        }

        // ---------------- 1.3: the new screens (made-up data, like --snap), light and dark
        static void Pages13()
        {
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                var c = Snaps.Seeded(); var mw = new MainWindow(c); var lk = light ? "light" : "dark";
                Func<double, List<string>> draw = width =>
                {
                    var content = (UIElement)mw.Content; mw.Content = null; var host = new System.Windows.Controls.Border { Width = width, Child = content };
                    host.Measure(new Size(width, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
                    var tx = Texts(host); mw.Content = host.Child; host.Child = null; return tx;
                };
                mw.Go("app-history"); var g = draw(1100);
                Ok(mw.Page == "history" && mw.HistoryView == "apps" && g.Contains("Per app") && g.Contains("DOWNLOAD + UPLOAD PER APP (AVERAGE PER MINUTE)") && g.Contains("THE LAST 24 HOURS") && g.Contains("Steam") && g.Contains("Delete history...") && !g.Any(x => x.StartsWith("Couldn't draw")), "1.3: History > Per app - chart and list (" + lk + ")");
                g = draw(900);
                Ok(g.Contains("THE LAST 24 HOURS") && !g.Any(x => x.StartsWith("Couldn't draw")), "1.3: History > Per app at the narrowest window (" + lk + ")");
                var kept = c.E.AppHistory.Minutes.ToList(); c.E.AppHistory.Minutes.Clear(); c.S.KeepAppHistory = false; mw.Refresh(); g = draw(1100);
                Ok(g.Contains("PER-APP HISTORY IS OFF") && g.Contains("Keep a per-app history") && !g.Contains("THE LAST 24 HOURS"), "1.3: per-app history off (the default) explains itself and offers to switch on (" + lk + ")");
                c.E.AppHistory.Minutes.AddRange(kept); mw.Refresh(); g = draw(1100);
                Ok(g.Any(x => x.StartsWith("Per-app history is switched off")) && g.Contains("Steam"), "1.3: switched off with history kept -> still shown, says nothing new is recorded (" + lk + ")");
                c.S.KeepAppHistory = true;
                mw.Go("settings"); g = draw(1100);
                Ok(g.Contains("Keep a per-app history (stores app names)") && g.Any(x => x.Contains("Performance Log Users") && x.Contains("still starts through Windows' prompt")), "1.3: Settings has the opt-in switch and the Performance Log Users note (" + lk + ")");
                TraceRights.GroupSids = () => new[] { "S-1-5-32-545" }; mw.Refresh(); g = draw(1100);
                Ok(!g.Any(x => x.Contains("Performance Log Users")), "1.3: no note when the account isn't in the group (" + lk + ")");
                var rep = c.Report(); var sj = c.StatusJson();
                Ok(!rep.Contains("Spotify") && !rep.Contains("Firefox") && !sj.Contains("Spotify") && !sj.ToLowerInvariant().Contains("steam"), "1.3: per-app history never goes into the report or status.json");
                // no helper: a match socket and the connection that opened with it
                c.E.Helper.State = HelperStates.Off; c.E.Helper.Last = null; c.S.Helper = HelperModes.Off;
                var fn = (FakeNet)c.E.Net; ((FakePinger)c.E.Pinger).Script["203.0.113.80"] = k => 41;
                var mt = Snaps.When; c.E.Now = () => mt;
                lock (fn.UdpRows) fn.UdpRows.Add(new UdpEp { Pid = 2100, Local = A("0.0.0.0"), LocalPort = 61240 });
                lock (fn.TcpRows) fn.TcpRows.Add(new TcpConn { Pid = 2100, Local = A("192.168.1.42"), LocalPort = 50990, Remote = A("203.0.113.80"), RemotePort = 7090, State = 5 });
                for (int i = 0; i < 30; i++) { mt = Snaps.When.AddSeconds(i); if (i % 5 == 0) c.E.RefreshApps(); c.E.UpdateTargets(); c.E.Pings.ProbeAll(); }
                mw.Go("ping"); g = draw(1100);
                Ok(g.Any(x => x.StartsWith("a guess without the helper")) && g.Any(x => x.Contains("203.0.113.80")), "1.3: the Ping page pings the likely match server and says it's a guess (" + lk + ")");
                mw.Go("apps"); mw.AppDetail = "valorant-win64-shipping"; mw.Refresh(); g = draw(1100);
                Ok(g.Any(x => x.StartsWith("Match socket: the game opened UDP port 61240")), "1.3: the game's page shows its match socket (" + lk + ")");
                lock (fn.TcpRows) fn.TcpRows.RemoveAll(x => x.Pid == 2100);
                mt = mt.AddSeconds(5); c.E.RefreshApps(); c.E.UpdateTargets(); mw.AppDetail = null; mw.Go("ping"); g = draw(1100);
                Ok(g.Any(x => x.Contains("it's in a match (it opened UDP port 61240")), "1.3: no connection with it -> in a match, nothing to ping (" + lk + ")");
                mw.CloseForReal(); c.E.Dispose();
            }
            var cc = new Controller(true);
            Ok(cc.Command("open nowhere").Contains("app-history"), "pipe 1.3: open knows app-history");
            cc.E.Dispose();
        }

        // ---------------- 1.4: the check under load on the Diagnose page (made-up results, like --snap)
        static void Pages14()
        {
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                var c = Snaps.Seeded(); var mw = new MainWindow(c); var lk = light ? "light" : "dark";
                Func<double, List<string>> draw = width =>
                {
                    var content = (UIElement)mw.Content; mw.Content = null; var host = new System.Windows.Controls.Border { Width = width, Child = content };
                    host.Measure(new Size(width, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
                    var tx = Texts(host); mw.Content = host.Child; host.Child = null; return tx;
                };
                mw.Go("diagnose"); var g = draw(1100);
                Ok(g.Contains("UNDER LOAD (BUFFERBLOAT)") && g.Contains("Check download") && !g.Contains("IDLE MEDIAN") && !g.Any(x => x.StartsWith("Couldn't draw")), "1.4: the Diagnose page offers the check under load (" + lk + ")");
                var early = Snaps.LoadCheck("good").Result; early.When = Snaps.When.AddMinutes(-30); lock (c.E.LoadHistory) c.E.LoadHistory.Add(early);
                var lr = Snaps.LoadCheck("line"); c.E.Load = lr; c.E.LastLoad = lr.Result; lock (c.E.LoadHistory) c.E.LoadHistory.Add(lr.Result);
                mw.Refresh(); g = draw(1100);
                Ok(g.Contains("IDLE MEDIAN") && g.Contains("LOADED MEDIAN") && g.Contains("RISE") && g.Contains("C") && g.Contains(lr.Result.Title) && g.Any(x => x.Contains("internet line")) && g.Contains("EARLIER CHECKS UNDER LOAD") && g.Any(x => x.Contains("grade A")), "1.4: a finished check: idle / loaded medians, the rise, the grade, where, earlier checks (" + lk + ")");
                g = draw(900);
                Ok(g.Contains("IDLE MEDIAN") && !g.Any(x => x.StartsWith("Couldn't draw")), "1.4: the result at the narrowest window (" + lk + ")");
                var nr = Snaps.LoadCheck("none"); c.E.Load = nr; c.E.LastLoad = nr.Result; mw.Refresh(); g = draw(1100);
                Ok(g.Contains("No download was running, so this can't tell") && !g.Contains("IDLE MEDIAN"), "1.4: no download -> says it can't tell, no numbers tiles (" + lk + ")");
                c.E.Load = new LoadCheckRun { Progress = 50, Loaded = true, Step = "Under load - start your download now if it isn't running (30 seconds)" }; mw.Refresh(); g = draw(1100);
                Ok(g.Contains("Checking...") && g.Any(x => x.StartsWith("Under load - start your download now")) && g.Any(x => x == "Checking under load - 50%"), "1.4: a check in progress shows its step and progress (" + lk + ")");
                Ok(!c.E.StartDiagnosis() && !c.E.StartLoadCheck(), "1.4: no second check while one runs");
                mw.CloseForReal(); c.E.Dispose();
            }
        }


        // ---------------- 1.5: the upload check (the send counter), load.csv, the IPv6 public target, toast buttons
        static void LoadChecks15()
        {
            var ul = Snaps.LoadCheck("up-line"); var u = ul.Result; var tr = (FakeTraffic)ul.Traffic;
            Ok(u.Upload && u.Grade == "D" && u.Where == LoadWhere.Line && Near(u.AvgDownKBps, 2260, 100) && u.Text.Contains("with the upload running at") && u.Text.Contains("uploads to a bit below"), "1.5 upload: the send counter and a rise on the line -> graded like a download (" + u.Grade + ", +" + Math.Round(u.RiseMs) + " ms, " + Math.Round(u.AvgDownKBps) + " KB/s)");
            Ok(tr.Reads == 0 && tr.UpReads == 102, "1.5 upload: only the send counter is read (" + tr.Reads + " receive / " + tr.UpReads + " send reads)");
            Ok(u.Lines.Any(x => x.StartsWith("Upload while loaded: ")) && u.Lines.Any(x => x.EndsWith("going out)")) && ul.Step == "Done", "1.5 upload: its lines say upload");
            var dl = Snaps.LoadCheck("line"); var dtr = (FakeTraffic)dl.Traffic;
            Ok(!dl.Result.Upload && dtr.UpReads == 0 && dtr.Reads == 102, "1.5 upload: the download check still reads only the receive counter");
            var un = Snaps.LoadCheck("up-none").Result;
            Ok(un.Upload && un.NoLoad && un.Grade == null && un.Title == "No upload was running, so this can't tell" && un.Text.Contains("cloud backup") && LoadClassifier.Short(un) == "no upload was running", "1.5 upload: nothing sent -> can't tell, no grade");
            var uh = Snaps.LoadCheck("up-home").Result;
            Ok(uh.Upload && uh.Where == LoadWhere.Home && uh.Text.Contains("Wi-Fi"), "1.5 upload: the router itself rises -> at home");
            // the thresholds: 150 KB/s is an upload but not a download
            Func<double, double, HopStats> hs = (ms, n) => HopStats.Of("x", "x", A("1.1.1.1"), Enumerable.Repeat(ms, (int)n).ToList());
            var up150 = LoadClassifier.Classify(hs(2, 20), hs(15, 20), hs(3, 20), hs(50, 20), 150, 200, 5, false, false, true);
            var dn150 = LoadClassifier.Classify(hs(2, 20), hs(15, 20), hs(3, 20), hs(50, 20), 150, 200, 5, false, false, false);
            var up90 = LoadClassifier.Classify(hs(2, 20), hs(15, 20), hs(3, 20), hs(50, 20), 90, 200, 5, false, false, true);
            Ok(up150.Grade == "C" && !up150.NoLoad && dn150.NoLoad && up90.NoLoad && LoadGrades.MinKBps(true) == 100 && LoadGrades.MinKBps(false) == 500, "1.5 upload: under 100 KB/s sent = no upload (a download needs 500 KB/s)");
            var busy = LoadClassifier.Classify(hs(2, 20), hs(15, 20), hs(3, 20), hs(50, 20), 2000, 2200, 400, false, false, true);
            Ok(busy.BusyIdle && busy.Text.Contains("already uploading"), "1.5 upload: an upload already running during the idle part is pointed out");
            // the quiet window both ways
            var now = new DateTime(2026, 12, 20, 20, 0, 0);
            var down = Enumerable.Repeat(40.0, 40).ToArray();
            var upBusy = Enumerable.Repeat(400.0, 40).ToArray();
            var upQuiet = Enumerable.Repeat(10.0, 30).Concat(Enumerable.Repeat(2000.0, 10)).ToArray();
            Ok(IdleWindow.Find(IdleWindow.Both(down, upBusy, LoadGrades.QuietKBps, LoadGrades.QuietUpKBps), now, 20, 1) == null, "1.5 upload: uploading the whole time -> no quiet window");
            var e1 = IdleWindow.Find(IdleWindow.Both(down, upQuiet, LoadGrades.QuietKBps, LoadGrades.QuietUpKBps), now, 20, 1);
            Ok(e1.HasValue && e1.Value == now.AddSeconds(-10), "1.5 upload: the quiet window ends where the upload started");
            Ok(IdleWindow.Both(new[] { 1.0, 2.0, 3.0 }, new[] { 1.0, double.NaN }, 10, 10).Length == 2 && double.IsNaN(IdleWindow.Both(new[] { 1.0, 2.0, 3.0 }, new[] { 1.0, double.NaN }, 10, 10)[1]), "1.5 upload: the two series are lined up on the newest second; a missing reading isn't quiet");
            // from the engine: an upload check goes beside the download one, on the Timeline and into load.csv's book
            var t = new DateTime(2026, 12, 20, 20, 0, 0); FakeNet net; FakeProcesses procs;
            var fp = FakePinger.Scenario("good");
            var e = NewEngine(out net, out procs, () => t, fp); e.Games.Extra = () => new string[0];
            net.List[0].DownKBps = 40; net.List[0].UpKBps = 10;
            for (int i = 0; i < 40; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); }
            net.List[0].UpKBps = 2400;
            for (int i = 0; i < 6; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); }
            e.FastLoad = true; e.Traffic = new FakeTraffic { KBpsAt = k => 30, UpKBpsAt = k => 2400 };
            fp.Script["1.1.1.1"] = k => 15 + (e.Load != null && e.Load.Loaded ? 110 : 0) + (k % 3);
            var finished = new List<LoadResult>(); e.LoadFinished = r => finished.Add(r);
            Ok(e.StartUploadCheck(true) && e.Load.Upload && e.Load.Reusing && e.LastUpload != null && e.LastLoad == null && e.LastUpload.Grade == "D" && e.LastUpload.Upload, "1.5 engine: an upload check reuses the quiet seconds before the upload (" + (e.LastUpload == null ? "-" : e.LastUpload.Title) + ")");
            Ok(e.Alerts.List().Any(x => x.Kind == EventKinds.Diag && x.Text.StartsWith("Check under load (upload): grade D")) && e.LoadBook.Count == 1 && e.LoadBook.List()[0].Upload && finished.Count == 1, "1.5 engine: the upload result is on the Timeline and kept for load.csv");
            Ok(e.StartLoadCheck(true) && e.LastLoad != null && e.LastLoad.NoLoad && e.LastUpload.Grade == "D" && e.LoadBook.Count == 2 && finished.Count == 2, "1.5 engine: a download check after it keeps the upload grade beside it");
            // downloads quiet but an upload running in the background for the whole 5 minutes: the download check may reuse, the upload check measures idle
            net.List[0].UpKBps = 400; net.List[0].DownKBps = 40;
            for (int i = 0; i < 300; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); }
            Ok(e.StartUploadCheck(true) && !e.Load.Reusing && e.Load.Upload, "1.5 engine: the upload check's quiet window must be quiet on the upload side too");
            Ok(e.StartLoadCheck(true) && e.Load.Reusing && !e.Load.Upload, "1.5 engine: ...while the download check can still reuse it");
            e.Dispose();
        }

        static void LoadBooks()
        {
            var b = new LoadBook();
            Ok(LoadBook.RowOf(new LoadResult { Title = "The check stopped" }) == null && !b.Add(new LoadResult { Title = "Nothing answered when idle" }) && b.Count == 0, "1.5 load.csv: a check that stopped or got no answers isn't kept");
            var g = Snaps.LoadCheck("line").Result; var n = Snaps.LoadCheck("up-none").Result; var l = Snaps.LoadCheck("lost").Result;
            Ok(b.Add(g) && b.Add(n) && b.Add(l) && b.Count == 3, "1.5 load.csv: graded and no-load checks are kept");
            var line = LoadBook.Line(b.List()[0]);
            Ok(line.StartsWith(Snaps.When.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + ",down,C,") && line.Split(',').Length == 9 && line.Contains(",line,") && !Regex.IsMatch(line, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}"), "1.5 load.csv: one line per check - numbers and words, no address (" + line + ")");
            var back = b.List().Select(r => LoadBook.Parse(LoadBook.Line(r))).ToList();
            Ok(back.Count == 3 && back[0].Grade == "C" && !back[0].Upload && Near(back[0].RiseMs, g.RiseMs, 0.06) && back[0].Where == LoadWhere.Line && back[1].Upload && back[1].NoLoad && back[1].Grade == null && back[2].MostLost && back[2].Grade == "F" && double.IsNaN(back[2].RiseMs), "1.5 load.csv: lines read back the same");
            Ok(LoadBook.Parse("") == null && LoadBook.Parse("garbage") == null && LoadBook.Parse("2026-12-01T20:00:00,down,Z,1,1,line,1,0,0") == null && LoadBook.Parse("2026-12-01T20:00:00,sideways,A,1,1,line,1,0,0") == null
                && LoadBook.Parse("2026-13-01T20:00:00,down,A,1,1,line,1,0,0") == null && LoadBook.Parse("2026-12-01T20:00:00,down,,1,1,line,1,0,0") == null && LoadBook.Parse("2026-12-01T20:00:00,down,A,1,1,line,1,0,0,extra") == null
                && LoadBook.Parse("2026-12-01T20:00:00,up,B,12,1,somewhere,900,0,0").Where == LoadWhere.Unknown, "1.5 load.csv: broken lines are skipped, unknown words cleaned");
            // the file: in the data folder (the test folder here), written atomically, read back, capped at 500
            var f = Paths.LoadFile; madeFiles.Add(f); madeFiles.Add(f + ".tmp");
            Ok(f == Path.Combine(Dir, "load.csv"), "1.5 load.csv: lives in the data folder (HALLOW_NET_TESTDIR in tests)");
            b.Save(f); var b2 = new LoadBook(); b2.Load(f);
            Ok(File.Exists(f) && File.ReadAllLines(f)[0] == LoadBook.Header && b2.Count == 3 && b2.List()[2].MostLost && !File.Exists(f + ".tmp"), "1.5 load.csv: saved and loaded again");
            var big = new LoadBook(); var t0 = new DateTime(2026, 1, 5, 20, 0, 0);
            for (int i = 0; i < 520; i++) big.AddRow(new LoadRow { T = t0.AddHours(i), Grade = "B", RiseMs = i % 29 });
            Ok(big.Count == LoadBook.Keep && big.List()[0].T == t0.AddHours(20), "1.5 load.csv: only the last 500 checks are kept");
            var sb = new StringBuilder(LoadBook.Header + "\n");
            for (int i = 0; i < 620; i++) sb.Append(LoadBook.Line(new LoadRow { T = t0.AddHours(619 - i), Grade = "A", RiseMs = 1 })).Append(i % 50 == 0 ? "\nnot a line\n" : "\n");
            File.WriteAllText(f, sb.ToString()); var b3 = new LoadBook(); b3.Load(f);
            Ok(b3.Count == 500 && b3.List()[0].T == t0.AddHours(120) && b3.List()[499].T == t0.AddHours(619), "1.5 load.csv: a longer file is read oldest first and capped, junk lines skipped");
            File.Delete(f);
            var b4 = new LoadBook(); b4.Load(f);
            Ok(b4.Count == 0, "1.5 load.csv: no file -> nothing kept, no error");
            // the weeks: Monday starts the week, the typical check is the middle one, download and upload apart
            Ok(LoadBook.WeekStart(new DateTime(2026, 12, 20, 23, 0, 0)) == new DateTime(2026, 12, 14) && LoadBook.WeekStart(new DateTime(2026, 12, 14, 0, 30, 0)) == new DateTime(2026, 12, 14) && LoadBook.WeekStart(new DateTime(2026, 12, 15)) == new DateTime(2026, 12, 14), "1.5 weeks: weeks start on Monday");
            var w = new LoadBook(); var mon = new DateTime(2026, 12, 14, 20, 0, 0);
            Action<DateTime, bool, double, bool, bool> add = (tt, upl, rise, lost, none) => w.AddRow(new LoadRow { T = tt, Upload = upl, Grade = none ? null : lost ? "F" : LoadGrades.Of(rise), RiseMs = lost || none ? double.NaN : rise, MostLost = lost, NoLoad = none });
            add(mon, false, 40, false, false); add(mon.AddDays(1), false, 3, false, false); add(mon.AddDays(2), false, 0, true, false); add(mon.AddDays(3), false, 12, false, false);
            add(mon.AddDays(4), true, 150, false, false); add(mon.AddDays(5), true, 0, false, true);
            add(mon.AddDays(-7), false, 250, false, false); add(mon.AddDays(-21), true, 20, false, false);
            var weeks = w.Weeks(8);
            Ok(weeks.Count == 3 && weeks[0].Start == mon.Date && weeks[1].Start == mon.Date.AddDays(-7) && weeks[2].Start == mon.Date.AddDays(-21), "1.5 weeks: newest first, only weeks with checks");
            var d0 = weeks[0].Down;
            Ok(d0.Checks == 4 && d0.Typical == "B" && Near(d0.TypicalRiseMs, 12, 1e-9) && d0.Best == "A" && d0.Worst == "F" && d0.NoLoad == 0, "1.5 weeks: the typical download check is the middle one, the worst counts most pings lost (" + d0.Typical + " / " + d0.Worst + ")");
            Ok(weeks[0].Up.Checks == 1 && weeks[0].Up.Typical == "D" && weeks[0].Up.NoLoad == 1 && weeks[1].Up.Checks == 0 && weeks[1].Up.Typical == null && weeks[1].Down.Typical == "F" && weeks[2].Down.Checks == 0 && weeks[2].Up.Typical == "B", "1.5 weeks: uploads apart from downloads; no-load checks counted, not graded");
            Ok(w.Weeks(1).Count == 1 && w.Weeks(0).Count == 0, "1.5 weeks: at most the weeks asked for");
            var lostOnly = LoadBook.Side(new[] { new LoadRow { Grade = "F", MostLost = true } });
            Ok(lostOnly.TypicalLost && double.IsNaN(lostOnly.TypicalRiseMs) && lostOnly.Typical == "F", "1.5 weeks: a week of lost pings says so");
        }

        static void PublicPicks()
        {
            Ok(PublicPick.IsCgnat(A("100.64.0.1")) && PublicPick.IsCgnat(A("100.127.255.254")) && !PublicPick.IsCgnat(A("100.128.0.1")) && !PublicPick.IsCgnat(A("100.63.255.255")) && PublicPick.IsCgnat(A("192.0.0.2")) && !PublicPick.IsCgnat(A("192.0.0.9")) && !PublicPick.IsCgnat(A("10.0.0.1")) && !PublicPick.IsCgnat(A("2001:db8::1")), "1.5 IPv6: carrier-grade NAT ranges (100.64.0.0/10, 192.0.0.0/29)");
            Ok(PublicPick.GlobalV6(A("2001:db8:5::42")) && PublicPick.GlobalV6(A("2a02:1810::7")) && !PublicPick.GlobalV6(A("fe80::1")) && !PublicPick.GlobalV6(A("fd12::1")) && !PublicPick.GlobalV6(A("2001:0:4136::1")) && !PublicPick.GlobalV6(A("2002:c000:204::1")) && !PublicPick.GlobalV6(A("::1")) && !PublicPick.GlobalV6(A("192.168.1.42")), "1.5 IPv6: native global IPv6 only (not link-local, ULA, Teredo, 6to4, loopback)");
            Ok(PublicPick.UsableV4(A("192.168.1.42")) && PublicPick.UsableV4(A("198.51.100.7")) && !PublicPick.UsableV4(A("100.72.1.5")) && !PublicPick.UsableV4(A("169.254.3.4")) && !PublicPick.UsableV4(A("0.0.0.0")) && !PublicPick.UsableV4(A("127.0.0.1")), "1.5 IPv6: usable IPv4 addresses");
            var ll = new[] { A("fe80::1") };
            Func<string[], string[], bool, bool, PublicChoice> dec = (ad, gw, r4, r6) => PublicPick.Decide(ad.Select(A), gw.Select(A), r4, r6);
            var dual = dec(new[] { "192.168.1.42", "2001:db8:5::42", "fe80::42" }, new[] { "192.168.1.1", "fe80::1" }, true, true);
            Ok(!dual.V6 && dual.Why == null, "1.5 IPv6: dual stack with a normal IPv4 address -> keeps 1.1.1.1");
            var v6only = dec(new[] { "2001:db8:5::42", "fe80::42" }, new[] { "fe80::1" }, false, true);
            Ok(v6only.V6 && v6only.Why.Contains("no IPv4 route"), "1.5 IPv6: no IPv4 route -> the IPv6 target");
            var noGw4 = dec(new[] { "192.168.1.42", "2001:db8:5::42" }, new[] { "fe80::1" }, true, true);
            Ok(noGw4.V6 && noGw4.Why.Contains("no IPv4 gateway"), "1.5 IPv6: an IPv4 route but no IPv4 gateway on the adapter -> the IPv6 target");
            var cg = dec(new[] { "100.72.1.5", "2001:db8:5::42" }, new[] { "100.64.0.1", "fe80::1" }, true, true);
            Ok(cg.V6 && cg.Why.Contains("carrier-grade NAT"), "1.5 IPv6: only a carrier-grade NAT IPv4 address -> the IPv6 target");
            var apipa = dec(new[] { "169.254.3.4", "2001:db8:5::42" }, new[] { "192.168.1.1", "fe80::1" }, true, true);
            Ok(apipa.V6 && apipa.Why.Contains("self-assigned"), "1.5 IPv6: only a self-assigned IPv4 address -> the IPv6 target");
            Ok(!dec(new[] { "100.72.1.5" }, new[] { "100.64.0.1" }, true, false).V6 && !dec(new[] { "100.72.1.5", "2001:db8:5::42" }, new[] { "100.64.0.1" }, true, true).V6
                && !dec(new[] { "100.72.1.5", "fe80::42", "fd12::42" }, new[] { "100.64.0.1", "fe80::1" }, true, true).V6 && !dec(new[] { "2001:db8:5::42" }, new[] { "fe80::1" }, false, false).V6
                && !PublicPick.Decide(null, null, false, false).V6, "1.5 IPv6: no working IPv6 (no route, no IPv6 gateway, no global address) -> never the IPv6 target");
            Ok(PublicPick.Target("1.1.1.1", true, v6only).Equals(PublicPick.V6Ip) && PublicPick.Target("1.1.1.1", false, v6only).Equals(PublicPick.V4Ip) && PublicPick.Target("9.9.9.9", true, v6only).ToString() == "9.9.9.9"
                && PublicPick.Target("1.1.1.1", true, dual).Equals(PublicPick.V4Ip) && PublicPick.Target("1.1.1.1", true, null).Equals(PublicPick.V4Ip) && PublicPick.Target("nonsense", true, v6only) == null, "1.5 IPv6: only the default 1.1.1.1 is swapped, only when switched on; your own address is kept");
            // the engine on a made-up IPv6-only network (FakeNet's routing table, no packets)
            var t = new DateTime(2026, 12, 20, 20, 0, 0); FakeNet net; FakeProcesses procs;
            var e = NewEngine(out net, out procs, () => t, FakePinger.Scenario("good")); e.Games.Extra = () => new string[0];
            e.Tick();
            Ok(e.PublicIp.Equals(PublicPick.V4Ip) && !e.PublicIsAutoV6 && e.Active != null, "1.5 IPv6 engine: an IPv4 network pings 1.1.1.1 as before");
            net.NoV4Route = true; net.NoV6Route = false;
            net.List[0].Info.Addresses.Add(A("2001:db8:5:1::42")); net.List[0].Info.Gateways.Add(A("fe80::1"));
            t = t.AddSeconds(1); e.Tick();
            Ok(e.Active != null && e.Active.Id == net.List[0].Info.Id && e.PublicIp.Equals(PublicPick.V6Ip) && e.PublicIsAutoV6 && e.Pings.Get(TargetKeys.Public) != null && e.Pings.Get(TargetKeys.Public).Target.Equals(PublicPick.V6Ip), "1.5 IPv6 engine: no IPv4 route -> the adapter is found by the IPv6 route and 2606:4700:4700::1111 is pinged");
            Ok(e.Alerts.List().Any(x => x.Kind == EventKinds.Switch && x.Text.StartsWith("Public target: pinging 2606:4700:4700::1111 (IPv6)")), "1.5 IPv6 engine: the switch is on the Timeline");
            e.S.PublicAutoV6 = false; e.UpdateTargets();
            Ok(e.PublicIp.Equals(PublicPick.V4Ip) && !e.PublicIsAutoV6 && e.Pings.Get(TargetKeys.Public).Target.Equals(PublicPick.V4Ip), "1.5 IPv6 engine: switched off -> 1.1.1.1 again");
            e.S.PublicAutoV6 = true; e.S.PublicTarget = "9.9.9.9"; t = t.AddSeconds(1); e.Tick();
            Ok(e.PublicIp.ToString() == "9.9.9.9" && !e.PublicIsAutoV6, "1.5 IPv6 engine: an address you typed is never changed");
            e.S.PublicTarget = "1.1.1.1"; t = t.AddSeconds(1); e.Tick();
            net.NoV4Route = false; t = t.AddSeconds(1); e.Tick();
            Ok(e.PublicIp.ToString() == "1.1.1.1" && e.Alerts.List().Any(x => x.Text == "Public target: back to 1.1.1.1 (this network has IPv4 again)."), "1.5 IPv6 engine: IPv4 back (a normal address) -> back to 1.1.1.1, on the Timeline");
            var st = e.StatusNumbers(); var json = string.Join(",", st.Select(kv => kv.Key + "=" + kv.Value));
            Ok(!json.Contains("2606") && !json.Contains("2001:db8"), "1.5 IPv6 engine: status numbers carry no IPv6 address");
            e.Dispose();
            // settings: on by default, and on in older settings files
            var sf = Path.Combine(Paths.Dir, "settings.json"); madeFiles.Add(sf); File.WriteAllText(sf, "{\"PublicOn\":true,\"PublicTarget\":\"1.1.1.1\"}");
            Ok(new NetSettings().PublicAutoV6 && NetSettings.Load().PublicAutoV6, "1.5 IPv6: on by default and in older settings files");
            File.WriteAllText(sf, "{\"PublicAutoV6\":false}");
            Ok(!NetSettings.Load().PublicAutoV6, "1.5 IPv6: switching it off is remembered");
            File.Delete(sf);
        }

        static void ToastActions()
        {
            var plain = Toasts.Xml("Ping spike", "210 ms");
            var sum = Toasts.Xml("While you played VALORANT", "3 ping spikes & 1 big download.", Toasts.SummaryButtons);
            var doc = new System.Xml.XmlDocument(); doc.LoadXml(sum); var acts = doc.SelectNodes("/toast/actions/action");
            Ok(!plain.Contains("<actions>") && acts.Count == 2 && acts[0].Attributes["content"].Value == "Open Timeline" && acts[0].Attributes["arguments"].Value == "net timeline" && acts[1].Attributes["content"].Value == "Run the check" && acts[1].Attributes["arguments"].Value == "net diagnose"
                && acts[0].Attributes["activationType"].Value == "foreground" && doc.DocumentElement.Attributes["launch"].Value == "net timeline", "1.5 toasts: the after-game summary carries Open Timeline / Run the check (foreground buttons)");
            var odd = Toasts.Xml("a", "b", new[] { new ToastButton("Say \"hi\" <&>", "x&y") }); var d2 = new System.Xml.XmlDocument(); d2.LoadXml(odd);
            Ok(d2.SelectSingleNode("/toast/actions/action").Attributes["content"].Value == "Say \"hi\" <&>" && d2.SelectSingleNode("/toast/actions/action").Attributes["arguments"].Value == "x&y" && doc.SelectSingleNode("//text[2]").InnerText.Contains("&"), "1.5 toasts: labels, arguments and text are escaped");
            Ok(Toasts.Route("net diagnose") == "diagnose" && Toasts.Route("NET Diagnose ") == "diagnose" && Toasts.Route("diagnose") == "diagnose" && Toasts.Route("net timeline") == "timeline" && Toasts.Route(null) == "timeline" && Toasts.Route("") == "timeline" && Toasts.Route("net quit") == "timeline", "1.5 toasts: a click on Run the check -> diagnose; the toast itself, Open Timeline or anything else -> the Timeline");
            // the summary goes to the toast with buttons, everything else to the plain one
            var now = new DateTime(2026, 12, 20, 20, 0, 0);
            var a = new AlertCenter { Now = () => now, Mode = () => AlertModes.All };
            var plainShown = new List<string>(); var sumShown = new List<string>();
            a.Toast = (x, y) => plainShown.Add(x); a.SummaryToast = (x, y) => sumShown.Add(x + " | " + y);
            a.Raise(EventKinds.Spike, "Ping spike: 200 ms", true, true); a.GameEnded("VALORANT");
            a.Raise(EventKinds.Loss, "Losing 8%", true, false);
            Ok(sumShown.Count == 1 && sumShown[0].StartsWith("While you played VALORANT | 1 ping spike") && plainShown.Count == 1 && plainShown[0] == "Losing packets" && a.Sent.Count == 2, "1.5 toasts: only the after-game summary gets the buttons");
            var b = new AlertCenter { Now = () => now, Mode = () => AlertModes.All }; var old = new List<string>(); b.Toast = (x, y) => old.Add(x);
            b.Raise(EventKinds.Spike, "s", true, true); b.GameEnded(null);
            Ok(old.Count == 1 && old[0] == "While you were in full screen", "1.5 toasts: without the button toast the summary still goes out the old way");
            var c = new AlertCenter { Now = () => now, Mode = () => AlertModes.None }; var none = new List<string>(); c.SummaryToast = (x, y) => none.Add(x);
            c.Raise(EventKinds.Spike, "s", true, true); c.GameEnded("VALORANT");
            Ok(none.Count == 0, "1.5 toasts: 'no alerts at all' -> no summary, no buttons");
        }

        // ---------------- 1.5: the screens - upload beside download, the weeks, the IPv6 note, the Settings switch
        static void Pages15()
        {
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                var c = Snaps.Seeded(); var mw = new MainWindow(c); var lk = light ? "light" : "dark";
                Func<double, List<string>> draw = width =>
                {
                    var content = (UIElement)mw.Content; mw.Content = null; var host = new System.Windows.Controls.Border { Width = width, Child = content };
                    host.Measure(new Size(width, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
                    var tx = Texts(host); mw.Content = host.Child; host.Child = null; return tx;
                };
                mw.Go("diagnose"); var g = draw(1100);
                Ok(g.Contains("DOWNLOAD") && g.Contains("UPLOAD") && g.Count(x => x == "Not checked yet") == 2 && g.Contains("Check download") && g.Contains("Check upload") && g.Contains("OVER THE WEEKS") && g.Contains("WEEK OF") && g.Any(x => x.EndsWith(" checks") || x.EndsWith(" check")) && !g.Any(x => x.StartsWith("Couldn't draw")), "1.5: Diagnose shows both grades (none yet), both buttons and the weeks from load.csv (" + lk + ")");
                var dn = Snaps.LoadCheck("line"); c.E.LastLoad = dn.Result;
                var up = Snaps.LoadCheck("up-line"); up.Result.When = Snaps.When.AddMinutes(2); c.E.Load = up; c.E.LastUpload = up.Result;
                lock (c.E.LoadHistory) { c.E.LoadHistory.Add(dn.Result); c.E.LoadHistory.Add(up.Result); }
                mw.Refresh(); g = draw(1100);
                Ok(g.Any(x => x.StartsWith("RESULT · UPLOAD")) && g.Contains(up.Result.Title) && g.Any(x => x.StartsWith("+") && x.EndsWith("(the internet line)")) && g.Any(x => x.Contains("Download: grade C")) && g.Contains("2.2 MB/s"), "1.5: the latest check (an upload) is shown, the download grade beside it, the download in the earlier list (" + lk + ")");
                g = draw(900);
                Ok(g.Contains("UPLOAD") && g.Contains("OVER THE WEEKS") && !g.Any(x => x.StartsWith("Couldn't draw")), "1.5: the upload result and the weeks at the narrowest window (" + lk + ")");
                c.E.Load = new LoadCheckRun { Progress = 40, Loaded = true, Upload = true, Step = "Under load - start your upload now if it isn't running (30 seconds)" }; mw.Refresh(); g = draw(1100);
                Ok(g.Contains("Checking now...") && g.Contains("Checking...") && g.Contains("Check download") && g.Any(x => x == "Checking upload under load - 40%"), "1.5: an upload check in progress shows on its own tile, button and the status bar (" + lk + ")");
                Ok(!c.E.StartUploadCheck() && !c.E.StartLoadCheck() && !c.E.StartDiagnosis(), "1.5: no second check while an upload check runs");
                c.E.Load = null; c.E.LoadBook.Clear(); mw.Refresh(); g = draw(1100);
                Ok(g.Any(x => x.EndsWith("nothing yet.")) && !g.Contains("WEEK OF"), "1.5: nothing kept yet -> the weeks say so (" + lk + ")");
                mw.Go("ping"); g = draw(1100);
                Ok(!g.Any(x => x.StartsWith("The public target is 2606")), "1.5: on an IPv4 network the Ping page has no IPv6 note (" + lk + ")");
                mw.Go("settings"); g = draw(1100);
                Ok(g.Contains("Use 2606:4700:4700::1111 (IPv6) when this network only has IPv6") && g.Any(x => x.StartsWith("Only while the target is 1.1.1.1")), "1.5: Settings has the IPv6 switch (" + lk + ")");
                var n6 = (FakeNet)c.E.Net; n6.NoV4Route = true; n6.NoV6Route = false; n6.List[0].Info.Addresses.Add(A("2001:db8:5:1::42")); n6.List[0].Info.Gateways.Add(A("fe80::1"));
                c.E.Tick(); mw.Refresh(); g = draw(1100);
                Ok(g.Any(x => x.StartsWith("In use now: this network has no IPv4 route")) && g.Any(x => x.Contains("the public target (2606:4700:4700::1111)")), "1.5: Settings says the IPv6 target is in use (" + lk + ")");
                mw.Go("ping"); g = draw(1100);
                Ok(g.Any(x => x.StartsWith("The public target is 2606:4700:4700::1111 (IPv6) instead of 1.1.1.1")) && g.Contains("   2606:4700:4700::1111"), "1.5: the Ping page says why it pings IPv6 (" + lk + ")");
                mw.CloseForReal(); c.E.Dispose();
            }
        }

        // ---------------- the pipe and status.json
        static void PipeAndStatus()
        {
            var c = new Controller(false);   // test mode: FakeNet, FakePinger, made-up processes
            c.E.Tick(); c.E.Pings.ProbeAll(); c.E.Tick();
            Ok(c.E.Net is FakeNet && c.E.Pinger is FakePinger && c.E.Helper.TestMode, "controller in test mode uses the fake network and never elevates");
            var ping = c.Command("ping");
            Ok(ping.StartsWith("ok ") && ping.Contains("\"app\":\"Net\"") && ping.Contains("\"version\":\"" + HallowNet.Program.Version + "\""), "pipe: ping");
            var status = c.Command("status");
            Ok(status.StartsWith("ok ") && status.Contains("\"downKBps\"") && status.Contains("\"pingMs\"") && status.Contains("\"helper\":false"), "pipe: status has the numbers");
            Ok(!Regex.IsMatch(status, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}") && !Regex.IsMatch(status, "[0-9a-f]{1,4}(:[0-9a-f]{0,4}){3,}", RegexOptions.IgnoreCase) && !status.Contains("Made-up network") && !status.Contains("VALORANT") && !status.ToLowerInvariant().Contains("firefox") && !status.Contains("192.168"), "pipe: status - no IP addresses, no Wi-Fi name, no app names");
            var dg = c.Command("diagnose");
            Ok(dg.StartsWith("ok ") && dg.Contains("\"started\":true"), "pipe: diagnose starts the check");
            Ok(c.Command("diagnose").Contains("\"started\":false"), "pipe: a second diagnose while one runs doesn't start another");
            Ok(c.Command("open nowhere").StartsWith("error use open"), "pipe: open with an unknown page");
            Ok(c.Command("frobnicate") == "error unknown command" && c.Command("") == "error no command", "pipe: unknown / empty commands");
            var items = c.MenuItems();
            Ok(items.Count == 5 && Family.Json(items).Contains("\"diagnose\""), "pipe: menu for Hallow Hub");
            Ok(c.Invoke("nope") == "unknown item", "pipe: invoke unknown item");
            // over the real (test) pipe
            Family.Serve("Net", c.Command);
            Ok(Family.PipeName("Net").Contains(".test"), "pipe: test mode has its own pipe name");
            string reply = null; var until = DateTime.UtcNow.AddSeconds(5);
            while (reply == null && DateTime.UtcNow < until) { reply = Family.Send("Net", "ping", 3000); if (reply == null) Thread.Sleep(100); }
            Ok(reply != null && reply.StartsWith("ok ") && reply.Contains("Net"), "pipe: answers over the named pipe");
            // status.json
            Family.WriteStatus(c.StatusJson()); var sf = Path.Combine(Dir, "status.json"); madeFiles.Add(sf); madeFiles.Add(sf + ".tmp");
            var sj = File.ReadAllText(sf);
            Ok(sj.Contains("\"app\":\"Net\"") && sj.Contains("\"running\":true") && !Regex.IsMatch(sj, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}") && !sj.Contains("Made-up network"), "status.json: written, numbers only");
            var w = new DateTime(2026, 1, 1); var until2 = DateTime.UtcNow.AddSeconds(25);
            while (c.E.Diagnosing && DateTime.UtcNow < until2) Thread.Sleep(200);
            c.StopForTests(); Family.Stopping = true;
        }

        // ---------------- every page draws (made-up data, like --snap), light and dark
        static void Pages()
        {
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                var c = Snaps.Seeded(); var mw = new MainWindow(c);
                bool all = true;
                foreach (var p in Controller.PageIds)
                {
                    mw.Go(p);
                    var content = (UIElement)mw.Content; mw.Content = null; var host = new System.Windows.Controls.Border { Width = 1100, Child = content };
                    host.Measure(new Size(1100, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
                    var text = Texts(host);
                    if (text.Any(x => x.StartsWith("Couldn't draw"))) { all = false; Console.WriteLine("  page failed: " + p); }
                    mw.Content = host.Child; host.Child = null;
                }
                Ok(all, "every page draws (" + (light ? "light" : "dark") + ")");
                mw.Go("overview");
                var c2 = (UIElement)mw.Content; mw.Content = null; var h2 = new System.Windows.Controls.Border { Width = 1100, Child = c2 }; h2.Measure(new Size(1100, double.PositiveInfinity)); h2.Arrange(new Rect(h2.DesiredSize));
                var ov = Texts(h2);
                Ok(ov.Count(x => x == "Overview") == 1 && ov.Contains("Diagnose now") && ov.Contains("DOWNLOAD") && ov.Contains("PACKET LOSS") && ov.Any(x => x.StartsWith("Down ")), "v1.1: the title once, Diagnose now, the dashboard tiles and the status bar (" + (light ? "light" : "dark") + ")");
                Ok(!ov.Any(x => x.Contains("Made-up network")) && ov.Any(x => x.StartsWith("Wi-Fi - signal 78%")), "overview: 'Wi-Fi' + signal, the network name hidden by default");
                mw.Content = h2.Child; h2.Child = null;
                c.S.ShowNetworkName = true; c.E.Wifi = c.E.Net.Wifi(c.E.Physical, true); mw.Go("overview");
                var c3 = (UIElement)mw.Content; mw.Content = null; var h3 = new System.Windows.Controls.Border { Width = 1100, Child = c3 }; h3.Measure(new Size(1100, double.PositiveInfinity)); h3.Arrange(new Rect(h3.DesiredSize));
                Ok(Texts(h3).Any(x => x.Contains("Made-up network")), "overview: the network name when 'show network name' is ticked");
                mw.Content = h3.Child; h3.Child = null;
                // 1.7: every page has its icon in the bar on the left, and all of them show at the smallest window
                double last = 0, room = 0; bool icons = false; string names = "", end = "";
                Snap.Save(mw, Path.Combine(Dir, "rail.png"), mw.MinWidth, mw.MinHeight - 40, v =>
                {
                    var rail = Find<Rail>(v).First(); rail.Fit(); rail.UpdateLayout(); room = rail.ActualHeight - rail.End.ActualHeight;
                    var ps = rail.Pages.Children.OfType<RailButton>().ToList(); var es = rail.End.Children.OfType<RailButton>().ToList(); icons = ps.Concat(es).All(b => b.Icon != null && b.Visibility == Visibility.Visible);
                    names = string.Join(",", ps.Select(b => (string)b.Content)); end = string.Join(",", es.Select(b => (string)b.Content)); last = ps.Last().TranslatePoint(new Point(0, ps.Last().ActualHeight), rail).Y;
                });
                File.Delete(Path.Combine(Dir, "rail.png"));
                Ok(icons && names == "Overview,Apps,Ping,Diagnose,Timeline,History" && end == "More,Settings" && last > 100 && last <= room, "1.7 rail: every page has an icon and fits at the smallest window (" + Math.Round(last) + " of " + Math.Round(room) + ", " + (light ? "light" : "dark") + ")");
                mw.CloseForReal(); c.E.Dispose();
            }
        }
        static List<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            var l = new List<T>(); if (root is T) l.Add((T)root);
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++) l.AddRange(Find<T>(System.Windows.Media.VisualTreeHelper.GetChild(root, i)));
            return l;
        }
        static List<string> Texts(DependencyObject root)
        {
            var l = new List<string>();
            if (root is System.Windows.Controls.TextBlock) l.Add(((System.Windows.Controls.TextBlock)root).Text);
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++) l.AddRange(Texts(System.Windows.Media.VisualTreeHelper.GetChild(root, i)));
            return l;
        }

        static void Cleanup()
        {
            foreach (var f in madeFiles.Concat(new[] { Path.Combine(Dir, "notice.log"), Path.Combine(Dir, "settings.json"), Path.Combine(Dir, "timeline.csv.tmp") }).Distinct())
                try { if (File.Exists(f)) File.Delete(f); } catch { }
            foreach (var d in madeDirs.OrderByDescending(x => x.Length))
                try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); else if (Directory.Exists(d)) Console.WriteLine("left behind (not empty): " + d); } catch { }
        }
    }
}
