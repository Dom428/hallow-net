// Hallow Net - "--snap <folder>": every page drawn to PNGs in <folder>\dark and <folder>\light (v1.1: plus the narrowest window, a check
// in progress, the update question and the small notice), from made-up data only: FakeNet's invented adapters and
// apps, FakePinger's scripted replies, a made-up helper stream, 24 invented hours of history. Nothing is pinged, saved or started.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows;

namespace HallowNet
{
    public static class Snaps
    {
        public static readonly DateTime When = new DateTime(2026, 11, 27, 21, 40, 0, DateTimeKind.Local);

        public static void All(Application app, string dir)
        {
            Directory.CreateDirectory(dir);
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Accent.Hex = Accent.Own; Program.LoadTheme(app);
                var look = light ? "light" : "dark"; var into = Path.Combine(dir, look);
                var c = Seeded();
                var mw = new MainWindow(c);
                Action<string, string> shot = (page, name) => { mw.Go(page); Snap.Save(mw, Path.Combine(into, name + ".png"), 1100, 0); };
                Action<string, string> narrow = (page, name) => { mw.Go(page); Snap.Save(mw, Path.Combine(into, name + "-narrow.png"), mw.MinWidth, 0); };
                Action<string, string> window = (page, name) => { mw.Go(page); Snap.Save(mw, Path.Combine(into, name + "-window.png"), 1100, 800); };
                shot("overview", "overview"); narrow("overview", "overview"); window("overview", "overview");
                shot("apps", "apps"); narrow("apps", "apps");
                mw.AppSort = AppSorts.Down; shot("apps", "apps-by-download"); mw.AppSort = AppSorts.Connections;
                mw.AppDetail = "valorant-win64-shipping";
                mw.SetNames(new Dictionary<string, string> { { "203.0.113.50", "match-eu-7.game.example" }, { "198.51.100.77", "login.game.example" } });
                shot("apps", "apps-detail"); mw.AppDetail = null;
                shot("ping", "ping"); narrow("ping", "ping");
                foreach (var kind in new[] { "good", "wifi", "isp", "internet", "game", "vpn" })
                {
                    var d = Verdict(kind); c.E.Diag = d; c.E.LastVerdict = d.Result;
                    shot("diagnose", "diagnose-" + kind);
                    if (kind == "isp") narrow("diagnose", "diagnose-isp");
                }
                var keep = c.E.Diag;
                c.E.Diag = new DiagnosisRun { Progress = 45, Step = "Pinging your router, your ISP and the game side by side" };
                window("diagnose", "diagnose-running");
                c.E.Diag = keep;
                // 1.4: check under load - finished on the internet line (with two earlier checks), at home, with no download running,
                // with most pings lost, and one in progress
                lock (c.E.LoadHistory)
                {
                    c.E.LoadHistory.Clear();
                    var e1 = LoadCheck("bloat").Result; e1.When = When.AddMinutes(-190); c.E.LoadHistory.Add(e1);
                    var e2 = LoadCheck("good").Result; e2.When = When.AddMinutes(-35); c.E.LoadHistory.Add(e2);
                }
                // 1.5: an earlier upload check (grade D on the line) beside the download grade, and the made-up weeks in load.csv
                var up0 = LoadCheck("up-line").Result; up0.When = When.AddMinutes(-60); c.E.LastUpload = up0;
                foreach (var lk in new[] { "line", "home", "none", "lost" })
                {
                    var lr = LoadCheck(lk); c.E.Load = lr; c.E.LastLoad = lr.Result;
                    lock (c.E.LoadHistory) c.E.LoadHistory.Add(lr.Result);
                    shot("diagnose", "diagnose-load-" + lk);
                    if (lk == "line") narrow("diagnose", "diagnose-load-line");
                    lock (c.E.LoadHistory) c.E.LoadHistory.Remove(lr.Result);
                }
                var keepLoad = c.E.Load;
                c.E.Load = new LoadCheckRun { Progress = 62, Loaded = true, Step = "Under load - start your download now if it isn't running (30 seconds)" };
                shot("diagnose", "diagnose-load-running");
                // 1.5: upload checks - finished on the line (the latest, so it's the one shown), at home, with no upload running, and one in progress
                c.E.LastLoad = LoadCheck("line").Result;
                foreach (var uk in new[] { "up-line", "up-home", "up-none" })
                {
                    var ur = LoadCheck(uk); c.E.Load = ur; c.E.LastUpload = ur.Result; ur.Result.When = When.AddMinutes(1);
                    lock (c.E.LoadHistory) c.E.LoadHistory.Add(ur.Result);
                    shot("diagnose", "diagnose-load-" + uk);
                    if (uk == "up-line") { narrow("diagnose", "diagnose-load-up-line"); window("diagnose", "diagnose-load-up-line"); }
                    lock (c.E.LoadHistory) c.E.LoadHistory.Remove(ur.Result);
                }
                c.E.Load = new LoadCheckRun { Progress = 30, Loaded = false, Upload = true, Step = "Measuring idle first - keep the upload paused for 20 seconds" };
                shot("diagnose", "diagnose-load-up-running");
                // 1.5: nothing checked yet and nothing kept (a fresh install)
                var keptRows = c.E.LoadBook.List(); c.E.LoadBook.Clear(); var kd = c.E.LastLoad; var ku = c.E.LastUpload; List<LoadResult> kh; lock (c.E.LoadHistory) { kh = c.E.LoadHistory.ToList(); c.E.LoadHistory.Clear(); }
                c.E.Load = null; c.E.LastLoad = null; c.E.LastUpload = null;
                shot("diagnose", "diagnose-load-empty");
                foreach (var row in keptRows) c.E.LoadBook.AddRow(row); c.E.LastLoad = kd; c.E.LastUpload = up0; lock (c.E.LoadHistory) c.E.LoadHistory.AddRange(kh);
                c.E.Load = keepLoad; c.E.LastLoad = keepLoad.Result;
                shot("timeline", "timeline"); narrow("timeline", "timeline");
                shot("history", "history"); narrow("history", "history");
                shot("settings", "settings"); narrow("settings", "settings");
                // 1.2: ping history per game, the upload limit dialog, the connection report
                mw.HistoryView = "games"; shot("history", "history-games"); narrow("history", "history-games");
                mw.HistoryGame = "valorant-win64-shipping"; shot("history", "history-game"); narrow("history", "history-game"); mw.HistoryGame = null; mw.HistoryView = "day";
                // 1.3: per-app history - on with made-up minutes, and off with nothing kept (the default); the delete question
                mw.HistoryView = "apps"; shot("history", "history-apps"); narrow("history", "history-apps");
                var keptApps = c.E.AppHistory.Minutes.ToList(); c.E.AppHistory.Minutes.Clear(); c.S.KeepAppHistory = false;
                shot("history", "history-apps-off"); narrow("history", "history-apps-off");
                c.E.AppHistory.Minutes.AddRange(keptApps); c.S.KeepAppHistory = true; mw.HistoryView = "day";
                var del = Dialog.Build("Delete the per-app history?", "The busiest apps of 1310 minutes (7 apps) are removed from this PC. You can undo it until Hallow Net closes - after that it's gone for good.", "Delete", "Keep it");
                Snap.Save(del, Path.Combine(into, "dialog-delete-apps.png"), del.Width, 0); del.Close();
                var lim = LimitDialog.Build("OneDrive", "OneDrive.exe", 0, k => { });
                Snap.Save(lim, Path.Combine(into, "dialog-limit.png"), lim.Width, 0); lim.Close();
                var lim2 = LimitDialog.Build("OneDrive", "OneDrive.exe", 1024, k => { });
                Snap.Save(lim2, Path.Combine(into, "dialog-limit-change.png"), lim2.Width, 0); lim2.Close();
                mw.Go("apps"); mw.AppDetail = "onedrive"; shot("apps", "apps-detail-limit"); mw.AppDetail = null;
                shot("report", "report"); narrow("report", "report");
                // 1.6: the outage log - 30 / 7 / 90 made-up days, an outage going on, and a fresh install
                mw.HistoryView = "outages"; shot("history", "history-outages"); narrow("history", "history-outages");
                mw.OutageDays = 7; shot("history", "history-outages-7"); mw.OutageDays = 90; shot("history", "history-outages-90"); narrow("history", "history-outages-90"); mw.OutageDays = 30;
                var noVpn = c.E.Vpn; c.E.Vpn = new VpnState { Running = true, Connected = true }; shot("history", "history-outages-vpn"); c.E.Vpn = noVpn;
                c.E.Outages.Seed(When.ToUniversalTime(), new OutageDay[0], new OutageRow[0]); shot("history", "history-outages-empty"); SeedOutages(c.E.Outages); mw.HistoryView = "day";
                // the dialogs: the update question and the small notice (drawn, never shown)
                var ask = Dialog.Build("Install Hallow Net v1.2 now?", Controller.UpdateQuestion, "Update now", "Not now");
                Snap.Save(ask, Path.Combine(into, "dialog-update.png"), ask.Width, 0); ask.Close();
                var note = new Notice(); note.SetMessage("heart-pulse", "Ping spike: 210 ms to VALORANT's server (usually 33 ms).");
                Snap.Save(note, Path.Combine(into, "notice.png"), 440, 0); note.Close();
                c.E.Helper.State = HelperStates.Off; c.S.Helper = HelperModes.Off; c.E.Helper.Last = null;
                c.E.RefreshApps();
                shot("apps", "apps-no-helper");
                shot("settings", "settings-helper-off");
                // 1.3: no helper, and the game opens a new UDP port (its match socket) together with a new TCP connection: that one is
                // pinged as the likely match server. Made-up rows in FakeNet's tables only.
                var fn = (FakeNet)c.E.Net; var fp = (FakePinger)c.E.Pinger;
                fp.Script["203.0.113.80"] = k => 41 + ((k * 7919) % 10) * 0.6;
                var mt = When.AddSeconds(-120); c.E.Now = () => mt;
                lock (fn.UdpRows) fn.UdpRows.Add(new UdpEp { Pid = 2100, Local = FakeNet.A("0.0.0.0"), LocalPort = 61240 });
                lock (fn.TcpRows) fn.TcpRows.Add(new TcpConn { Pid = 2100, Local = FakeNet.A("192.168.1.42"), LocalPort = 50990, Remote = FakeNet.A("203.0.113.80"), RemotePort = 7090, State = 5 });
                for (int i = 0; i <= 120; i++) { mt = When.AddSeconds(-120 + i); if (i % 5 == 0) c.E.RefreshApps(); c.E.UpdateTargets(); c.E.Pings.ProbeAll(); }
                shot("ping", "ping-match"); narrow("ping", "ping-match");
                mw.Go("apps"); mw.AppDetail = "valorant-win64-shipping"; shot("apps", "apps-detail-match"); mw.AppDetail = null;
                // ...and when no connection opened with it: the Ping page says it's in a match but there's nothing to ping
                lock (fn.TcpRows) fn.TcpRows.RemoveAll(x => x.LocalPort == 50990 || x.Pid == 2100);
                mt = mt.AddSeconds(5); c.E.RefreshApps(); c.E.UpdateTargets();
                shot("ping", "ping-match-none");
                mw.CloseForReal();
                // 1.5: a network with no IPv4 route to the internet (only IPv6): the public target becomes 2606:4700:4700::1111
                var c6 = Seeded(); var n6 = (FakeNet)c6.E.Net; var p6 = (FakePinger)c6.E.Pinger;
                n6.NoV4Route = true; n6.NoV6Route = false;
                n6.List[0].Info.Addresses.Add(FakeNet.A("2001:db8:5:1::42")); n6.List[0].Info.Gateways.Add(FakeNet.A("fe80::1"));
                p6.Script[PublicPick.V6] = k => k % 113 == 60 ? 88 : 17 + ((k * 31) % 10) * 0.4;
                var t6 = When.AddSeconds(-300); c6.E.Now = () => t6;
                for (int i = 0; i < 300; i++) { t6 = When.AddSeconds(-300 + i); n6.Advance(1); c6.E.Tick(); c6.E.Pings.ProbeAll(); }
                var mw6 = new MainWindow(c6);
                mw6.Go("ping"); Snap.Save(mw6, Path.Combine(into, "ping-v6.png"), 1100, 0);
                mw6.Go("settings"); Snap.Save(mw6, Path.Combine(into, "settings-v6.png"), 1100, 0); Snap.Save(mw6, Path.Combine(into, "settings-v6-narrow.png"), mw6.MinWidth, 0);
                mw6.CloseForReal();
            }
            Console.WriteLine("Snapshots in " + dir);
        }

