// Hallow Net 1.3 - UDP game servers WITHOUT the helper: a short, honest guess from the tables Windows gives every user.
// Windows' UDP table (GetExtendedUdpTable) only has the game's LOCAL ports - never where they send. What it does show is WHEN a game
// opens a new UDP port: most games open their match socket when a match starts, after the start-up ones (voice, launcher, telemetry).
// So, while a game runs:
//   1. the game's UDP ports seen at the first look (when the game started, or when Hallow Net started) are the start-up ones;
//   2. a port that appears later and is still there at the next look (5 s on) is the MATCH SOCKET - the newest one that's still open;
//   3. the game's TCP connections to public, non-web addresses that OPENED within 45 seconds of that socket (not the ones it had at the
//      start, which are login / matchmaking) are the likely match server - closest in time first. That one is pinged.
// When no TCP connection opened with it, Hallow Net says the game is in a match on UDP port N and that the address can't be seen
// without the helper - it never guesses an address out of thin air. Read-only: the same two tables the Apps page already reads; no
// handle to the game, nothing injected, nothing sent to the game, nothing that anti-cheat could see.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace HallowNet
{
    public class MatchSocket { public int LocalPort; public DateTime Since; }

    public class UdpWatch
    {
        public static readonly TimeSpan Window = TimeSpan.FromSeconds(45);
        static readonly HashSet<int> WebPorts = new HashSet<int> { 80, 443, 8080, 8443 };
        static readonly HashSet<int> NotMatchPorts = new HashSet<int> { 53, 67, 68, 123, 137, 138, 1900, 3478, 3702, 5353, 5355, 19302 };   // DNS, DHCP, NTP, NetBIOS, SSDP, STUN, WS-Discovery, mDNS, LLMNR
        string game;                                                    // the game being watched (key)
        readonly HashSet<int> startPorts = new HashSet<int>();          // the game's UDP ports at the first look
        readonly Dictionary<int, DateTime> seen = new Dictionary<int, DateTime>();       // later ports -> first seen
        readonly Dictionary<int, int> looks = new Dictionary<int, int>();                // later ports -> how many looks they've been there
        readonly HashSet<string> startTcp = new HashSet<string>();      // the game's TCP connections at the first look
        readonly Dictionary<string, DateTime> tcpSeen = new Dictionary<string, DateTime>();
        public MatchSocket Match;                                       // the match socket, null = none seen (yet)
        public GameTarget Guess;                                        // the likely match server, null = none

        public void Reset() { game = null; startPorts.Clear(); seen.Clear(); looks.Clear(); startTcp.Clear(); tcpSeen.Clear(); Match = null; Guess = null; }

        // one look at the tables (every 5 s while a game runs). Returns the likely match server, or null.
        public GameTarget Update(DateTime now, string gameKey, ICollection<int> gamePids, List<UdpEp> udp, List<TcpConn> tcp)
        {
            if (gameKey == null || gamePids == null || gamePids.Count == 0) { Reset(); return null; }
            var ports = new HashSet<int>((udp ?? new List<UdpEp>()).Where(u => gamePids.Contains(u.Pid) && u.LocalPort > 0 && !NotMatchPorts.Contains(u.LocalPort) && (u.Local == null || !IPAddress.IsLoopback(u.Local))).Select(u => u.LocalPort));
            var conns = (tcp ?? new List<TcpConn>()).Where(c => c.Established && gamePids.Contains(c.Pid) && c.Remote != null && Addr.IsPublic(c.Remote)).ToList();
            if (gameKey != game)
            {
                Reset(); game = gameKey;
                foreach (var p in ports) startPorts.Add(p);
                foreach (var c in conns) startTcp.Add(Id(c));
                return null;
            }
            // UDP ports: new ones get a first-seen time; ones that closed are forgotten
            foreach (var p in ports) if (!startPorts.Contains(p)) { if (!seen.ContainsKey(p)) { seen[p] = now; looks[p] = 0; } looks[p]++; }
            foreach (var gone in seen.Keys.Where(p => !ports.Contains(p)).ToList()) { seen.Remove(gone); looks.Remove(gone); }
            startPorts.IntersectWith(ports);
            // TCP connections: when each one opened (as far as these looks can tell)
            foreach (var c in conns) { var id = Id(c); if (!startTcp.Contains(id) && !tcpSeen.ContainsKey(id)) tcpSeen[id] = now; }
            var open = new HashSet<string>(conns.Select(Id));
            foreach (var gone in tcpSeen.Keys.Where(k => !open.Contains(k)).ToList()) tcpSeen.Remove(gone);
            // the match socket: the newest later port that's been there for two looks or more
            var m = seen.Where(kv => looks[kv.Key] >= 2).OrderByDescending(kv => kv.Value).ThenByDescending(kv => kv.Key).Select(kv => new MatchSocket { LocalPort = kv.Key, Since = kv.Value }).FirstOrDefault();
            Match = m;
            Guess = null;
            if (m == null) return null;
            // the likely match server: a non-web TCP connection that opened together with the match socket, closest in time first
            var best = conns.Where(c => !WebPorts.Contains(c.RemotePort) && tcpSeen.ContainsKey(Id(c)))
                .Select(c => new { c, dt = Math.Abs((tcpSeen[Id(c)] - m.Since).TotalSeconds) })
                .Where(x => x.dt <= Window.TotalSeconds)
                .OrderBy(x => x.dt).ThenBy(x => x.c.Remote.ToString(), StringComparer.Ordinal).FirstOrDefault();
            if (best != null) Guess = new GameTarget { Ip = best.c.Remote, Port = best.c.RemotePort, Udp = false, How = "match", Score = 5e6 - best.dt };
            return Guess;
        }
        static string Id(TcpConn c) { return c.Pid + "|" + c.Remote + "|" + c.RemotePort + "|" + c.LocalPort; }

        // the game's target list with the guess on top (it replaces a plain "tcp" entry for the same address). With the helper's UDP
        // view (How "udp") the guess is never needed and isn't added.
        public static List<GameTarget> Merge(List<GameTarget> list, GameTarget guess)
        {
            list = list ?? new List<GameTarget>();
            if (guess == null || list.Any(x => x.How == "udp")) return list;
            var r = list.Where(x => !x.Ip.Equals(guess.Ip)).ToList();
            r.Insert(0, guess);
            return r;
        }
    }
}
