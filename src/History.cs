// Hallow Net - the last 24 hours, one row a minute: ping p95 and loss (to the main target: the game's server while one is pinged,
// else the public target, else your router), average download / upload of the active adapter, and whether a game ran. Kept in
// %LOCALAPPDATA%\HallowNet\history.csv - on this PC only, never sent anywhere. Numbers only: no addresses, no names.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowNet
{
    public class MinuteSample
    {
        public long Minute;   // minutes since 1970 (UTC)
        public double PingP95 = double.NaN, LossPct = double.NaN, DownKBps, UpKBps; public bool Gaming;
        public DateTime Local { get { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(Minute).ToLocalTime(); } }
    }

    public class HistoryBook
    {
        public readonly List<MinuteSample> Minutes = new List<MinuteSample>();
        public const int KeepMinutes = 24 * 60;
        long curMinute = -1; readonly List<double> pings = new List<double>(); double down, up; int n; bool gaming;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static long MinuteOf(DateTime utc) { return (long)Math.Floor((utc.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMinutes); }

        // one second: ping (NaN = lost, null = nothing pinged that second), the active adapter's KB/s, gaming
        public void AddSecond(DateTime utc, double? pingMs, double downKBps, double upKBps, bool isGaming)
        {
            var m = MinuteOf(utc);
            lock (Minutes)
            {
                if (curMinute >= 0 && m != curMinute) RollUp();
                curMinute = m;
                if (pingMs.HasValue) pings.Add(pingMs.Value);
                if (!double.IsNaN(downKBps) && !double.IsNaN(upKBps)) { down += downKBps; up += upKBps; n++; }
                gaming |= isGaming;
                Prune(m);
            }
        }
        void RollUp()
        {
            if (curMinute < 0) return;
            var st = PingStats.Compute(pings);
            var s = new MinuteSample { Minute = curMinute, PingP95 = st.P95, LossPct = st.Sent == 0 ? double.NaN : st.LossPct, DownKBps = n == 0 ? 0 : down / n, UpKBps = n == 0 ? 0 : up / n, Gaming = gaming };
            Minutes.RemoveAll(x => x.Minute == curMinute);
            Minutes.Add(s);
            pings.Clear(); down = up = 0; n = 0; gaming = false;
        }
        public void Flush() { lock (Minutes) { RollUp(); curMinute = -1; } }
        void Prune(long nowMinute) { Minutes.RemoveAll(x => x.Minute <= nowMinute - KeepMinutes); }
        public List<MinuteSample> List() { lock (Minutes) return Minutes.OrderBy(x => x.Minute).ToList(); }

        public void Save(string path)
        {
            try
            {
                var sb = new StringBuilder("minute,ping_p95_ms,loss_pct,down_kbps,up_kbps,gaming\n");
                foreach (var m in List())
                    sb.Append(m.Minute).Append(',').Append(F(m.PingP95)).Append(',').Append(F(m.LossPct)).Append(',').Append(F(m.DownKBps)).Append(',').Append(F(m.UpKBps)).Append(',').Append(m.Gaming ? 1 : 0).Append('\n');
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".tmp"; File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            catch { }
        }
        static string F(double v) { return double.IsNaN(v) ? "" : Math.Round(v, 1).ToString(Inv); }
        static double P(string s) { double v; return double.TryParse(s, NumberStyles.Float, Inv, out v) ? v : double.NaN; }
        public void Load(string path, DateTime nowUtc)
        {
            try
            {
                if (!File.Exists(path)) return;
                var now = MinuteOf(nowUtc);
                lock (Minutes)
                {
                    foreach (var line in File.ReadAllLines(path).Skip(1))
                    {
                        var p = line.Split(','); long m;
                        if (p.Length < 6 || !long.TryParse(p[0], out m) || m <= now - KeepMinutes || m > now) continue;
                        Minutes.RemoveAll(x => x.Minute == m);
                        Minutes.Add(new MinuteSample { Minute = m, PingP95 = P(p[1]), LossPct = P(p[2]), DownKBps = Z(P(p[3])), UpKBps = Z(P(p[4])), Gaming = p[5] == "1" });
                    }
                }
            }
            catch { }
        }
        static double Z(double v) { return double.IsNaN(v) ? 0 : v; }
    }
}