        // 1.2: invented sessions - an evening slump for VALORANT, a steady Rocket League, one lossy CS2 night
        public static void SeedGames(GameHistoryBook book)
        {
            var rnd = new Random(12);
            Action<string, string, int, int, int, double, double, bool> add = (key, name, daysAgo, hour, minutes, basePing, lossPct, eveningSlump) =>
            {
                var start = When.Date.AddDays(-daysAgo).AddHours(hour).AddMinutes(rnd.Next(0, 50)).ToUniversalTime();
                var s = new GameSession { Key = key, Name = name, Start = start, End = start.AddMinutes(minutes) };
                var all = new List<double>(); double worst = 0; DateTime worstAt = start; int sent = 0, lost = 0, spikes = 0;
                for (int m = 0; m < minutes; m++)
                {
                    int h = start.AddMinutes(m).ToLocalTime().Hour;
                    double bump = (eveningSlump && h >= 20 && h < 23 ? 14 + rnd.NextDouble() * 10 : 0) + (rnd.NextDouble() < 0.03 ? 25 + rnd.Next(60) : 0);
                    var mm = new List<double>();
                    for (int k = 0; k < 60; k++)
                    {
                        sent++;
                        if (rnd.NextDouble() < lossPct / 100) { lost++; mm.Add(double.NaN); continue; }
                        double v = basePing + bump + rnd.NextDouble() * 6 + (bump > 30 && rnd.NextDouble() < 0.3 ? bump : 0) + (rnd.NextDouble() < 0.004 ? 120 + rnd.Next(80) : 0);
                        if (v > basePing + 80) spikes++;
                        mm.Add(v); all.Add(v); if (v > worst) { worst = v; worstAt = start.AddMinutes(m).AddSeconds(k); }
                    }
                    s.MinuteP95.Add(PingStats.Compute(mm).P95);
                }
                var st = PingStats.Compute(all);
                s.Sent = sent; s.Lost = lost; s.Spikes = spikes; s.AvgMs = all.Average(); s.P50 = st.P50; s.P95 = st.P95; s.Jitter = st.Jitter; s.WorstMs = worst; s.WorstAt = worstAt;
                book.Sessions.Add(s);
            };
            book.Sessions.Clear();
            foreach (var d in new[] { 19, 16, 13, 11, 8, 6, 4, 2, 1, 0 }) add("valorant-win64-shipping", "VALORANT", d, d == 0 ? 18 : d % 2 == 0 ? 20 : 17, 70 + rnd.Next(80), 30, 0.2, true);
            foreach (var d in new[] { 15, 9, 5, 3 }) add("rocketleague", "Rocket League", d, 15, 40 + rnd.Next(40), 22, 0.05, false);
            add("cs2", "Counter-Strike 2", 12, 21, 95, 38, 2.6, false); add("cs2", "Counter-Strike 2", 7, 20, 60, 36, 0.4, false);
        }

