// Hallow Net 1.6 tests - the outage log: made-up seconds and a fake clock into the pure logic, then the whole engine on the fake network
// with scripted pings. No packets, no clipboard, files only in the test folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;

namespace HallowNet.Tests
{
    public static partial class Run
    {
        // a watched line, second by second
        class Line
        {
            public OutageBook B = new OutageBook(); public DateTime T; public string Key = "home", Link = Kinds.WiFi; public bool Net = true, Router = true, RouterPings = true, Other, OtherSilent, Vpn, Busy, Up = true; public int SOk, SLost; public double Down = 5; public int Saves; public List<OutageRow> Ended = new List<OutageRow>();
            public Line(DateTime t) { T = t; Hook(); }
            public void Hook() { B.ToLocal = u => u.AddHours(1); B.Changed = () => Saves++; B.Ended = r => Ended.Add(r); }
            public Line Run(int seconds) { return Run(seconds, null); }
            public Line Run(int seconds, Func<int, bool> net)
            {
                for (int k = 0; k < seconds; k++)
                {
                    T = T.AddSeconds(1); bool n = net == null ? Net : net(k);
                    B.Step(new OutageInput { Utc = T, LinkUp = Up, Link = Link, Key = Key, VpnOn = Vpn, VpnBusy = Busy, ServerOk = n ? 0 : SOk, ServerLost = n ? 0 : SLost, MainOk = n ? 1 : 0, MainLost = n ? 0 : 1, OtherOk = Other, OtherSilent = OtherSilent, RouterOk = RouterPings && Router ? 1 : 0, RouterLost = RouterPings && Router ? 0 : 1, DownKBps = Down });
                }
                return this;
            }
            public Line Sleep(double seconds) { T = T.AddSeconds(seconds); return this; }
            public OutageSummary Sum(int days = 7) { return B.Summary(days, T); }
            public List<OutageRow> Outages { get { return B.Rows().Where(r => !r.Spell).ToList(); } }
            public List<OutageRow> Spells { get { return B.Rows().Where(r => r.Spell).ToList(); } }
        }
        static readonly DateTime U0 = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

