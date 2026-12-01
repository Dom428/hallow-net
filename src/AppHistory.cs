// Hallow Net 1.3 - per-app history (OPT-IN, off by default: it stores app names). While the per-app helper runs and you've switched
// "Keep a per-app history" on, the helper's bytes per process are added up per app (exe name - an app's processes are one row) for
// each minute, and the busiest 5 apps of every minute are kept for 24 hours in %LOCALAPPDATA%\HallowNet\apps.csv - on this PC only,
// never sent anywhere and never given to other Hallow apps. App names and byte counts only: no addresses, no paths. "Delete history"
// asks first and can be undone until Hallow Net closes.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowNet
{
    public class AppMinute
    {
        public long Minute;              // minutes since 1970 (UTC)
        public string Key, Name;         // exe name in lower case / the readable name
        public long In, Out;             // bytes received / sent in that minute
        public long Total { get { return In + Out; } }
        public DateTime Local { get { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(Minute).ToLocalTime(); } }
    }

    public class AppTotal
    {
        public string Key, Name; public long In, Out; public int Minutes; public AppMinute Busiest;
        public long Total { get { return In + Out; } }
    }

    public class AppHistoryBook
    {
        public const int KeepMinutes = 24 * 60, TopPerMinute = 5;
        public readonly List<AppMinute> Minutes = new List<AppMinute>();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        long curMinute = -1;
        readonly Dictionary<string, long[]> acc = new Dictionary<string, long[]>();
        readonly Dictionary<string, string> pretty = new Dictionary<string, string>();
        List<AppMinute> undo;            // "Delete history" can be undone until Hallow Net closes
        public bool CanUndo { get { lock (Minutes) return undo != null; } }

        // one helper frame: bytes per process -> bytes per app in the current minute. nameOf: pid -> (exe name, path)
        public void Add(DateTime utc, HelperFrame f, Func<int, Tuple<string, string>> nameOf)
        {
            if (f == null) return;
            var m = HistoryBook.MinuteOf(utc);
            lock (Minutes)
            {
                if (curMinute >= 0 && m != curMinute) RollUp();
                curMinute = m;
                foreach (var p in f.Procs)
                {
                    if (p.In + p.Out <= 0) continue;
                    Tuple<string, string> n = null; try { n = nameOf == null ? null : nameOf(p.Pid); } catch { }
                    string name = n == null || string.IsNullOrEmpty(n.Item1) ? null : n.Item1;
                    string key = name == null ? "?" : name.ToLowerInvariant();
                    if (!pretty.ContainsKey(key)) pretty[key] = name == null ? "Unknown app" : Clean(AppNames.Pretty(name, n.Item2));
                    long[] a; if (!acc.TryGetValue(key, out a)) { a = new long[2]; acc[key] = a; }
                    a[0] += p.In; a[1] += p.Out;
                }
                Prune(m);
            }
        }
        // once a second from the engine: closes the minute when it's over even if no frame comes (the helper stopped)
        public void Tick(DateTime utc)
        {
            var m = HistoryBook.MinuteOf(utc);
            lock (Minutes) { if (curMinute >= 0 && m != curMinute) { RollUp(); curMinute = -1; } Prune(m); }
        }
        public void Flush() { lock (Minutes) { RollUp(); curMinute = -1; } }
        void RollUp()
        {
            if (curMinute < 0 || acc.Count == 0) { acc.Clear(); return; }
            Minutes.RemoveAll(x => x.Minute == curMinute);
            foreach (var kv in acc.Where(x => x.Value[0] + x.Value[1] > 0).OrderByDescending(x => x.Value[0] + x.Value[1]).ThenBy(x => x.Key, StringComparer.Ordinal).Take(TopPerMinute))
                Minutes.Add(new AppMinute { Minute = curMinute, Key = kv.Key, Name = pretty[kv.Key], In = kv.Value[0], Out = kv.Value[1] });
            acc.Clear();
        }
        void Prune(long nowMinute) { Minutes.RemoveAll(x => x.Minute <= nowMinute - KeepMinutes || x.Minute > nowMinute + 5); }
        public List<AppMinute> List() { lock (Minutes) return Minutes.OrderBy(x => x.Minute).ThenByDescending(x => x.Total).ToList(); }

        // ---- "Delete history" (asks first in the window) and undo
        public int Clear() { lock (Minutes) { var n = Minutes.Count; undo = Minutes.ToList(); Minutes.Clear(); acc.Clear(); curMinute = -1; return n; } }
        public bool Undo()
        {
            lock (Minutes)
            {
                if (undo == null) return false;
                foreach (var m in undo) if (!Minutes.Any(x => x.Minute == m.Minute && x.Key == m.Key)) Minutes.Add(m);
                undo = null; return true;
            }
        }

        // ---- per app over the kept 24 hours, busiest first
        public List<AppTotal> Totals()
        {
            return List().GroupBy(x => x.Key).Select(g =>
            {
                var l = g.ToList();
                return new AppTotal { Key = g.Key, Name = l.Last().Name, In = l.Sum(x => x.In), Out = l.Sum(x => x.Out), Minutes = l.Count, Busiest = l.OrderByDescending(x => x.Total).ThenByDescending(x => x.Minute).First() };
            }).OrderByDescending(x => x.Total).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        // one app's average KB/s (down + up) per minute for the last n minutes up to nowMinute; NaN = not among the busiest 5 that minute
        public double[] Series(string key, long nowMinute, int n)
        {
            var r = new double[n]; for (int i = 0; i < n; i++) r[i] = double.NaN;
            foreach (var m in List().Where(x => x.Key == key)) { int i = n - 1 - (int)(nowMinute - m.Minute); if (i >= 0 && i < n) r[i] = m.Total / 60.0 / 1024; }
            return r;
        }
        // how many minutes have any app recorded
        public int MinuteCount { get { lock (Minutes) return Minutes.Select(x => x.Minute).Distinct().Count(); } }

        // ---- apps.csv (local only): one line per app per minute
        public const string Header = "minute,app,name,down_bytes,up_bytes";
        public void Save(string path)
        {
            try
            {
                var sb = new StringBuilder(Header + "\n");
                foreach (var m in List()) sb.Append(m.Minute).Append(',').Append(Clean(m.Key)).Append(',').Append(Clean(m.Name)).Append(',').Append(m.In).Append(',').Append(m.Out).Append('\n');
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
                var now = HistoryBook.MinuteOf(nowUtc);
                lock (Minutes)
                {
                    foreach (var line in File.ReadAllLines(path).Skip(1))
                    {
                        var p = line.Split(','); long m, i, o;
                        if (p.Length < 5 || !long.TryParse(p[0], out m) || m <= now - KeepMinutes || m > now || string.IsNullOrEmpty(p[1])) continue;
                        if (!long.TryParse(p[3], out i) || !long.TryParse(p[4], out o) || i < 0 || o < 0) continue;
                        var key = p[1].ToLowerInvariant();
                        if (Minutes.Any(x => x.Minute == m && x.Key == key) || Minutes.Count(x => x.Minute == m) >= TopPerMinute) continue;
                        Minutes.Add(new AppMinute { Minute = m, Key = key, Name = string.IsNullOrEmpty(p[2]) ? GameWatcher.PrettyName(key) : p[2], In = i, Out = o });
                    }
                }
            }
            catch { }
        }
        static string Clean(string s) { return new string((s ?? "").Select(ch => ch == ',' || ch == ';' || ch == '\n' || ch == '\r' || ch == '"' ? ' ' : ch).ToArray()).Trim(); }
    }
}