        // a finished 20-second check on a scripted network (no sleeping, no packets)
        public static DiagnosisRun Verdict(string kind)
        {
            var p = FakePinger.Scenario(kind);
            var d = new DiagnosisRun { Pinger = p, Fast = true, Now = () => When, Gateway = IPAddress.Parse("192.168.1.1"), PublicTarget = IPAddress.Parse("1.1.1.1"), PublicLabel = "1.1.1.1",
                GameTarget = IPAddress.Parse("203.0.113.50"), GameName = "VALORANT", WiFi = true, VpnOn = kind == "vpn", OutsideSource = kind == "vpn" ? IPAddress.Parse("192.168.1.42") : null };
            d.Run();
            return d;
        }

        // 1.4: a finished check under load on a scripted network (no sleeping, no packets, no download): the pings and the receive
        // counter switch from idle to loaded when the run does. Kinds: good (A), line (bufferbloat on the internet line), home (the
        // Wi-Fi fills up), bloat (F by rise), lossy (D with lost pings), lost (most pings lost), none (no download running)
        // 1.5: "up-<kind>" = the same while the user's own upload runs (the send counter: about 2.2 MB/s, 30 KB/s for "up-none")
        public static LoadCheckRun LoadCheck(string kind)
        {
            bool up = kind.StartsWith("up-"); if (up) kind = kind.Substring(3);
            var p = new FakePinger(); var tr = new FakeTraffic();
            var run = new LoadCheckRun { Pinger = p, Traffic = tr, Fast = true, Now = () => When, Router = IPAddress.Parse("192.168.1.1"), Public = IPAddress.Parse("1.1.1.1"), PublicLabel = "1.1.1.1", WiFi = true, Upload = up };
            Func<double, double, Func<int, double>> steady = (b, w) => k => b + w * ((k * 7919) % 10) / 10.0;
            Func<int, double> gwIdle = steady(2.5, 1.5), pubIdle = steady(15, 3), gwLoad = gwIdle, pubLoad = pubIdle;
            switch (kind)
            {
                case "good": gwLoad = steady(3, 1.5); pubLoad = steady(17, 3); break;
                case "line": gwLoad = steady(3.5, 2); pubLoad = up ? steady(95, 20) : steady(58, 14); break;
                case "home": gwLoad = steady(40, 12); pubLoad = steady(55, 14); break;
                case "bloat": gwLoad = steady(4, 2); pubLoad = steady(260, 60); break;
                case "lossy": gwLoad = steady(4, 2); pubLoad = k => k % 5 == 4 ? double.NaN : 140 + 30 * ((k * 7919) % 10) / 10.0; break;
                case "lost": gwLoad = steady(4, 2); pubLoad = k => k % 4 == 0 ? 300 : double.NaN; break;
            }
            p.Script["192.168.1.1"] = k => run.Loaded ? gwLoad(k) : gwIdle(k);
            p.Script["1.1.1.1"] = k => run.Loaded ? pubLoad(k) : pubIdle(k);
            tr.Bytes = 8.2e9; tr.KBpsAt = k => run.Loaded && !up ? (kind == "none" ? 45 : 6200 + 300 * ((k * 31) % 7) / 7.0) : 18;
            tr.UpBytes = 1.1e9; tr.UpKBpsAt = k => run.Loaded && up ? (kind == "none" ? 30 : 2200 + 150 * ((k * 31) % 7) / 7.0) : 6;
            run.Run();
            return run;
        }