        static void OutageLogic()
        {
            // ---- the basic outage, home or line
            var l = new Line(U0).Run(100); l.Net = false; l.Run(60); bool openThen = l.B.Current != null && l.Outages.Single().Open; l.Net = true; l.Run(100);
            var o = l.Outages.Single();
            Ok(openThen && !o.Open && o.Start == U0.AddSeconds(100) && o.End == U0.AddSeconds(160) && Near(o.Seconds, 60, 0.1) && o.Where == OutageWhere.Line && !o.AtLeast && l.Ended.Count == 1 && l.Saves >= 2, "1.6 outage: start, end and length to the second; the router answered = past the router");
            var s = l.Sum();
            Ok(s.Outages.Count == 1 && Near(s.DownTotal, 60, 0.1) && Near(s.Down, 60, 0.1) && Near(s.Watched, 259, 1) && Near(s.OnlinePct, 100.0 * 199 / 259, 0.2) && s.LogStartsInside && s.Spells.Count == 0, "1.6 outage: the share online is of the watched time only");
            l = new Line(U0).Run(60); l.Net = l.Router = false; l.Run(40); l.Net = l.Router = true; l.Run(10);
            Ok(l.Outages.Single().Where == OutageWhere.Home, "1.6 outage: the router silent too = at home");
            l = new Line(U0) { RouterPings = false }.Run(60); l.Net = false; l.Run(40); l.Net = true; l.Run(10);
            Ok(l.Outages.Single().Where == OutageWhere.Unknown, "1.6 outage: a router that never answers pings = not known, not 'at home'");
            l = new Line(U0).Run(60); l.Run(80, k => k == 30 || k == 31 || k == 55); l.Run(10);
            Ok(l.Outages.Count == 1 && Near(l.Outages[0].Seconds, 80, 0.1), "1.6 outage: a stray answer or two in the middle doesn't split it");

            // ---- bad spells
            l = new Line(U0).Run(100); l.Run(9, k => false); l.Run(200);
            Ok(l.Outages.Count == 0 && l.Spells.Count == 1 && l.Spells[0].Lost == 9 && l.Spells[0].Start == U0.AddSeconds(100), "1.6 spell: 9 silent seconds are a bad spell, not an outage");
            l = new Line(U0).Run(100); l.Run(120, k => k % 4 != 0); l.Run(200);
            Ok(l.Outages.Count == 0 && l.Spells.Count == 1 && Near(l.Spells[0].LossPct, 25, 2) && Near(l.Spells[0].Seconds, 117, 3) && l.Spells[0].Where == OutageWhere.Line, "1.6 spell: a quarter of the pings lost for 2 minutes = one spell with its loss");
            Ok(new Line(U0).Run(600, k => k % 30 != 0).Spells.Count == 0, "1.6 spell: 3% loss is not a bad spell");
            l = new Line(U0).Run(100); l.Run(30, k => k % 3 != 0); l.Run(30, k => false); l.Run(100);
            Ok(l.Outages.Count == 1 && l.Spells.Count == 1 && l.Spells[0].End <= l.Outages[0].Start, "1.6 spell: loss that turns into an outage - both, not overlapping");

            // ---- never an outage
            l = new Line(U0).Run(100); l.Run(5, k => false); l.Sleep(8 * 3600); l.Run(25, k => false); l.Run(100); s = l.Sum();
            Ok(l.Outages.Count == 0 && l.Spells.Count == 0 && Near(s.Watched, 199, 2) && Near(s.NotWatched, 8 * 3600, 5) && Near(s.Unclear, 29, 2), "1.6 never: the PC sleeping and waking - not watched, and said so");
            l = new Line(U0).Run(100); l.Run(5, k => false); l.Up = false; l.Run(600); l.Up = true; l.Run(20, k => false); l.Run(100); s = l.Sum();
            Ok(l.Outages.Count == 0 && l.Spells.Count == 0 && Near(s.NoLink, 600, 1), "1.6 never: the adapter unplugged or switched off - its own line");
            l = new Line(U0).Run(100); l.Key = "home|vpn"; l.Vpn = l.Busy = true; l.Run(100, k => k < 50); l.Key = "home"; l.Vpn = l.Busy = false; l.Run(3); l.Run(900, k => false); s = l.Sum();
            Ok(l.Outages.Count == 0 && l.Spells.Count == 0 && s.Unclear > 900, "1.6 never: silence while a VPN connects, and after it dropped (a kill switch) until the internet answers again");
            l.Run(30); l.Run(40, k => false); l.Run(10);
            Ok(l.Outages.Count == 1, "1.6 vpn: once the internet answered again, a real outage counts");
            l = new Line(U0) { Other = true }.Run(100); l.Net = false; l.Run(600); s = l.Sum();
            Ok(l.Outages.Count == 0 && l.Spells.Count == 0 && s.Down == 0 && Near(s.Watched, 699, 1), "1.6 never: one address silent while another answers - no outage, no spell, online");
            l = new Line(U0).Run(100); l.Net = false; l.Down = 3000; l.Run(300);
            Ok(l.Outages.Count == 0 && l.Sum().Unclear > 280, "1.6 never: data still arriving with one address to ask = couldn't tell");
            l = new Line(U0) { OtherSilent = true }.Run(100); l.Net = false; l.Down = 3000; l.Run(300);
            Ok(l.Outages.Count == 1 && l.Outages[0].Targets == 2, "1.6 outage: two addresses silent = an outage, whatever the home network copies");
            l = new Line(U0) { Net = false }.Run(3000);
            Ok(l.Outages.Count == 0 && l.Sum().Watched == 0 && double.IsNaN(l.Sum().OnlinePct), "1.6 never: an address that never answered on this network proves nothing");
            l = new Line(U0).Run(100); l.Key = "hotel"; l.Run(300, k => false);
            Ok(l.Outages.Count == 0, "1.6 never: another network that blocks pings");
            l = new Line(U0).Run(100); for (int k = 0; k < 60; k++) { l.T = l.T.AddSeconds(1); l.B.Step(new OutageInput { Utc = l.T, Link = l.Link, Key = l.Key }); }
            Ok(l.Outages.Count == 0 && l.Sum().Unclear > 50, "1.6 never: no pings at all (their thread stopped) = couldn't tell, not online");
            l = new Line(U0).Run(100); l.B.Step(new OutageInput { Utc = l.T, On = false, Key = l.Key }); l.Run(5, k => false); l.Run(100, k => false);
            Ok(l.Outages.Count == 0, "1.6 never: just switched on again");

            // ---- watching stops in the middle
            l = new Line(U0).Run(100); l.Run(60, k => false); l.Sleep(600); l.Run(60, k => false); l.Run(20); o = l.Outages.Single();
            Ok(Near(o.Seconds, 60 + 60 - 30, 2) && Near(o.HiddenSeconds, 630, 3) && o.EndSeen && o.AtLeast && OutageReport.Note(o).Contains("in the middle not watched"), "1.6 outage: asleep in the middle - one outage, only the watched part counted");
            l = new Line(U0).Run(100); l.Run(60, k => false); l.Sleep(600); l.Run(60); o = l.Outages.Single();
            Ok(!o.Open && !o.EndSeen && Near(o.Seconds, 60, 0.1) && OutageReport.Length(o) == "at least 1 min", "1.6 outage: it ended while nobody watched = 'at least'");
            l = new Line(U0).Run(100); l.Run(60, k => false); l.Sleep(3 * 3600); l.Run(100); l.Run(60, k => false); l.Run(10);
            Ok(l.Outages.Count == 2, "1.6 outage: hours apart are two outages");
            l = new Line(U0).Run(100); l.Run(30, k => false); l.T = U0.AddDays(-2); l.Run(100); l.Run(30, k => false); l.Run(10);
            Ok(l.Outages.Count == 2 && l.Outages.All(r => !r.Open && r.End >= r.Start), "1.6 clock: set back in the middle - nothing negative, nothing left open");

            // ---- midnight, the range, the time of day (local = UTC + 1 here)
            l = new Line(new DateTime(2026, 12, 1, 22, 50, 0, DateTimeKind.Utc)).Run(300); l.Run(600, k => false); l.Run(60); s = l.Sum();
            Ok(s.Days[5].Outages == 1 && s.Days[6].Outages == 0 && Near(s.Days[5].Down, 300, 2) && Near(s.Days[6].Down, 300, 2), "1.6 days: over midnight - one outage, its time on both days");
            s = l.B.Summary(7, l.T.AddDays(6));
            Ok(s.Days[0].Date == new DateTime(2026, 12, 2) && s.Outages.Count == 1 && Near(s.DownTotal, 300, 3) && Near(s.Down, 300, 3), "1.6 days: only the part inside the range counts");
            Ok(l.B.Summary(7, l.T.AddDays(8)).Outages.Count == 0 && l.B.Summary(30, l.T.AddDays(8)).Outages.Count == 1, "1.6 days: 7 / 30 day ranges");
            Func<int[], double[], string> cluster = (starts, watched) => { var x = new OutageSummary(); for (int h = 0; h < 24; h++) { x.HourStarts[h] = starts.Count(k => k == h); x.HourWatched[h] = watched[h]; } return x.Cluster(); };
            var allDay = Enumerable.Repeat(3600.0, 24).ToArray(); var evening = Enumerable.Range(0, 24).Select(h => h >= 19 && h < 22 ? 3600.0 : 0).ToArray();
            Ok(cluster(new[] { 20, 20, 21, 19, 8 }, allDay) == "4 of 5 started between 19:00 and 22:00." && cluster(new[] { 1, 6, 11, 15, 20 }, allDay).Contains("spread") && cluster(new[] { 20, 20 }, allDay).StartsWith("Too few")
                && cluster(new[] { 20, 20, 21, 19 }, evening).Contains("may not mean anything") && cluster(new[] { 23, 0, 1, 0 }, allDay).Contains("23:00 and 02:00"), "1.6 time of day: a cluster, spread out, too few, only watched then, over midnight");
        }

