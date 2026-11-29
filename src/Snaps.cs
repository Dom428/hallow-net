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
                shot("timeline", "timeline"); narrow("timeline", "timeline");
                shot("history", "history"); narrow("history", "history");
                shot("settings", "settings"); narrow("settings", "settings");
                // 1.2: ping history per game, the upload limit dialog, the connection report
                mw.HistoryView = "games"; shot("history", "history-games"); narrow("history", "history-games");
                mw.HistoryGame = "valorant-win64-shipping"; shot("history", "history-game"); narrow("history", "history-game"); mw.HistoryGame = null; mw.HistoryView = "day";
                var lim = LimitDialog.Build("OneDrive", "OneDrive.exe", 0, k => { });
                Snap.Save(lim, Path.Combine(into, "dialog-limit.png"), lim.Width, 0); lim.Close();
                var lim2 = LimitDialog.Build("OneDrive", "OneDrive.exe", 1024, k => { });
                Snap.Save(lim2, Path.Combine(into, "dialog-limit-change.png"), lim2.Width, 0); lim2.Close();
                mw.Go("apps"); mw.AppDetail = "onedrive"; shot("apps", "apps-detail-limit"); mw.AppDetail = null;
                shot("report", "report"); narrow("report", "report");
                // the dialogs: the update question and the small notice (drawn, never shown)
                var ask = Dialog.Build("Install Hallow Net v1.2 now?", Controller.UpdateQuestion, "Update now", "Not now");
                Snap.Save(ask, Path.Combine(into, "dialog-update.png"), ask.Width, 0); ask.Close();
                var note = new Notice(); note.SetMessage("heart-pulse", "Ping spike: 210 ms to VALORANT's server (usually 33 ms).");
                Snap.Save(note, Path.Combine(into, "notice.png"), 440, 0); note.Close();
                c.E.Helper.State = HelperStates.Off; c.S.Helper = HelperModes.Off; c.E.Helper.Last = null;
                c.E.RefreshApps();
                shot("apps", "apps-no-helper");
                shot("settings", "settings-helper-off");
                mw.CloseForReal();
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
            return c;
        }
    }
}