        // a controller on made-up data (memory only - never saved, nothing pinged or started)
        public static Controller Seeded()
        {
            var t = When.AddSeconds(-300);
            var net = FakeNet.Sample(); net.Auto = false; net.Clock = () => t.ToUniversalTime();
            var pinger = FakePinger.Scenario("spiky");
            var procs = new FakeProcesses();
            foreach (var kv in net.Procs) procs.Procs.Add(new ProcInfo { Pid = kv.Key, Name = (kv.Value.Item1 ?? "").ToLowerInvariant(), Path = kv.Value.Item2 });
            var c = new Controller(true, net, pinger, procs);
            var e = c.E;
            e.Now = () => t; e.FullScreenNow = () => false;
            e.Games.Extra = () => new[] { "valorant-win64-shipping" };
            e.VpnSource = () => new VpnState { Running = true, Connected = false };
            e.TorrentsSource = () => new TorrentsState { Running = true, DownKBps = 1240, UpKBps = 310, Active = 2 };
            c.S.Helper = HelperModes.Session; e.Helper.State = HelperStates.On; e.Helper.Since = When.AddMinutes(-42);
            var agg = new Aggregator(); var rnd = new Random(3);
            var wifi = net.List[0];
            for (int i = 0; i < 300; i++)
            {
                t = When.AddSeconds(-300 + i);
                double s = i;
                wifi.DownKBps = Math.Max(60, 520 + 380 * Math.Sin(s / 23.0) + 260 * Math.Sin(s / 5.3) + (i > 180 && i < 230 ? 2600 : 0));
                wifi.UpKBps = Math.Max(10, 46 + 30 * Math.Sin(s / 9.0));
                net.Advance(1);
                foreach (var ev in FakeNet.HelperEvents(rnd)) agg.Add(ev);
                e.Helper.Take(agg.Take(t.ToUniversalTime()));
                e.Tick();
                e.Pings.ProbeAll();
            }
            e.WantApps = true; e.RefreshApps();
            // 24 made-up hours of history: an evening game, a lossy stretch in the afternoon
            var nowM = HistoryBook.MinuteOf(When.ToUniversalTime());
            e.History.Minutes.Clear();
            for (long m = nowM - HistoryBook.KeepMinutes + 1; m <= nowM; m++)
            {
                int ago = (int)(nowM - m); double hour = (When.AddMinutes(-ago)).TimeOfDay.TotalHours;
                bool gaming = ago < 95 && ago > 5 || (ago > 600 && ago < 680);
                bool bad = ago > 380 && ago < 420;
                double basePing = 16 + 3 * Math.Sin(m / 40.0) + (hour > 19 && hour < 23 ? 6 : 0);
                e.History.Minutes.Add(new MinuteSample { Minute = m, PingP95 = (hour > 1.5 && hour < 7) ? double.NaN : basePing + (bad ? 60 + (m % 7) * 9 : (m % 37 == 0 ? 45 : 0)), LossPct = (hour > 1.5 && hour < 7) ? double.NaN : bad ? 3 + (m % 5) : (m % 53 == 0 ? 2 : 0),
                    DownKBps = (hour > 1.5 && hour < 7) ? 2 : Math.Max(5, 300 + 250 * Math.Sin(m / 17.0) + (ago > 200 && ago < 240 ? 5200 : 0)), UpKBps = (hour > 1.5 && hour < 7) ? 1 : 40 + 20 * Math.Sin(m / 11.0), Gaming = gaming });
            }
            // the timeline
            e.Alerts.Clear();
            Action<int, string, string, bool> ev2 = (minsAgo, kind, text, game) => e.Alerts.Timeline.Add(new TimelineEvent { T = When.AddMinutes(-minsAgo), Kind = kind, Text = text, DuringGame = game });
            ev2(700, EventKinds.Vpn, "Hallow VPN connected (fast tunnel).", false);
            ev2(690, EventKinds.Vpn, "Hallow VPN disconnected.", false);
            ev2(680, EventKinds.Game, "VALORANT started.", true);
            ev2(655, EventKinds.Spike, "Ping spike: 188 ms to VALORANT's server (usually 33 ms).", true);
            ev2(600, EventKinds.Game, "VALORANT ended.", false);
            ev2(410, EventKinds.Loss, "Losing 6% of pings to the public target (1.1.1.1).", false);
            ev2(398, EventKinds.Diag, "Check: It's your internet connection (your ISP).", false);
            ev2(240, EventKinds.Switch, "Network: switched to Wi-Fi", false);
            ev2(95, EventKinds.Game, "VALORANT started.", true);
            ev2(71, EventKinds.Spike, "Ping spike: 210 ms to VALORANT's server (usually 33 ms).", true);
            ev2(64, EventKinds.Download, "Steam started a big download (6.4 MB/s) while you're gaming.", true);
            ev2(40, EventKinds.Spike, "3 pings in a row lost to VALORANT's server.", true);
            ev2(6, EventKinds.Game, "VALORANT ended.", false);
            ev2(3, EventKinds.Helper, "Per-app bandwidth: helper starting.", false);
            // 1.2: made-up game sessions over the last 3 weeks, and one upload limit (never applied - --snap never elevates)
            SeedGames(e.GameBook);
            c.S.Limits.Add(new AppLimit { Exe = "OneDrive.exe", Name = "OneDrive", KBps = 1024, SetAt = When.AddMinutes(-25).ToString("s"), BootAt = QosLimits.BootStamp() });
            ConnectionReport.Os = () => "Windows 11 (build 26100)";
            // 1.3: per-app history switched on with 24 invented hours, and an account that's in Performance Log Users (made up)
            c.S.KeepAppHistory = true; SeedApps(e.AppHistory, nowM);
            TraceRights.GroupSids = () => new[] { "S-1-1-0", "S-1-5-32-545", TraceRights.PerformanceLogUsers };
            // 1.5: seven made-up weeks of checks under load (load.csv): downloads getting better after a router change, uploads bad
            SeedLoads(e.LoadBook);
            SeedOutages(e.Outages);   // 1.6
            return c;
        }