        static void OutageFile()
        {
            var f = Path.Combine(Dir, "outages.csv"); madeFiles.Add(f); madeFiles.Add(f + ".tmp"); madeFiles.Add(f + ".old");
            Ok(Paths.OutagesFile == f, "1.6 outages.csv: in the test folder");
            // the app stops in the middle of an outage (a crash: the last save is what's left) and starts again
            var l = new Line(U0).Run(100); l.Run(70, k => false); l.B.Save(f);
            var again = new Line(l.T.AddSeconds(50)); again.B.Load(f); again.Hook(); again.Run(60, k => false); again.Run(20);
            var o = again.Outages.Single();
            Ok(o.Start == U0.AddSeconds(100) && Near(o.Seconds, 70 + 60 - 31, 2) && o.HiddenSeconds > 70 && o.EndSeen && !o.Open && o.Where == OutageWhere.Line && again.Ended.Count == 1, "1.6 restart: in the middle of an outage - it goes on as the same one");
            again = new Line(l.T.AddSeconds(50)); again.B.Load(f); again.Hook(); again.Run(20); o = again.Outages.Single();
            Ok(!o.EndSeen && !o.Open && Near(o.Seconds, 70, 1) && Near(again.Sum().Down, 70, 1), "1.6 restart: back online afterwards - the end wasn't seen, only the watched part counts");
            again = new Line(l.T.AddHours(5)); again.B.Load(f); again.Hook(); again.Run(100, k => false);
            Ok(again.Outages.Count == 1 && !again.Outages[0].Open, "1.6 restart: hours later, silent, no answer yet - no new outage is made up");
            again = new Line(l.T.AddSeconds(50)) { Link = Kinds.Ethernet }; again.B.Load(f); again.Hook(); again.Run(100, k => false);
            Ok(again.Outages.Count == 1 && !again.Outages[0].Open, "1.6 restart: on another adapter it isn't the same outage");
            // round trip
            again = new Line(U0); again.B.Load(f); var f2 = Path.Combine(Dir, "outages2.csv"); madeFiles.Add(f2); again.B.Save(f2);
            Ok(File.ReadAllText(f) == File.ReadAllText(f2) && !File.Exists(f + ".tmp") && !Regex.IsMatch(File.ReadAllText(f), @"\d+\.\d+\.\d+\.\d+|home\b"), "1.6 outages.csv: round trip, no leftovers, no address and no network key in it");
            // broken lines
            File.WriteAllLines(f, new[] { "garbage", "", "began,yesterday", "day,2026-12-01,x,0,1,2", "outage,2026-12-01T10:00:00,2026-12-01T09:00:00,5,0,line,wifi,1,1,1,0,5,0,0,0,0,0,0", "outage,2026-12-01T10:00:00,2026-12-01T10:01:00,NaN,0,line,wifi,1,1,1,0,5,0,0,0,0,0,0",
                "outage,2026-12-01T10:00:00,2026-12-01T10:01:00,99999,0,=cmd,\"x,1,1,1,0,5,0,0,0,0,0,0", "outage,2026-12-01T11:00:00,2026-12-01T11:01:00,60,0,moon,carrier pigeon,9,1,1,0,5,0,0,0,0,0,0" });
            var b = new OutageBook(); b.Load(f); var rs = b.Rows();
            Ok(rs.Count == 2 && rs[0].Seconds <= 62 && rs.All(r => r.Where == OutageWhere.Unknown && r.Link == Kinds.Other && r.Targets <= 2) && !b.Began.HasValue, "1.6 outages.csv: broken lines are skipped, strange values cleaned");
            // a file that can't be read is never overwritten without a copy
            File.WriteAllText(f, "precious"); var lk = new OutageBook(); using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) lk.Load(f);
            Ok(lk.Save(f) && File.ReadAllText(f + ".old") == "precious", "1.6 outages.csv: locked at start - the old file is kept beside the new one");
            // bounded
            var many = new OutageBook { ToLocal = u => u }; var day0 = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            many.Seed(day0, Enumerable.Range(0, 400).Select(k => new OutageDay { Date = day0.AddDays(k) }), Enumerable.Range(0, 9000).Select(k => new OutageRow { Start = day0.AddDays(300).AddMinutes(k * 10), End = day0.AddDays(300).AddMinutes(k * 10 + 1), Spell = k % 3 == 0 }).Concat(new[] { new OutageRow { Start = day0, End = day0.AddMinutes(5) } }));
            many.Save(f); var kept = many.Rows();
            Ok(kept.Count(r => !r.Spell) == OutageBook.KeepOutages && kept.Count(r => r.Spell) == OutageBook.KeepSpells && kept[kept.Count - 1].Start == day0.AddDays(300).AddMinutes(8999 * 10) && File.ReadAllLines(f).Count(x => x.StartsWith("day,")) == OutageBook.KeepDays && new FileInfo(f).Length < 1000000, "1.6 outages.csv: bounded (days, outages, spells), the newest kept");
            // clear and undo
            l = new Line(U0).Run(100); l.Run(60, k => false); l.Run(10); l.B.Clear(l.T); bool gone = l.B.Rows().Count == 0 && l.B.CanUndo; l.Run(50); l.B.Undo();
            Ok(gone && l.Outages.Count == 1 && !l.B.CanUndo && Near(l.Sum().Watched, 169 + 50, 3) && l.B.Began == U0.AddSeconds(1), "1.6 clear: undo brings it back and adds what came since");
            Ok(NewSettingsFrom("{}").KeepOutages && NewSettingsFrom("{\"KeepGameHistory\":false}").KeepOutages && !NewSettingsFrom("{\"KeepOutages\":false}").KeepOutages, "1.6 settings: on in old settings files, off stays off");
        }
        static NetSettings NewSettingsFrom(string json) { var p = Path.Combine(Dir, "settings.json"); File.WriteAllText(p, json); try { return NetSettings.Load(); } finally { File.Delete(p); } }

