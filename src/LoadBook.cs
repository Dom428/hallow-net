// Hallow Net 1.5 - checks under load kept across restarts: %LOCALAPPDATA%\HallowNet\load.csv (the HALLOW_NET_TESTDIR folder in test
// mode), the last 500 checks. One line per check: when, download / upload, grade, rise, the router's rise, where, the average speed,
// "no load" and "most pings lost" - numbers and words only, never an address, a Wi-Fi name or an app name. The Diagnose page shows
// the grade per week (the typical check of each week, and its worst) for downloads and uploads.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowNet
{
    public class LoadRow
    {
        public DateTime T; public bool Upload; public string Grade;
        public double RiseMs = double.NaN, RouterRiseMs = double.NaN, AvgKBps = double.NaN;
        public string Where = LoadWhere.Unknown; public bool NoLoad, MostLost;
        // for sorting: how bad it was (most pings lost = worse than any rise)
        public double Severity { get { return MostLost ? double.PositiveInfinity : double.IsNaN(RiseMs) ? double.PositiveInfinity : RiseMs; } }
    }

    public class LoadWeekSide
    {
        public int Checks, NoLoad;                  // graded checks, and checks where nothing was running
        public string Typical, Worst, Best;         // grades (null = no graded check that week)
        public double TypicalRiseMs = double.NaN;   // the typical check's rise (NaN when it lost most pings)
        public bool TypicalLost;
    }

    public class LoadWeek { public DateTime Start; public LoadWeekSide Down = new LoadWeekSide(), Up = new LoadWeekSide(); }

    public class LoadBook
    {
        public const int Keep = 500;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const string TimeFormat = "yyyy-MM-ddTHH:mm:ss";
        public const string Header = "time,direction,grade,rise_ms,router_rise_ms,where,avg_kbps,no_load,most_lost";
        readonly List<LoadRow> rows = new List<LoadRow>();

        // a finished check -> a row; null for a check that stopped or where nothing answered (nothing to keep)
        public static LoadRow RowOf(LoadResult r)
        {
            if (r == null || (r.Grade == null && !r.NoLoad)) return null;
            return new LoadRow { T = r.When, Upload = r.Upload, Grade = r.Grade, RiseMs = r.RiseMs, RouterRiseMs = r.RouterRiseMs, AvgKBps = r.AvgDownKBps, Where = r.Where ?? LoadWhere.Unknown, NoLoad = r.NoLoad, MostLost = r.MostLost };
        }
        public bool Add(LoadResult r) { var row = RowOf(r); if (row == null) return false; AddRow(row); return true; }
        public void AddRow(LoadRow row)
        {
            if (row == null) return;
            lock (rows) { rows.Add(row); Cap(); }
        }
        void Cap() { if (rows.Count > Keep) rows.RemoveRange(0, rows.Count - Keep); }
        public List<LoadRow> List() { lock (rows) return rows.ToList(); }
        public int Count { get { lock (rows) return rows.Count; } }
        public void Clear() { lock (rows) rows.Clear(); }

        // ---- the file
        static string N(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? "" : Math.Round(v, 1).ToString("0.#", Inv); }
        static double D(string s) { double v; return double.TryParse(s, NumberStyles.Float, Inv, out v) ? v : double.NaN; }
        public static string Line(LoadRow r)
        {
            return r.T.ToString(TimeFormat, Inv) + "," + (r.Upload ? "up" : "down") + "," + (r.Grade ?? "") + "," + N(r.RiseMs) + "," + N(r.RouterRiseMs) + "," + Clean(r.Where) + "," + N(r.AvgKBps) + "," + (r.NoLoad ? 1 : 0) + "," + (r.MostLost ? 1 : 0);
        }
        static string Clean(string w) { return w == LoadWhere.None || w == LoadWhere.Home || w == LoadWhere.Line ? w : LoadWhere.Unknown; }
        public static LoadRow Parse(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            var p = line.Trim().Split(',');
            if (p.Length != 9) return null;
            DateTime t; if (!DateTime.TryParseExact(p[0], TimeFormat, Inv, DateTimeStyles.None, out t)) return null;
            if (p[1] != "down" && p[1] != "up") return null;
            var g = p[2]; if (g != "" && g != "A" && g != "B" && g != "C" && g != "D" && g != "F") return null;
            var r = new LoadRow { T = t, Upload = p[1] == "up", Grade = g == "" ? null : g, RiseMs = D(p[3]), RouterRiseMs = D(p[4]), Where = Clean(p[5]), AvgKBps = D(p[6]), NoLoad = p[7] == "1", MostLost = p[8] == "1" };
            if (r.Grade == null && !r.NoLoad) return null;
            return r;
        }
        public void Save(string path)
        {
            try
            {
                var sb = new StringBuilder(); sb.AppendLine(Header);
                foreach (var r in List()) sb.AppendLine(Line(r));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".tmp"; File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            catch { }
        }
        public void Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                var got = File.ReadAllLines(path).Select(Parse).Where(r => r != null).OrderBy(r => r.T).ToList();
                lock (rows) { rows.Clear(); rows.AddRange(got); Cap(); }
            }
            catch { }
        }

        // ---- the grade over weeks (weeks start on Monday), newest first, only weeks with checks
        public static DateTime WeekStart(DateTime t) { var d = t.Date; int back = ((int)d.DayOfWeek + 6) % 7; return d.AddDays(-back); }
        public List<LoadWeek> Weeks(int max)
        {
            return List().GroupBy(r => WeekStart(r.T)).OrderByDescending(g => g.Key).Take(Math.Max(0, max))
                .Select(g => new LoadWeek { Start = g.Key, Down = Side(g.Where(r => !r.Upload)), Up = Side(g.Where(r => r.Upload)) }).ToList();
        }
        public static LoadWeekSide Side(IEnumerable<LoadRow> rs)
        {
            var all = rs.ToList(); var s = new LoadWeekSide { NoLoad = all.Count(r => r.NoLoad) };
            var graded = all.Where(r => r.Grade != null).OrderBy(r => r.Severity).ToList();
            s.Checks = graded.Count;
            if (graded.Count == 0) return s;
            var typical = graded[(graded.Count - 1) / 2];   // the middle check (the better one of the two middles)
            s.Typical = typical.Grade; s.TypicalRiseMs = typical.MostLost ? double.NaN : typical.RiseMs; s.TypicalLost = typical.MostLost;
            s.Best = graded[0].Grade; s.Worst = graded[graded.Count - 1].Grade;
            return s;
        }
    }
}