        // 1.6: an invented outage log: 75 days, the PC on from the afternoon to midnight (some mornings), a line that drops most in the
        // evening, one evening the router hung, one night the PC restarted in the middle
        public static void SeedOutages(OutageBook book)
        {
            var rnd = new Random(8); var days = new List<OutageDay>(); var rows = new List<OutageRow>(); var first = When.Date.AddDays(-74);
            for (int k = 0; k < 75; k++)
            {
                var date = first.AddDays(k); if (k == 30 || k == 31 || k == 32 || k == 58) continue;   // away
                var d = new OutageDay { Date = date, Unclear = 40 + rnd.Next(60), NoLink = k % 9 == 0 ? 600 : 0 };
                int from = k % 3 == 0 ? 9 : 15; for (int h = from; h < 24; h++) if (date.AddHours(h) < When) d.Up[h] = date.AddHours(h + 1) > When ? 2400 : 3600;
                days.Add(d);
                Action<int, int, int, string, bool> add = (h, m, sec, where, spell) =>
                {
                    var a = date.AddHours(h).AddMinutes(m).AddSeconds(rnd.Next(0, 60)); if (a.AddSeconds(sec) > When || d.Up[h] <= 0) return; var u = a.ToUniversalTime();
                    rows.Add(new OutageRow { Start = u, End = u.AddSeconds(sec), Seconds = sec, Spell = spell, Where = where, Link = Kinds.WiFi, Targets = 1, Sent = spell ? sec : 0, Lost = spell ? sec * (14 + rnd.Next(25)) / 100 : 0, RouterOk = where == OutageWhere.Line ? sec : 0, RouterLost = where == OutageWhere.Home ? sec : 0 });
                    if (!spell) { double left = sec; int hh = h; while (left > 0 && hh < 24) { var t = Math.Min(left, 3600 - (hh == h ? m * 60 : 0)); d.Up[hh] = Math.Max(0, d.Up[hh] - t); d.Down[hh] += t; left -= t; hh++; } }
                };
                if (k % 7 == 2 || k == 66 || k == 71) add(20, rnd.Next(0, 50), 40 + rnd.Next(400), OutageWhere.Line, false);
                if (k % 11 == 3) add(21, rnd.Next(0, 40), 15 + rnd.Next(60), OutageWhere.Line, false);
                if (k == 69) add(19, 12, 3100, OutageWhere.Line, false);
                if (k == 61) add(17, 5, 190, OutageWhere.Home, false);
                if (k % 13 == 4) add(16, rnd.Next(0, 50), 14 + rnd.Next(30), OutageWhere.Line, false);
                if (k == 60 || k == 70 || k == 73)
                {
                    // three evenings behind the VPN: the line or its server, once the tunnel only
                    int sec = k == 60 ? 260 : k == 70 ? 95 : 41; var u = date.AddHours(18).AddMinutes(7).ToUniversalTime(); d.Vpn += sec; d.Up[18] -= sec;
                    rows.Add(new OutageRow { Start = u, End = u.AddSeconds(sec), Seconds = sec, Vpn = true, Link = Kinds.Ethernet, RouterOk = sec, Where = k == 70 ? OutageWhere.VpnTrouble : OutageWhere.Vpn, ServerOk = k == 70 ? 20 : 0, ServerLost = k == 73 ? 9 : 0, EndSeen = k != 60 });
                }
                if (k % 6 == 1) add(20 + rnd.Next(0, 3), rnd.Next(0, 50), 60 + rnd.Next(300), k % 12 == 1 ? OutageWhere.Home : OutageWhere.Line, true);
            }
            var cut = rows.Where(r => !r.Spell).OrderBy(r => r.Start).Last(r => r.Where == OutageWhere.Line); cut.HiddenSeconds = 95; cut.End = cut.End.AddSeconds(95);
            book.Seed(days[0].Date.AddHours(9).ToUniversalTime(), days, rows);
        }

