// Hallow Net 1.2 - ping history per game. While a game runs, every ping to its server (or, when no server can be found or it ignores
// ping, to the public target - the session says which) is added to the game's current session. When the game ends the session is
// summed up: average / p50 / p95 / jitter / loss / spikes, the worst reply and when it came, and the p95 of every minute (for "worst
// times": the worst minutes and the worst hours of the day). Kept in %LOCALAPPDATA%\HallowNet\games.csv - on this PC only, never sent
// anywhere. It holds game names and numbers - never an address. Switch it off in Settings > Privacy.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowNet
{
    public static class SessionTargets { public const string Server = "server", Public = "public"; }

    public class GameSession
    {
        public DateTime Start, End;                 // UTC
        public string Key, Name, Target = SessionTargets.Server;
        public int Sent, Lost, Spikes;
        public double AvgMs = double.NaN, P50 = double.NaN, P95 = double.NaN, Jitter = double.NaN, WorstMs = double.NaN;
        public DateTime WorstAt;                    // UTC
        public List<double> MinuteP95 = new List<double>();   // one per minute from Start (NaN = nothing answered that minute)
        public double LossPct { get { return Sent == 0 ? double.NaN : 100.0 * Lost / Sent; } }
        public TimeSpan Length { get { return End - Start; } }
        public DateTime LocalStart { get { return Start.ToLocalTime(); } }
    }

    public class GameSummary
    {
        public string Key, Name;
        public int Sessions, Sent, Lost;
        public double PlayMinutes, AvgMs = double.NaN, P95 = double.NaN;
        public GameSession Worst;                   // the session with the highest p95
        public DateTime LastPlayed;                 // UTC
        public double LossPct { get { return Sent == 0 ? double.NaN : 100.0 * Lost / Sent; } }
    }

    public class WorstMinute { public DateTime At; public double P95; public GameSession Session; }   // At: UTC

    public class GameHistoryBook
    {
        public readonly List<GameSession> Sessions = new List<GameSession>();
        public const int KeepDays = 180, KeepSessions = 1000, MinPings = 30;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // the session being recorded
        GameSession cur; readonly List<double> all = new List<double>(); readonly List<double> minute = new List<double>();
        long curMinute = -1; int serverPings, publicPings; double prev = double.NaN, jit; int pairs;
        List<GameSession> undo;                     // "Clear" can be undone until Hallow Net closes
        public bool CanUndo { get { return undo != null; } }
        public GameSession Current { get { lock (Sessions) return cur; } }

        // one second of a running game: the pings to its server this second (or to the public target), with their spike flags
        public void Second(DateTime utc, string key, string name, string target, IList<PingSample> pings)
        {
            if (key == null) { End(utc); return; }
            lock (Sessions)
            {
                if (cur != null && (cur.Key != key || (utc - cur.End).TotalMinutes > 10)) EndLocked(cur.Key != key ? utc : cur.End);   // switched game, or the PC slept
                if (cur == null) { cur = new GameSession { Key = key, Name = name ?? GameWatcher.PrettyName(key), Start = utc }; all.Clear(); minute.Clear(); curMinute = HistoryBook.MinuteOf(utc); serverPings = publicPings = 0; prev = double.NaN; jit = 0; pairs = 0; }
                if (name != null) cur.Name = name;
                cur.End = utc;
                var m = HistoryBook.MinuteOf(utc);
                while (curMinute < m) { RollMinute(); curMinute++; }
                if (pings == null) return;
                // the server is the better target: once it answers, the public-target stand-in is dropped and never mixed back in
                if (target == SessionTargets.Public && serverPings > 0) return;
                if (target == SessionTargets.Server && serverPings == 0 && publicPings > 0)
                {
                    cur.Sent = cur.Lost = cur.Spikes = 0; cur.WorstMs = double.NaN; all.Clear(); minute.Clear(); publicPings = 0; prev = double.NaN; jit = 0; pairs = 0;
                    for (int i = 0; i < cur.MinuteP95.Count; i++) cur.MinuteP95[i] = double.NaN;
                }
                foreach (var p in pings)
                {
                    cur.Sent++; if (target == SessionTargets.Public) publicPings++; else serverPings++;
                    if (p.Spike) cur.Spikes++;
                    minute.Add(p.Ms);
                    if (double.IsNaN(p.Ms)) { cur.Lost++; continue; }
                    all.Add(p.Ms);
                    if (!double.IsNaN(prev)) { jit += Math.Abs(p.Ms - prev); pairs++; }
                    prev = p.Ms;
                    if (double.IsNaN(cur.WorstMs) || p.Ms > cur.WorstMs) { cur.WorstMs = p.Ms; cur.WorstAt = utc; }
                }
            }
        }
        void RollMinute()
        {
            var st = PingStats.Compute(minute);
            cur.MinuteP95.Add(st.P95);
            minute.Clear();
        }
        // the game ended (or switched, or Hallow Net closes): sum the session up; too short ones (under 30 pings) are dropped
        public GameSession End(DateTime utc) { lock (Sessions) return EndLocked(utc); }
        GameSession EndLocked(DateTime utc)
        {
            var s = cur; if (s == null) return null;
            if (minute.Count > 0) RollMinute();
            cur = null;
            if (s.Sent < MinPings) return null;
            var ok = all.ToList(); ok.Sort();
            if (ok.Count > 0) { s.AvgMs = ok.Average(); s.P50 = PingStats.Percentile(ok, 50); s.P95 = PingStats.Percentile(ok, 95); s.Jitter = pairs == 0 ? 0 : jit / pairs; }
            s.Target = serverPings >= publicPings ? SessionTargets.Server : SessionTargets.Public;
            if (s.End < s.Start) s.End = s.Start;
            Sessions.Add(s); Prune(utc);
            return s;
        }
        void Prune(DateTime utc)
        {
            Sessions.RemoveAll(x => x.Start < utc.AddDays(-KeepDays));
            if (Sessions.Count > KeepSessions) { var drop = Sessions.OrderBy(x => x.Start).Take(Sessions.Count - KeepSessions).ToList(); foreach (var d in drop) Sessions.Remove(d); }
        }
        public List<GameSession> List() { lock (Sessions) return Sessions.OrderBy(x => x.Start).ToList(); }
        public List<GameSession> Of(string key) { return List().Where(x => x.Key == key).ToList(); }

        // ---- clearing (asks first in the window) and undo
        public int Clear() { lock (Sessions) { var n = Sessions.Count; undo = Sessions.ToList(); Sessions.Clear(); return n; } }
        public bool Undo()
        {
            lock (Sessions)
            {
                if (undo == null) return false;
                foreach (var s in undo) if (!Sessions.Contains(s)) Sessions.Add(s);
                undo = null; return true;
            }
        }

        // ---- per game: averages, the worst session, when it was last played (most recently played first)
        public List<GameSummary> Summaries()
        {
            var r = new List<GameSummary>();
            foreach (var g in List().GroupBy(x => x.Key))
            {
                var l = g.ToList(); var last = l.OrderBy(x => x.Start).Last();
                var replies = l.Sum(x => x.Sent - x.Lost);
                var p95s = l.Where(x => !double.IsNaN(x.P95)).Select(x => x.P95).OrderBy(x => x).ToList();
                r.Add(new GameSummary
                {
                    Key = g.Key, Name = last.Name, Sessions = l.Count, Sent = l.Sum(x => x.Sent), Lost = l.Sum(x => x.Lost),
                    PlayMinutes = l.Sum(x => x.Length.TotalMinutes),
                    AvgMs = replies == 0 ? double.NaN : l.Where(x => !double.IsNaN(x.AvgMs)).Sum(x => x.AvgMs * (x.Sent - x.Lost)) / replies,
                    P95 = p95s.Count == 0 ? double.NaN : PingStats.Percentile(p95s, 50),
                    Worst = l.Where(x => !double.IsNaN(x.P95)).OrderByDescending(x => x.P95).FirstOrDefault(),
                    LastPlayed = last.Start,
                });
            }
            return r.OrderByDescending(x => x.LastPlayed).ToList();
        }
        // the worst minutes (highest p95) across a game's sessions
        public static List<WorstMinute> WorstMinutes(IEnumerable<GameSession> sessions, int count)
        {
            var l = new List<WorstMinute>();
            foreach (var s in sessions)
                for (int i = 0; i < s.MinuteP95.Count; i++) if (!double.IsNaN(s.MinuteP95[i])) l.Add(new WorstMinute { At = s.Start.AddMinutes(i), P95 = s.MinuteP95[i], Session = s });
            return l.OrderByDescending(x => x.P95).ThenByDescending(x => x.At).Take(count).ToList();
        }
        // the average minute p95 for each hour of the day (local time); NaN where fewer than 3 minutes were played in that hour
        public static double[] ByHour(IEnumerable<GameSession> sessions, Func<DateTime, DateTime> toLocal)
        {
            var sum = new double[24]; var n = new int[24];
            foreach (var s in sessions)
                for (int i = 0; i < s.MinuteP95.Count; i++)
                {
                    if (double.IsNaN(s.MinuteP95[i])) continue;
                    int h = toLocal(s.Start.AddMinutes(i)).Hour; sum[h] += s.MinuteP95[i]; n[h]++;
                }
            var r = new double[24]; for (int h = 0; h < 24; h++) r[h] = n[h] < 3 ? double.NaN : sum[h] / n[h];
            return r;
        }
        // "20:00-22:00" - the worst stretch of hours (the worst hour and its neighbours within 15% of it)
        public static string WorstHours(double[] byHour, out double avg)
        {
            avg = double.NaN; int worst = -1;
            for (int h = 0; h < 24; h++) if (!double.IsNaN(byHour[h]) && (worst < 0 || byHour[h] > byHour[worst])) worst = h;
            if (worst < 0) return null;
            int a = worst, b = worst; double lim = byHour[worst] * 0.85;
            while (a > 0 && !double.IsNaN(byHour[a - 1]) && byHour[a - 1] >= lim) a--;
            while (b < 23 && !double.IsNaN(byHour[b + 1]) && byHour[b + 1] >= lim) b++;
            double s = 0; for (int h = a; h <= b; h++) s += byHour[h]; avg = s / (b - a + 1);
            return a.ToString("00", Inv) + ":00-" + ((b + 1) % 24).ToString("00", Inv) + ":00";
        }

        // ---- games.csv (local only): one line per session
        public const string Header = "start,end,game,name,target,sent,lost,avg_ms,p50_ms,p95_ms,jitter_ms,worst_ms,worst_at,spikes,minute_p95";
        public void Save(string path)
        {
            try
            {
                var sb = new StringBuilder(Header + "\n");
                foreach (var s in List())
                    sb.Append(Unix(s.Start)).Append(',').Append(Unix(s.End)).Append(',').Append(Clean(s.Key)).Append(',').Append(Clean(s.Name)).Append(',').Append(s.Target).Append(',')
                      .Append(s.Sent).Append(',').Append(s.Lost).Append(',').Append(F(s.AvgMs)).Append(',').Append(F(s.P50)).Append(',').Append(F(s.P95)).Append(',').Append(F(s.Jitter)).Append(',')
                      .Append(F(s.WorstMs)).Append(',').Append(double.IsNaN(s.WorstMs) ? "" : Unix(s.WorstAt).ToString(Inv)).Append(',').Append(s.Spikes).Append(',')
                      .Append(string.Join(";", s.MinuteP95.Select(F))).Append('\n');
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".tmp"; File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            catch { }
        }
        public void Load(string path, DateTime nowUtc)
        {
            try
            {
                if (!File.Exists(path)) return;
                lock (Sessions)
                {
                    foreach (var line in File.ReadAllLines(path).Skip(1))
                    {
                        var p = line.Split(',');
                        long st, en; int sent, lost, spikes;
                        if (p.Length < 15 || !long.TryParse(p[0], out st) || !long.TryParse(p[1], out en) || string.IsNullOrEmpty(p[2])) continue;
                        int.TryParse(p[5], out sent); int.TryParse(p[6], out lost); int.TryParse(p[13], out spikes);
                        var s = new GameSession { Start = Epoch.AddSeconds(st), End = Epoch.AddSeconds(en), Key = p[2], Name = string.IsNullOrEmpty(p[3]) ? GameWatcher.PrettyName(p[2]) : p[3],
                            Target = p[4] == SessionTargets.Public ? SessionTargets.Public : SessionTargets.Server, Sent = sent, Lost = Math.Min(lost, sent), AvgMs = P(p[7]), P50 = P(p[8]), P95 = P(p[9]),
                            Jitter = P(p[10]), WorstMs = P(p[11]), Spikes = spikes };
                        long wa; if (long.TryParse(p[12], out wa)) s.WorstAt = Epoch.AddSeconds(wa);
                        if (p[14].Length > 0) s.MinuteP95 = p[14].Split(';').Select(P).ToList();
                        if (s.Start > nowUtc.AddMinutes(5) || s.Start < nowUtc.AddDays(-KeepDays)) continue;
                        if (!Sessions.Any(x => x.Start == s.Start && x.Key == s.Key)) Sessions.Add(s);
                    }
                    Prune(nowUtc);
                }
            }
            catch { }
        }
        static long Unix(DateTime utc) { return (long)Math.Floor((utc.ToUniversalTime() - Epoch).TotalSeconds); }
        static string Clean(string s) { return new string((s ?? "").Select(ch => ch == ',' || ch == ';' || ch == '\n' || ch == '\r' || ch == '"' ? ' ' : ch).ToArray()).Trim(); }
        static string F(double v) { return double.IsNaN(v) ? "" : Math.Round(v, 1).ToString(Inv); }
        static double P(string s) { double v; return double.TryParse(s, NumberStyles.Float, Inv, out v) ? v : double.NaN; }

        // "2 h 10 min", "45 min"
        public static string Duration(double minutes)
        {
            var m = (int)Math.Round(minutes);
            if (m < 60) return Math.Max(m, 1) + " min";
            return (m / 60) + " h" + (m % 60 == 0 ? "" : " " + (m % 60) + " min");
        }
    }
}