        static void OutageReports()
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"); var b = new OutageBook { ToLocal = u => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u, DateTimeKind.Utc), tz) };
            Func<string, DateTime> u0 = x => DateTime.SpecifyKind(DateTime.Parse(x, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var d1 = new OutageDay { Date = new DateTime(2026, 10, 24) }; d1.Up[20] = 3000; d1.Down[20] = 600; var d2 = new OutageDay { Date = new DateTime(2026, 10, 26), NoLink = 120, Unclear = 30 }; d2.Up[20] = 3590; d2.Down[20] = 10;
            b.Seed(u0("2026-10-20 08:00"), new[] { d1, d2 }, new[] {
                new OutageRow { Start = u0("2026-10-24 18:10:05"), End = u0("2026-10-24 18:20:05"), Seconds = 600, Where = OutageWhere.Line, Link = Kinds.Ethernet, Targets = 2 },
                new OutageRow { Start = u0("2026-10-26 19:10:00"), End = u0("2026-10-26 19:10:10"), Seconds = 10, Where = OutageWhere.Home, Link = Kinds.WiFi, EndSeen = false },
                new OutageRow { Start = u0("2026-10-26 19:30:00"), End = u0("2026-10-26 19:32:00"), Seconds = 120, Spell = true, Sent = 120, Lost = 30, Where = OutageWhere.Line } });
            var s = b.Summary(7, u0("2026-10-26 20:00")); var t = OutageReport.Text(s);
            Ok(t.Contains("2026-10-24 20:10:05 UTC+02:00  to  2026-10-24 20:20:05 UTC+02:00  10 min  past the router, 2 addresses silent, PC on a cable") && t.Contains("2026-10-26 20:10:00 UTC+01:00") && t.Contains("at least 10 s  at home") && t.Contains("the end was not seen"), "1.6 report: local times with their own offset on both sides of the clock change");
            Ok(t.Contains("Outages: 2, 10 min 10 s in total, the longest 10 min") && t.Contains("Bad spells (heavy packet loss, no full outage): 1, 2 min") && t.Contains("Watched: 2 h of ") && t.Contains("25% of pings lost") && t.Contains("Not watched") && t.Contains(OutageReport.Method), "1.6 report: the sums, the watched time and how it was measured");
            Ok(s.FromUtc == u0("2026-10-20 08:00") && s.LogStartsInside && b.Summary(3, u0("2026-10-26 20:00")).FromUtc == u0("2026-10-23 22:00") && b.Summary(2, u0("2026-10-26 20:00")).FromUtc == u0("2026-10-24 22:00") && Near(b.Summary(2, u0("2026-10-26 20:00")).Span, 46 * 3600, 1), "1.6 report: the period starts at local midnight (a 25-hour day included)");
            var csv = OutageReport.Csv(s); var lines = csv.TrimEnd('\n').Split('\n'); var cells = lines.Select(x => Regex.Matches(x, "(?:^|,)(\"(?:[^\"]|\"\")*\"|[^,]*)").Count).ToList();
            Ok(lines[0] == OutageReport.CsvHeader && cells.All(n => n == 11) && lines[1] == "outage,2026-10-24 20:10:05,2026-10-24 20:20:05,UTC+02:00,600,past the router,2,,ethernet,," && lines.Count(x => x.StartsWith("day,")) == 7 && lines.Any(x => x.StartsWith("day,2026-10-24,,,600,,,,,3600")) && lines.Any(x => x.StartsWith("bad spell,")) && lines.Last().StartsWith("method,"), "1.6 csv: one table, every line with the same columns");
            Ok(OutageReport.Pct(99.99999) == "99.99%" && OutageReport.Pct(100) == "100%" && OutageReport.Pct(double.NaN) == "-" && OutageReport.Length(59.6) == "1 min" && OutageReport.Length(3725) == "1 h 2 min" && OutageReport.Length(0) == "0 s", "1.6 report: never rounded up to 100%, lengths in words");
            var none = OutageReport.Text(new OutageBook().Summary(30, U0));
            Ok(none.Contains("nothing was watched") && none.Contains("None in the watched time") && !none.Contains("NaN"), "1.6 report: nothing watched is said, not 100% online");
        }

        // ---------------- the whole engine: scripted pings, a fake clock
        static void OutageEngine()
        {
            var t = new DateTime(2026, 12, 3, 20, 0, 0, DateTimeKind.Local); FakeNet net; FakeProcesses procs; bool line = true, router = true, v6 = true; var fp = new FakePinger();
            fp.Script["192.168.1.1"] = k => router ? 2 : double.NaN; fp.Script["1.1.1.1"] = k => line ? 15 : double.NaN; fp.Script[PublicPick.V6] = k => v6 ? 17 : double.NaN;
            var e = NewEngine(out net, out procs, () => t, fp); e.Games.Extra = () => new string[0]; var toasts = 0; e.Alerts.Toast = (a, b) => { if (a != "Losing packets") toasts++; }; int saves = 0; e.Outages.Changed = () => saves++;
            net.List[0].DownKBps = 5;
            Action<int> run = n => { for (int i = 0; i < n; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); } };
            run(60); line = false; run(90); var st = e.StatusNumbers(); line = true; run(30);
            var o = e.Outages.Rows().Single(r => !r.Spell);
            Ok(Near(o.Seconds, 90, 2) && o.Where == OutageWhere.Line && o.Targets == 1 && saves >= 2 && toasts == 0 && !fp.Log.Any(x => x.StartsWith(PublicPick.V6)), "1.6 engine: an outage from the pings it sends anyway, no toast, no other address on an IPv4 network");
            Ok(e.Alerts.List().Count(x => x.Kind == EventKinds.Offline && x.Text.StartsWith("The internet was out for ") && x.Text.EndsWith("your router still answered.")) == 1, "1.6 engine: one quiet line on the Timeline");
            var names = new[] { "outages7d", "outageSeconds7d", "watchedSeconds7d", "vpnSilences7d", "outageNowSeconds" };
            Ok(names.All(n => st[n] is int || st[n] is long) && Convert.ToInt64(st["outageNowSeconds"]) > 80 && Convert.ToInt64(e.StatusNumbers()["outageNowSeconds"]) == 0 && Convert.ToInt32(st["outages7d"]) == 1, "1.6 status: the new fields are numbers");
            router = line = false; run(40); router = line = true; run(20);
            Ok(e.Outages.Rows().Count(r => !r.Spell) == 2 && e.Outages.Rows().Last().Where == OutageWhere.Home, "1.6 engine: the router silent too = at home");
            // the cable out: the adapter goes down a few seconds after the pings stop
            line = router = false; run(4); net.List[0].Info.Up = false; run(120); net.List[0].Info.Up = true; run(8); line = router = true; run(30);
            Ok(e.Outages.Rows().Count(r => !r.Spell) == 2 && Near(e.Outages.Summary(7, t.ToUniversalTime()).NoLink, 120, 3), "1.6 engine: the adapter switched off or unplugged is no outage");
            // Hallow VPN connects, is silent, drops with its kill switch on
            var vpn = new VpnState { Running = true, Connecting = true }; e.VpnSource = () => vpn; line = false; run(120); vpn = new VpnState { Running = true, Connected = true }; run(60); vpn = new VpnState { Running = true }; run(120); line = true; run(30);
            Ok(e.Outages.Rows().Count(r => !r.Spell) == 2, "1.6 engine: a VPN connecting, silent and dropping is no outage");
            // a second address: only asked while the first is silent, and its answer means online
            net.NoV6Route = false; net.List[0].Info.Addresses.Add(A("2001:db8:5:1::42")); net.List[0].Info.Gateways.Add(A("fe80::1")); fp.Log.Clear(); run(100); int calm = fp.Log.Count(x => x.StartsWith(PublicPick.V6));
            line = false; run(120); int asked = fp.Log.Count(x => x.StartsWith(PublicPick.V6)) - calm;
            Ok(calm == 1 && asked >= 8 && asked <= 61 && e.Outages.Rows().Count == 2, "1.6 engine: 1.1.1.1 silent but its IPv6 twin answers = no outage, no spell (asked " + asked + " times in 2 minutes)");
            line = true; run(60); line = v6 = false; run(60); line = v6 = true; run(20); o = e.Outages.Rows().Last();
            Ok(e.Outages.Rows().Count == 3 && o.Targets == 2 && Near(o.Seconds, 60, 7), "1.6 engine: both silent = an outage, and it says two addresses");
            Ok(fp.Log.Select(x => x.Split(' ')[0]).Distinct().All(x => x == "192.168.1.1" || x == "1.1.1.1" || x == PublicPick.V6), "1.6 engine: no address the app didn't know before");
            // an address you typed that isn't on the internet; the log switched off
            e.S.PublicTarget = "192.168.1.77"; run(100); Ok(e.Outages.Rows().Count == 3, "1.6 engine: a typed address at home can't have an internet outage");
            e.S.PublicTarget = "1.1.1.1"; e.S.KeepOutages = false; run(60); line = v6 = false; run(60); Ok(e.Outages.Rows().Count == 3, "1.6 engine: switched off = nothing recorded");
            var full = OutageReport.Text(e.Outages.Summary(30, t.ToUniversalTime())) + OutageReport.Csv(e.Outages.Summary(30, t.ToUniversalTime()));
            Ok(!Regex.IsMatch(full, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}") && !full.Contains("::") && !full.Contains("Made-up") && !full.Contains("VALORANT") && !full.Contains("{F0000000"), "1.6 report: no address, network name, adapter id or game in it");
            e.Dispose();
        }

        // ================================================================ silence behind a connected VPN
        static void VpnSilenceLogic()
        {
            Func<Line> on = () => { var x = new Line(U0) { Vpn = true, Key = "home|vpn A" }; return x.Run(100); };
            var l = on(); l.Run(60, k => false); bool going = l.B.Current != null && l.B.Current.Behind; l.Run(20); var s = l.Sum(); var o = s.Behind.Single();
            Ok(going && Near(o.Seconds, 60, 0.1) && o.Where == OutageWhere.Vpn && !o.AtLeast && s.Outages.Count == 0 && s.DownTotal == 0 && s.LineCount == 0 && s.Longest == null && s.Down == 0 && s.OnlinePct == 100 && Near(s.Vpn, 60, 0.1) && s.HourStarts.Sum() == 0 && s.NotWatched < 2, "1.6 vpn: silent behind a steady VPN = its own row, in no total and not in the online share");
            l = on(); l.Router = false; l.Run(60, k => false); l.Router = true; l.Run(20); s = l.Sum();
            Ok(s.Behind.Count == 0 && s.HomeCount == 1 && Near(s.Down, 60, 0.1) && s.Vpn == 0 && OutageReport.Note(s.Outages[0]) == "a VPN was connected", "1.6 vpn: the router silent too = at home, counted as always");
            l = on(); l.Router = false; l.Run(20, k => false); l.Router = true; l.Run(40, k => false); l.Run(20); s = l.Sum();
            Ok(s.Behind.Count == 1 && s.Down == 0 && Near(s.Vpn, 60, 0.1), "1.6 vpn: first the router too, then only the VPN - the time moves with the place");
            l = on(); l.SOk = 1; l.Run(60, k => false); l.Run(20); s = l.Sum();
            Ok(s.Behind.Single().Where == OutageWhere.VpnTrouble && s.Outages.Count == 0 && s.Down == 0 && OutageReport.Note(s.Behind[0]).StartsWith("the VPN's server still answered"), "1.6 vpn: its server still answers = VPN trouble, the line worked");
            l = on(); l.SLost = 1; l.Run(30, k => false); l.SLost = 0; l.SOk = 1; l.Run(40, k => false); l.Run(20);
            Ok(l.Sum().Behind.Single().Where == OutageWhere.Vpn, "1.6 vpn: the server silent for a part = can't tell, the line isn't cleared");
            // the VPN drops during the silence, reconnects, drops again - one row; without the VPN and without an answer: nothing
            l = on(); l.Run(50, k => false); l.Vpn = false; l.Key = "home"; l.Run(120, k => false); l.Vpn = l.Busy = true; l.Key = "home|ing"; l.Run(30, k => false); l.Busy = false; l.Key = "home|vpn A"; l.Run(90, k => false); l.Run(60); o = l.B.Rows().Single();
            Ok(o.Behind && !o.EndSeen && Near(o.Seconds, 50, 0.1) && OutageReport.Length(o) == "at least 50 s" && l.Ended.Count == 1, "1.6 vpn: dropping and reconnecting during the silence - one row, 'at least'");
            // after the drop the internet answers without it, then the line really dies
            l = on(); l.Run(50, k => false); l.Vpn = false; l.Key = "home"; l.Run(40); l.Run(30, k => false); l.Run(20); s = l.Sum();
            Ok(s.Behind.Count == 1 && s.LineCount == 1 && Near(s.DownTotal, 30, 0.1), "1.6 vpn: without the VPN the usual rules go on");
            // a disconnect or a server switch: a few silent seconds before the app hears about it
            foreach (var late in new[] { 4, 12 })
            {
                l = on(); l.Run(late, k => false); l.Vpn = false; l.Key = "home"; l.Run(8, k => false); l.Run(60); s = l.Sum();
                Ok(l.B.Rows().Count == 0 && s.Vpn == 0 && s.Down == 0 && Near(s.Watched, 99 + 60, 1) && s.NotWatched < 2, "1.6 vpn: a deliberate disconnect heard of " + late + " s late is no row");
                l = on(); l.Run(late, k => false); l.Key = "home|vpn B"; l.Run(15, k => false); l.Run(60);
                Ok(l.B.Rows().Count == 0, "1.6 vpn: a server switch heard of " + late + " s late is no row");
            }
            l = on(); l.Vpn = false; l.Key = "home"; l.Router = false; l.Run(900, k => false);
            Ok(l.B.Rows().Count == 0, "1.6 vpn: the kill switch after a drop (router blocked too) is no row");
            l = new Line(U0) { Vpn = true }.Run(600, k => false);
            Ok(l.B.Rows().Count == 0, "1.6 vpn: a VPN nothing ever answered through is no row");
            // asleep: awake again the VPN has to prove itself first
            l = on(); l.Run(5, k => false); l.Sleep(3600); l.Run(300, k => false); l.Run(60);
            Ok(l.B.Rows().Count == 0, "1.6 vpn: asleep and awake with a dead tunnel is no row");
            l = on(); l.Run(40, k => false); l.Sleep(600); l.Run(100, k => false); l.Run(60); o = l.B.Rows().Single();
            Ok(o.Behind && !o.EndSeen && Near(o.Seconds, 40, 0.1), "1.6 vpn: asleep during the silence - the row ends there, 'at least'");
            l.Run(30, k => false); l.Run(10); Ok(l.Sum().Behind.Count == 2, "1.6 vpn: after an answer through it, silence counts again");
            // the file, the report, the table
            var f = Path.Combine(Dir, "outages.csv"); l = on(); l.SLost = 1; l.Run(60, k => false); l.B.Save(f); var b = new Line(l.T.AddSeconds(20)) { Vpn = true, Key = "home|vpn A" }; b.B.Load(f); b.Hook(); b.Run(100, k => false); o = b.B.Rows().Single();
            Ok(o.Vpn && o.Where == OutageWhere.Vpn && !o.Open && !o.EndSeen && o.ServerLost == 60 && Near(b.Sum().Vpn, 60, 1), "1.6 vpn: the app restarted during it - the row is kept, ended, nothing added");
            var t = OutageReport.Text(b.Sum()); var csv = OutageReport.Csv(b.Sum());
            Ok(t.Contains("Outages: 0,") && t.Contains("SILENT BEHIND A VPN (NOT COUNTED ABOVE)") && t.Contains(OutageReport.BehindWhy) && t.Contains("Behind the VPN (your line or the VPN server - can't tell which (the server was silent too)") && t.Contains("OUTAGES\n  None"), "1.6 vpn: the report lists it apart and says why");
            Ok(csv.Contains("\nsilent behind vpn,") && csv.Contains(",60,behind the vpn,") && !csv.Contains("\noutage,"), "1.6 vpn: its own type and place in the CSV");
            Ok(!OutageReport.Text(new Line(U0).Run(50).Sum()).Contains("SILENT BEHIND"), "1.6 vpn: no VPN section when there is nothing to list");
        }

        static void VpnServerRoute()
        {
            var ph = new AdapterInfo { Index = 7, Up = true, Kind = Kinds.Ethernet, Gateways = { A("192.168.1.1") } }; var srv = A("203.0.113.9");
            Func<string, string, int, HostRoute> r = (d, via, idx) => new HostRoute { Dest = A(d), NextHop = A(via), Index = idx };
            var good = r("203.0.113.9", "192.168.1.1", 7); var other = r("198.51.100.4", "192.168.1.1", 7);
            Ok(srv.Equals(VpnServer.Find(srv, new[] { other, good }, ph)), "1.6 vpn server: named by Windows and routed around the tunnel");
            Ok(VpnServer.Find(null, new[] { good }, ph) == null && VpnServer.Find(srv, new[] { other }, ph) == null && VpnServer.Find(srv, new HostRoute[0], ph) == null && VpnServer.Find(srv, null, ph) == null && VpnServer.Find(srv, new[] { good, r("203.0.113.9", "10.9.0.1", 37) }, ph) == null
                && VpnServer.Find(srv, new[] { r("203.0.113.9", "192.168.1.1", 37) }, ph) == null && VpnServer.Find(srv, new[] { r("203.0.113.9", "192.168.1.254", 7) }, ph) == null && VpnServer.Find(A("10.0.0.5"), new[] { r("10.0.0.5", "192.168.1.1", 7) }, ph) == null
                && VpnServer.Find(srv, new[] { good }, null) == null && VpnServer.Find(srv, new[] { good }, new AdapterInfo { Index = 7, Up = true, Kind = Kinds.Vpn, Gateways = { A("192.168.1.1") } }) == null, "1.6 vpn server: anything less than certain = none (not named, no route, two routes, another adapter or gateway, a home address)");
            var b = new byte[4 + 3 * 56]; b[0] = 3; Action<int, string, string, string, int> row = (k, d, m, h, idx) => { int o = 4 + k * 56; A(d).GetAddressBytes().CopyTo(b, o); A(m).GetAddressBytes().CopyTo(b, o + 4); A(h).GetAddressBytes().CopyTo(b, o + 12); b[o + 16] = (byte)idx; };
            row(0, "0.0.0.0", "0.0.0.0", "192.168.1.1", 7); row(1, "203.0.113.9", "255.255.255.255", "192.168.1.1", 7); row(2, "192.168.1.0", "255.255.255.0", "192.168.1.42", 7);
            var p = VpnServer.ParseRoutes(b); var cut = b.Take(100).ToArray();
            Ok(p.Count == 1 && p[0].Dest.Equals(srv) && p[0].NextHop.ToString() == "192.168.1.1" && p[0].Index == 7 && VpnServer.ParseRoutes(cut).Count == 0 && VpnServer.ParseRoutes(null).Count == 0, "1.6 vpn server: the routing table's bytes, a cut-off table");
            var st = new byte[608]; st[5] = 0x20; st[584] = 1; srv.GetAddressBytes().CopyTo(st, 588); bool ok = srv.Equals(VpnServer.ParsePeer(st)); st[584] = 2; bool v6 = VpnServer.ParsePeer(st) == null; st[584] = 1; st[5] = 0;
            Ok(ok && v6 && VpnServer.ParsePeer(st) == null && VpnServer.ParsePeer(new byte[600]) == null && VpnServer.ParsePeer(null) == null, "1.6 vpn server: Windows' connection status bytes - connected and IPv4 only");
        }

        static void VpnSilenceEngine()
        {
            var t = new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Local); FakeNet net; FakeProcesses procs; bool line = true, tunnel = true, blocked = false; var srv = "203.0.113.9"; var fp = new FakePinger();
            fp.Script["192.168.1.1"] = k => 2; fp.Script["1.1.1.1"] = k => line && tunnel ? 25 : double.NaN; fp.Script[srv] = k => line && !blocked ? 12 : double.NaN; fp.Script[PublicPick.V6] = k => 9;
            var e = NewEngine(out net, out procs, () => t, fp); e.Games.Extra = () => new string[0];
            Action<int> run = n => { for (int i = 0; i < n; i++) { t = t.AddSeconds(1); net.Advance(1); e.Tick(); e.Pings.ProbeAll(); } };
            Func<List<OutageRow>> rows = () => e.Outages.Rows(); net.List[0].DownKBps = 5; var phys = net.List[0].Info;
            // Tailscale only: up, but the way to the internet stays the Wi-Fi
            net.List.Add(new FakeAdapter { Info = new AdapterInfo { Id = "{F0000000-0000-0000-0000-0000000000AA}", Index = 21, Name = "Tailscale", Kind = Kinds.Vpn, Up = true, HasCounters = true } });
            run(60); line = false; run(40); line = true; run(20);
            Ok(rows().Count == 1 && rows()[0].Where == OutageWhere.Line && !rows()[0].Vpn, "1.6 engine: Tailscale beside the normal way out changes nothing - a line outage");
            // the VPN connects: its adapter takes over, Windows keeps a host route to its server
            var vpn = new VpnState { Running = true, Connected = true, Server = "one" }; e.VpnSource = () => vpn;
            net.List.Add(new FakeAdapter { Info = new AdapterInfo { Id = "{F0000000-0000-0000-0000-0000000000BB}", Index = 37, Name = "Hallow VPN", Kind = Kinds.Vpn, HallowVpn = true, Up = true, HasCounters = true, Addresses = { A("10.6.0.2") } } });
            net.PublicId = "{F0000000-0000-0000-0000-0000000000BB}"; net.Peer = A(srv); net.Routes.Add(new HostRoute { Dest = A(srv), NextHop = phys.Gateway4, Index = phys.Index });
            fp.Log.Clear(); run(90); int calm = fp.Log.Count(x => x.StartsWith(srv));
            line = false; run(60); var st = e.StatusNumbers(); line = true; run(20); var o = rows().Last();
            Ok(calm == 1 && rows().Count == 2 && o.Where == OutageWhere.Vpn && o.ServerLost > 5 && o.ServerOk == 0 && Near(o.Seconds, 60, 2), "1.6 engine: the line dies under a VPN - 'behind the VPN', its server silent too");
            Ok(Convert.ToInt32(st["vpnSilences7d"]) == 1 && Convert.ToInt32(st["outages7d"]) == 1 && Convert.ToInt64(st["outageNowSeconds"]) == 0 && Near(Convert.ToInt64(st["outageSeconds7d"]), 40, 2), "1.6 status: the old numbers stay confirmed outages, one new count for the VPN");
            tunnel = false; run(60); tunnel = true; run(20); o = rows().Last();
            Ok(rows().Count == 3 && o.Where == OutageWhere.VpnTrouble && o.ServerOk > 5 && e.Alerts.List().Any(x => x.Text.StartsWith("The VPN had trouble for") ), "1.6 engine: the tunnel dies, the line is fine - VPN trouble");
            // the kill switch blocks the server: it never answered, so its silence says nothing
            blocked = true; vpn = new VpnState { Running = true, Connected = true, Server = "two" }; run(90); line = false; run(40); line = true; run(20); o = rows().Last();
            Ok(rows().Count == 4 && o.Where == OutageWhere.Vpn && o.ServerOk + o.ServerLost == 0 && !OutageReport.Note(o).Contains("silent too"), "1.6 engine: the server never known to answer - can't tell, and it doesn't claim more");
            // no certain route: nothing extra is pinged
            net.Routes.Clear(); blocked = false; run(60); fp.Log.Clear(); line = false; run(40); line = true; run(20);
            Ok(rows().Count == 5 && !fp.Log.Any(x => x.StartsWith(srv)), "1.6 engine: no host route = the server isn't pinged");
            Ok(!fp.Log.Any(x => x.Contains(" from ")) && !fp.Log.Any(x => x.StartsWith(PublicPick.V6)), "1.6 engine: behind a VPN nothing is sent around the tunnel (no source-bound ping, no other address)");
            // a deliberate disconnect: the adapter goes, the kill switch blocks everything, status.json says so 4 s later
            line = false; run(4); vpn = new VpnState { Running = true }; net.PublicId = phys.Id; net.List[net.List.Count - 1].Info.Up = false; run(300);
            Ok(rows().Count == 5, "1.6 engine: a deliberate disconnect with the kill switch on is no row");
            line = true; run(40); line = false; run(30); line = true; run(10);
            Ok(rows().Count == 6 && rows().Last().Where == OutageWhere.Line, "1.6 engine: without the VPN again a line outage is a line outage");
            e.Dispose();
        }

        static void Pages16()
        {
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current); var lk = light ? "light" : "dark";
                var c = Snaps.Seeded(); var mw = new MainWindow(c);
                Func<double, List<string>> draw = width =>
                {
                    var content = (UIElement)mw.Content; mw.Content = null; var host = new System.Windows.Controls.Border { Width = width, Child = content };
                    host.Measure(new Size(width, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
                    var tx = Texts(host); mw.Content = host.Child; host.Child = null; return tx;
                };
                mw.Go("outages"); var g = draw(900); var s = c.OutageSummary(30);
                Ok(mw.Page == "history" && g.Contains("DAY BY DAY") && g.Contains("WHAT WAS WATCHED") && g.Contains(s.Outages.Count.ToString()) && g.Contains(OutageReport.Pct(s.OnlinePct)) && g.Contains("Past the router") && g.Contains("SILENT BEHIND THE VPN - NOT COUNTED ABOVE") && g.Contains("VPN trouble") && g.Contains(OutageReport.BehindWhy) && !g.Any(x => x.StartsWith("Couldn't draw")), "1.6: the outage page (" + lk + ")");
                bool all = true; foreach (var n in new[] { 7, 90 }) { mw.OutageDays = n; mw.Refresh(); if (draw(1100).Any(x => x.StartsWith("Couldn't draw"))) all = false; }
                c.E.Outages.Seed(Snaps.When.ToUniversalTime(), new OutageDay[0], new OutageRow[0]); mw.Refresh(); g = draw(1100);
                Ok(all && g.Contains("nothing watched yet") && !g.Contains("100%"), "1.6: 7 / 90 days and an empty log (" + lk + ")");
                Ok(!c.CopyReport("x") && c.SaveOutageReport(null, "x", true) == null && Controller.MorePages.Contains("outages"), "1.6: tests and pictures never touch the clipboard or a file");
                mw.CloseForReal(); c.E.Dispose();
            }
        }
    }
}