        // 1.5: invented checks under load - a few a week for 7 weeks; the download grade improves (an SQM router, 3 weeks ago), the
        // upload stays on the line; a couple of checks where nothing was running
        public static void SeedLoads(LoadBook book)
        {
            book.Clear(); var rnd = new Random(5);
            var start = LoadBook.WeekStart(When).AddDays(-42);
            for (int w = 0; w < 7; w++)
                for (int k = 0; k < 2 + (w % 3); k++)
                {
                    var t = start.AddDays(7 * w + rnd.Next(0, 6)).AddHours(18 + rnd.Next(0, 5)).AddMinutes(rnd.Next(0, 60));
                    if (t > When) continue;
                    bool upl = k == 1 && w % 2 == 0;
                    double rise = upl ? 70 + rnd.Next(0, 90) : w < 4 ? 35 + rnd.Next(0, 60) : 2 + rnd.Next(0, 18);
                    bool none = k == 2 && w == 3;
                    book.AddRow(new LoadRow { T = t, Upload = upl, Grade = none ? null : LoadGrades.Of(rise), RiseMs = none ? double.NaN : rise, RouterRiseMs = none ? double.NaN : 1 + rnd.Next(0, 3), Where = none ? LoadWhere.Unknown : rise < 5 ? LoadWhere.None : LoadWhere.Line, AvgKBps = none ? 40 : upl ? 2200 : 6100, NoLoad = none });
                }
        }

