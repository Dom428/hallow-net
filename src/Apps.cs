// Hallow Net - which apps have network connections now (TCP / UDP tables -> owner process -> app), what each one sends and receives
// (only with the helper - or, for TCP over IPv4, when Windows' extended TCP statistics happen to be switched on already), and the
// game's server: the remote end the game talks to most.
// Honest about UDP: Windows' UDP table only has the LOCAL port, so without the helper a UDP game server can't be seen - then the game's
// TCP connections are used (often a login / matchmaking server rather than the match itself), or you pick one in the app's details.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace HallowNet
{
    public class Endpoint
    {
        public bool Udp; public IPAddress Remote; public int RemotePort, LocalPort; public string State;
        public long In, Out;          // bytes this session (helper / extended stats), 0 = unknown
        public double DownBps, UpBps; // last second (helper)
        public string Name;           // reverse DNS, only after "Look up names"
    }

    public class AppRow
    {
        public string Key, Name, Path; public bool IsGame, IsSystem;
        public List<int> Pids = new List<int>();
        public int Tcp, Udp, Established;
        public HashSet<string> RemoteHosts = new HashSet<string>();
        public double DownBps, UpBps; public long TotalDown, TotalUp;
        public bool HaveBytes;
        public List<Endpoint> Endpoints = new List<Endpoint>();
        public long Total { get { return TotalDown + TotalUp; } }
    }

    public static class AppSorts { public const string Name = "name", Connections = "connections", Down = "down", Up = "up", Total = "total"; }

    public class GameTarget
    {
        public IPAddress Ip; public int Port; public bool Udp; public string How; public double Score;
        // How: "udp" (the helper saw the game's UDP traffic - the match server), "match" (1.3, no helper: a TCP connection that opened
        // together with the game's UDP match socket - see UdpWatch), "tcp" (a TCP connection that isn't web), "web" (only
        // HTTPS connections - probably a login / store server), "you" (you picked it)
        public string Describe()
        {
            switch (How)
            {
                case "udp": return "the server the game sends most UDP traffic to (seen by the helper)";
                case "match": return "a guess without the helper: the game's connection that opened together with its match socket (UDP) - likely the match server";
                case "tcp": return "the game's TCP connection (may be the match server, may be matchmaking)";
                case "web": return "only web connections found - probably a login or store server, not the match server";
                case "you": return "the address you picked";
            }
            return "";
        }
    }

    public static class AppBook
    {
        static readonly HashSet<int> WebPorts = new HashSet<int> { 80, 443, 8080, 8443 };

        // groups the connection tables by app (exe name). names: pid -> (name, path). helper: the latest frame + session totals.
        public static List<AppRow> Build(List<TcpConn> tcp, List<UdpEp> udp, Func<int, Tuple<string, string>> names, HelperFrame frame, Dictionary<int, long[]> totals, Func<string, bool> isGame)
        {
            var rows = new Dictionary<string, AppRow>(StringComparer.OrdinalIgnoreCase);
            Func<int, AppRow> row = pid =>
            {
                var n = names(pid); var name = n == null || string.IsNullOrEmpty(n.Item1) ? "pid " + pid : n.Item1;
                var key = name.ToLowerInvariant();
                AppRow r;
                if (!rows.TryGetValue(key, out r))
                {
                    r = new AppRow { Key = key, Name = GameWatcher.Friendly(n == null ? null : n.Item2, name), Path = n == null ? null : n.Item2, IsSystem = pid == 4 || pid == 0 || key == "svchost" || key == "system" };
                    r.IsGame = isGame != null && isGame(key);
                    rows[key] = r;
                }
                if (!r.Pids.Contains(pid)) r.Pids.Add(pid);
                return r;
            };
            foreach (var c in tcp ?? new List<TcpConn>())
            {
                if (c.State == 2) continue;   // listening sockets aren't connections
                var r = row(c.Pid); r.Tcp++;
                if (c.Established) r.Established++;
                if (!Addr.IsLoopback(c.Remote)) r.RemoteHosts.Add(c.Remote.ToString());
                r.Endpoints.Add(new Endpoint { Udp = false, Remote = c.Remote, RemotePort = c.RemotePort, LocalPort = c.LocalPort, State = TcpConn.StateName(c.State) });
            }
            foreach (var u in udp ?? new List<UdpEp>()) { var r = row(u.Pid); r.Udp++; }
            if (frame != null)
            {
                var byPid = rows.Values.SelectMany(r => r.Pids.Select(p => new { p, r })).ToDictionary(x => x.p, x => x.r);
                foreach (var p in frame.Procs)
                {
                    AppRow r; if (!byPid.TryGetValue(p.Pid, out r)) { r = row(p.Pid); byPid[p.Pid] = r; }
                    r.DownBps += p.In / frame.Seconds; r.UpBps += p.Out / frame.Seconds; r.HaveBytes = true;
                }
                foreach (var f in frame.Flows)
                {
                    AppRow r; if (!byPid.TryGetValue(f.Pid, out r)) continue;
                    var ep = r.Endpoints.FirstOrDefault(e => e.Udp == f.Udp && f.Remote.Equals(e.Remote) && e.RemotePort == f.Port);
                    if (ep == null) { ep = new Endpoint { Udp = f.Udp, Remote = f.Remote, RemotePort = f.Port, State = f.Udp ? "UDP traffic" : "connected" }; r.Endpoints.Add(ep); if (!Addr.IsLoopback(f.Remote)) r.RemoteHosts.Add(f.Remote.ToString()); }
                    ep.DownBps = f.In / frame.Seconds; ep.UpBps = f.Out / frame.Seconds;
                }
            }
            if (totals != null)
                foreach (var r in rows.Values)
                    foreach (var pid in r.Pids) { long[] t; if (totals.TryGetValue(pid, out t)) { r.TotalDown += t[0]; r.TotalUp += t[1]; r.HaveBytes = true; } }
            return rows.Values.ToList();
        }

        public static List<AppRow> Sort(List<AppRow> rows, string by)
        {
            switch (by)
            {
                case AppSorts.Name: return rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                case AppSorts.Down: return rows.OrderByDescending(r => r.DownBps).ThenByDescending(r => r.TotalDown).ThenBy(r => r.Name).ToList();
                case AppSorts.Up: return rows.OrderByDescending(r => r.UpBps).ThenByDescending(r => r.TotalUp).ThenBy(r => r.Name).ToList();
                case AppSorts.Total: return rows.OrderByDescending(r => r.Total).ThenBy(r => r.Name).ToList();
                default: return rows.OrderByDescending(r => r.IsGame).ThenByDescending(r => r.Established + r.Udp).ThenBy(r => r.Name).ToList();
            }
        }

        // the game's server, best guess first. gamePids: the game's processes. flows: the helper's busiest remote ends (null = no helper).
        public static List<GameTarget> GameTargets(ICollection<int> gamePids, List<TcpConn> tcp, List<FlowBytes> flows)
        {
            var l = new List<GameTarget>();
            if (gamePids == null || gamePids.Count == 0) return l;
            if (flows != null)
                foreach (var g in flows.Where(f => f.Udp && gamePids.Contains(f.Pid) && Addr.IsPublic(f.Remote) && f.Port != 53 && f.Port != 123 && f.Port != 3478 && f.Port != 19302)
                    .GroupBy(f => f.Remote + ":" + f.Port))
                {
                    var f = g.First();
                    l.Add(new GameTarget { Ip = f.Remote, Port = f.Port, Udp = true, How = "udp", Score = 1e9 + g.Sum(x => x.Total) });
                }
            foreach (var c in (tcp ?? new List<TcpConn>()).Where(c => c.Established && gamePids.Contains(c.Pid) && Addr.IsPublic(c.Remote)))
            {
                if (l.Any(x => x.Ip.Equals(c.Remote))) continue;
                bool web = WebPorts.Contains(c.RemotePort);
                long bytes = 0;
                if (flows != null) bytes = flows.Where(f => !f.Udp && f.Pid == c.Pid && f.Remote.Equals(c.Remote) && f.Port == c.RemotePort).Sum(f => f.Total);
                l.Add(new GameTarget { Ip = c.Remote, Port = c.RemotePort, Udp = false, How = web ? "web" : "tcp", Score = (web ? 1e3 : 1e6) + bytes });
            }
            return l.OrderByDescending(x => x.Score).ThenBy(x => x.Ip.ToString(), StringComparer.Ordinal).ToList();
        }
    }
}