        // 1.3: invented per-app minutes matching the invented day: browsing, music, the evening games with voice chat, Steam's big
        // download in the afternoon, OneDrive's backups - the busiest 5 of each minute, like the real roll-up keeps
        public static void SeedApps(AppHistoryBook book, long nowM)
        {
            var rnd = new Random(21); book.Minutes.Clear();
            for (long m = nowM - AppHistoryBook.KeepMinutes + 1; m <= nowM; m++)
            {
                int ago = (int)(nowM - m); double hour = When.AddMinutes(-ago).TimeOfDay.TotalHours;
                if (hour > 1.5 && hour < 7) continue;
                bool gaming = ago < 95 && ago > 5 || (ago > 600 && ago < 680);
                var l = new List<AppMinute>();
                Action<string, string, double, double> add = (key, name, downKBps, upKBps) => { if (downKBps + upKBps > 0.5) l.Add(new AppMinute { Minute = m, Key = key, Name = name, In = (long)(downKBps * 1024 * 60), Out = (long)(upKBps * 1024 * 60) }); };
                if (!gaming && hour > 9) add("firefox", "Firefox", 90 + 220 * rnd.NextDouble() * (rnd.NextDouble() < 0.2 ? 4 : 1), 8 + 10 * rnd.NextDouble());
                if (hour > 10 && hour < 19) add("spotify", "Spotify", 20 + 4 * rnd.NextDouble(), 1);
                if (gaming) { add("valorant-win64-shipping", "VALORANT", 48 + 14 * rnd.NextDouble(), 22 + 6 * rnd.NextDouble()); add("discord", "Discord", 28 + 8 * rnd.NextDouble(), 26 + 8 * rnd.NextDouble()); }
                if (ago > 200 && ago < 240) add("steam", "Steam", 5000 + 400 * rnd.NextDouble(), 30);
                else if (rnd.NextDouble() < 0.08) add("steam", "Steam", 30 * rnd.NextDouble(), 2);
                if (m % 47 < 6) add("onedrive", "OneDrive", 4, 260 + 120 * rnd.NextDouble());
                add("system", "System", 2 + 3 * rnd.NextDouble(), 1 + rnd.NextDouble());
                if (rnd.NextDouble() < 0.3) add("svchost", "Host Process for Windows Services", 3 * rnd.NextDouble(), rnd.NextDouble());
                book.Minutes.AddRange(l.OrderByDescending(x => x.Total).Take(AppHistoryBook.TopPerMinute));
            }
        }
    }
}
