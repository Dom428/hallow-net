// Hallow Net - the engine: once a second it reads the adapters (speeds), works out which adapter faces the internet, keeps the ping
// targets right (router, DNS, public target, the game's server), looks at the connection tables when someone needs them, checks the
// alert rules and feeds the 24-hour history. No WPF in here - the tests drive it with FakeNet / FakePinger and a fake clock.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace HallowNet
{
    public class Engine : IDisposable
    {
        public readonly NetSettings S;
        public readonly INet Net; public readonly IPinger Pinger; public readonly GameWatcher Games;
        public readonly RateBook Rates = new RateBook();
        public readonly PingBook Pings;
        public readonly HelperHost Helper = new HelperHost();
        public readonly AlertCenter Alerts = new AlertCenter();
        public readonly HistoryBook History = new HistoryBook();
        public readonly GameHistoryBook GameBook = new GameHistoryBook();   // 1.2: ping history per game
        public readonly AppHistoryBook AppHistory = new AppHistoryBook();   // 1.3: per-app history (opt-in, the helper's numbers)
        public readonly UdpWatch UdpGuess = new UdpWatch();                 // 1.3: the game's UDP match socket without the helper
        public readonly OutageBook Outages = new OutageBook();             // 1.6: the outage log (outages.csv)
        public Func<DateTime> Now = () => DateTime.Now;
        public Func<bool> FullScreenNow = () => GameWatcher.FullscreenOn;
        public Func<VpnState> VpnSource = Siblings.Vpn; public Func<TorrentsState> TorrentsSource = Siblings.Torrents;

        public volatile List<AdapterInfo> AdapterList = new List<AdapterInfo>();
        public volatile AdapterInfo Active, Physical;      // public-facing adapter; the physical one under a VPN (or the same)
        public volatile WifiInfo Wifi;
        public volatile VpnState Vpn = new VpnState(); public volatile TorrentsState Torrents = new TorrentsState();
        public volatile List<AppRow> AppsNow = new List<AppRow>(); public DateTime AppsAt;
        public volatile List<GameTarget> GameTargets = new List<GameTarget>(); public volatile GameTarget GameTarget;
        public volatile string GameKey, GameName; public volatile bool FullScreen;
        public bool Gaming { get { return GameKey != null || FullScreen; } }
        public volatile bool WantApps;                      // the Apps page is open: tables every 2 s
        public volatile DiagnosisRun Diag; public volatile Verdict LastVerdict;
        public bool Diagnosing { get { var d = Diag; return d != null && d.Progress < 100; } }
        // 1.4: check under load (bufferbloat) - the run, the latest result, and the earlier ones this session (newest last, at most 10)
        public volatile LoadCheckRun Load; public volatile LoadResult LastLoad;
        public volatile LoadResult LastUpload;                              // 1.5: the latest upload check (LastLoad = the latest download check)
        public readonly List<LoadResult> LoadHistory = new List<LoadResult>();
        public readonly LoadBook LoadBook = new LoadBook();                 // 1.5: every check kept across restarts (load.csv, the last 500)
        public Action<LoadResult> LoadFinished;                            // 1.5: the controller saves load.csv
        public ITrafficCounter Traffic;   // the public-facing adapter's receive / send counters (tests hand in a fake)
        public volatile PublicChoice V6Choice = new PublicChoice();         // 1.5: IPv6 public target when the network only has IPv6
        public bool LoadChecking { get { var l = Load; return l != null && l.Progress < 100; } }
        public bool FastLoad;              // tests / snaps: the load check doesn't sleep
        public volatile bool EStatsOn; DateTime estatsChecked = DateTime.MinValue;
        public long Ticks;

        readonly Dictionary<int, Tuple<string, string>> names = new Dictionary<int, Tuple<string, string>>();
        readonly List<Tuple<DateTime, List<FlowBytes>>> recentFlows = new List<Tuple<DateTime, List<FlowBytes>>>();
        readonly List<double> mainSamples = new List<double>();
        readonly List<PingSample> gameSamples = new List<PingSample>(), publicSamples = new List<PingSample>();
        bool wasGaming, inLoss, offline; DateTime? lastSpikeSeen; DateTime lastSpikeEvent = DateTime.MinValue; int bigRun, offRun; string lastGameName;
        readonly Dictionary<string, int> appBigRun = new Dictionary<string, int>(); readonly HashSet<string> bigRaised = new HashSet<string>(); DateTime lastAdapterBig = DateTime.MinValue;
        bool vpnWas; int lastEvents;

        public Engine(NetSettings s, INet net, IPinger pinger, IProcessSource procs)
        {
            S = s; Net = net; Pinger = pinger;
            Games = new GameWatcher(procs);
            Pings = new PingBook(pinger) { Now = () => Now(), SpikeMs = s.SpikeMs };
            Outages.Ended = r => Alerts.Raise(EventKinds.Offline, r.Where == OutageWhere.VpnTrouble ? "The VPN had trouble for " + OutageReport.Length(r) + " - its server still answered, so your line worked." : r.Where == OutageWhere.Vpn ? "No answer through the VPN for " + OutageReport.Length(r) + " - your line or the VPN server, can't tell which." : "The internet was out for " + OutageReport.Length(r) + (r.Where == OutageWhere.Line ? " - your router still answered." : r.Where == OutageWhere.Home ? " - your router was silent too." : "."), false, Gaming);   // quiet: the Timeline only
            Pings.Sampled += (series, sample) =>
            {
                lock (outSamples) { outSamples.Add(Tuple.Create(series, !double.IsNaN(sample.Ms))); if (outSamples.Count > 200) outSamples.RemoveAt(0); }
                if (series.Key == MainKey) lock (mainSamples) mainSamples.Add(sample.Ms);
                if (series.Key == TargetKeys.Game) lock (gameSamples) gameSamples.Add(sample);
                else if (series.Key == TargetKeys.Public) lock (gameSamples) publicSamples.Add(sample);
            };
            Helper.Frame += f => { lock (recentFlows) { recentFlows.Add(Tuple.Create(Now(), f.Flows)); recentFlows.RemoveAll(x => (Now() - x.Item1).TotalSeconds > 10); } };
            Helper.Frame += f => { if (S.KeepAppHistory) AppHistory.Add(Now().ToUniversalTime(), f, NameOf); };   // 1.3: only when you switched it on
            Helper.Now = () => Now();
            Alerts.Now = () => Now(); Alerts.Mode = () => S.Alerts;
            Traffic = new AdapterTraffic(net, () => { var a = Active; return a == null ? null : a.Id; });
        }

        // ================================================================ once a second
        public void Tick()
        {
            var now = Now(); Ticks++;
            List<AdapterInfo> ads; try { ads = Net.Adapters(); } catch { ads = new List<AdapterInfo>(); }
            AdapterList = ads;
            // which adapter faces the internet: the IPv4 route (to your own IPv4 target, else 1.1.1.1) - 1.5: and the IPv6 route (to your
            // own IPv6 target, else 2606:4700:4700::1111), which is the one used when there's no IPv4 route at all (or you typed an IPv6 target)
            var mine = ConfiguredPublic;
            bool mine6 = mine != null && mine.AddressFamily == AddressFamily.InterNetworkV6;
            int idx4 = Net.PublicIndex(mine != null && !mine6 ? mine : PublicPick.V4Ip), idx6 = Net.PublicIndex(mine6 ? mine : PublicPick.V6Ip);
            var act4 = ads.FirstOrDefault(a => a.Index == idx4 && a.Up && idx4 > 0);
            var act6 = ads.FirstOrDefault(a => a.Index == idx6 && a.Up && idx6 > 0);
            var act = mine6 ? act6 ?? act4 : act4 ?? act6;
            Active = act;
            var was6 = V6Choice;
            V6Choice = act == null ? new PublicChoice() : PublicPick.Decide(act.Addresses, act.Gateways, act4 != null && act4.Index == act.Index, act6 != null && act6.Index == act.Index);
            if (V6Choice.V6 != was6.V6 && S.PublicAutoV6 && S.PublicOn && mine != null && mine.Equals(PublicPick.V4Ip))
                Alerts.Raise(EventKinds.Switch, V6Choice.V6 ? "Public target: pinging " + PublicPick.V6 + " (IPv6) - " + V6Choice.Why.Substring(0, 1).ToLowerInvariant() + V6Choice.Why.Substring(1) + "." : "Public target: back to " + PublicPick.V4 + " (this network has IPv4 again).", false, Gaming);
            Physical = act != null && act.Kind == Kinds.Vpn ? ads.FirstOrDefault(a => a.Up && (a.Kind == Kinds.WiFi || a.Kind == Kinds.Ethernet || a.Kind == Kinds.Cellular) && a.Gateway4 != null) ?? act : act;
            Rates.Update(now, ads, act == null ? null : act.Id);
            lock (Rates.All) { while (lastEvents < Rates.Events.Count) Alerts.Raise(EventKinds.Switch, "Network: " + Rates.Events[lastEvents++], false, Gaming); }
            // offline / back
            if (act == null) { if (++offRun == 5 && !offline) { offline = true; Alerts.Raise(EventKinds.Offline, "No connection to the internet.", true, Gaming); } }
            else { if (offline) Alerts.Raise(EventKinds.Offline, "Connection back (" + act.KindWord + ").", false, Gaming); offline = false; offRun = 0; }

            var gameBefore = GameKey;
            if (Ticks % 5 == 1) Slow();
            // the tables when the Apps page is open, every 5 s while a game runs (its server), and right away when a game starts
            if ((WantApps && Ticks % 2 == 0) || (GameKey != null && (Ticks % 5 == 0 || GameKey != gameBefore)) || AppsAt == DateTime.MinValue) RefreshApps();
            UpdateTargets();
            WatchOutages(now, act4 != null, act6 != null);
            CheckAlerts(now);
            // history: the main target's pings this second, and the active adapter's speed
            List<double> ps; lock (mainSamples) { ps = mainSamples.ToList(); mainSamples.Clear(); }
            var utc = now.ToUniversalTime(); double d = Rates.ActiveDown.Last, u = Rates.ActiveUp.Last;
            if (ps.Count == 0) History.AddSecond(utc, null, d, u, Gaming);
            else for (int i = 0; i < ps.Count; i++) History.AddSecond(utc, ps[i], i == 0 ? d : double.NaN, i == 0 ? u : double.NaN, Gaming);
            RecordGame(utc);
            AppHistory.Tick(utc);
        }

        // ================================================================ 1.6: the outage log - fed with the pings of the last second
        readonly List<Tuple<PingSeries, bool>> outSamples = new List<Tuple<PingSeries, bool>>();
        IPAddress vpnServer; int serverOk, serverLost;   // the VPN's own server, when it's certain (VpnServer.cs)
        readonly object confirmGate = new object(); bool confirmBusy, secondAnswers; int tries; string secondFor; DateTime confirmAt = DateTime.MinValue, confirmOkAt = DateTime.MinValue, confirmLostAt = DateTime.MinValue;
        void WatchOutages(DateTime now, bool v4, bool v6)
        {
            List<Tuple<PingSeries, bool>> got; lock (outSamples) { got = outSamples.ToList(); outSamples.Clear(); }
            var utc = now.ToUniversalTime(); var act = Active; var ph = Physical; var target = PublicIp;
            // silent behind a VPN: look at the VPN's state every second instead of every five - a disconnect must not look like an outage
            if (Vpn.Connected && got.Any(g => g.Item1.Key == TargetKeys.Public && !g.Item2)) try { Vpn = VpnSource() ?? new VpnState(); } catch { }
            // the target only counts when it really is on the internet (you can type any address)
            if (target != null && !OnInternet(target)) target = null;
            bool vpnUp = act != null && act.Kind == Kinds.Vpn;
            bool behind = act != null && act.Kind == Kinds.Vpn && !Vpn.Connecting;
            if (!behind) vpnServer = null; else if (vpnServer == null || Ticks % 5 == 1) vpnServer = VpnServer.Find(Net.VpnPeer(), Net.HostRoutes(), ph);
            var i = new OutageInput { Utc = utc, On = S.KeepOutages, LinkUp = act != null, Link = ph == null ? Kinds.Other : ph.Kind, HaveTarget = target != null, VpnOn = Vpn.Connected || Vpn.Connecting || vpnUp, VpnBusy = Vpn.Connecting, DownKBps = Rates.ActiveDown.Last };
            i.Key = (ph == null ? "" : ph.Id + " " + ph.Gateway4) + "|" + (act == null ? "" : act.Id) + "|" + (Vpn.Connecting ? "ing" : Vpn.Connected ? "on " + Vpn.Server : "") + " " + vpnServer + "|" + string.Join(" ", AdapterList.Where(a => a.Kind == Kinds.Vpn && a.Up).Select(a => a.Id).OrderBy(x => x, StringComparer.Ordinal)) + "|" + target;
            foreach (var g in got)
            {
                var s = g.Item1; if (Pings.Get(s.Key) != s) continue;   // the target changed since
                if (s.Key == TargetKeys.Router) { if (g.Item2) i.RouterOk++; else i.RouterLost++; }
                else if (s.Key == TargetKeys.Public) { if (g.Item2) i.MainOk++; else i.MainLost++; }
                else if (OnInternet(s.Target) && !s.Target.Equals(RouterIp) && !s.Target.Equals(target))
                {
                    // your DNS server or the game's server, when it's on the internet: an answer proves the line works; silence only
                    // says something when it normally answers
                    if (g.Item2) i.OtherOk = true; else if (s.All().Any(x => !double.IsNaN(x.Ms))) i.OtherSilent = true;
                }
            }
            // behind a VPN: only the VPN's own server, and only while the routing table sends it out of the physical adapter - every other
            // address would go through the tunnel, or leak around it
            // without one: the app's other public address, asked only while the first one is silent (and once after connecting, to know that it answers - 3 tries)
            bool server = vpnServer != null; var second = server ? (target == null ? null : vpnServer) : target == null || i.VpnOn || act == null ? null : !target.Equals(PublicPick.V4Ip) && v4 ? PublicPick.V4Ip : !target.Equals(PublicPick.V6Ip) && v6 && act.Addresses.Any(PublicPick.GlobalV6) ? PublicPick.V6Ip : null;
            lock (confirmGate)
            {
                var forKey = second == null ? null : i.Key + "|" + second;
                if (forKey != secondFor) { secondFor = forKey; secondAnswers = false; tries = 0; confirmAt = confirmOkAt = confirmLostAt = DateTime.MinValue; }
                if (server) { i.ServerOk = serverOk; i.ServerLost = serverLost; }
                serverOk = serverLost = 0;
                if (!server && i.MainLost > 0 && i.MainOk == 0)
                {
                    if (Within(utc, confirmOkAt, 6)) i.OtherOk = true;
                    else if (secondAnswers && Within(utc, confirmLostAt, 12)) i.OtherSilent = true;
                }
            }
            Outages.Step(i);
            if (second == null || !i.On) return;
            bool silent = i.MainLost > 0 && Outages.Silent; double every = silent ? (Outages.Current != null ? 5 : 2) : 60;
            string mine;
            lock (confirmGate)
            {
                if (confirmBusy || (!silent && (secondAnswers || tries >= 3 || i.MainOk == 0)) || Within(utc, confirmAt, every - 0.5)) return;
                confirmBusy = true; confirmAt = utc; if (!silent) tries++; mine = secondFor;
            }
            Action ask = () =>
            {
                bool ok = false;
                if (server && (ph == null || Net.PublicIndex(second) != ph.Index)) { lock (confirmGate) confirmBusy = false; return; }   // its own way out is gone: not pinged
                try { ok = Pinger.Send(second, 64, Pings.TimeoutMs, null).Status == PingStatus.Ok; } catch { }
                lock (confirmGate)
                {
                    confirmBusy = false; if (mine != secondFor) return;
                    if (server) { if (ok) { secondAnswers = true; if (silent) serverOk++; } else if (silent && secondAnswers) serverLost++; return; }
                    var at = Now().ToUniversalTime();
                    if (ok) { secondAnswers = true; if (silent) confirmOkAt = at; confirmLostAt = DateTime.MinValue; } else if (silent) { confirmLostAt = at; confirmOkAt = DateTime.MinValue; }
                }
            };
            if (Pings.Threads) ThreadPool.QueueUserWorkItem(_ => ask()); else ask();   // the app never waits for it; tests run it in line
        }
        static bool Within(DateTime now, DateTime at, double seconds) { var d = (now - at).TotalSeconds; return at != DateTime.MinValue && d >= 0 && d <= seconds; }
        static bool OnInternet(IPAddress a) { return a != null && (Addr.IsPublic(a) || Addr.IsCgnat(a)); }

        // 1.2: the running game's session gets this second's pings to its server - or, when no server was found or it ignores ping,
        // to the public target (the session remembers which). Nothing is recorded when "Keep a ping history per game" is off.
        void RecordGame(DateTime utc)
        {
            List<PingSample> gs, pub;
            lock (gameSamples) { gs = gameSamples.ToList(); pub = publicSamples.ToList(); gameSamples.Clear(); publicSamples.Clear(); }
            var key = GameKey;
            if (key == null || !S.KeepGameHistory) { GameBook.End(utc); return; }
            var g = Pings.Get(TargetKeys.Game);
            bool server = g != null && !g.NoReply && S.CustomTarget == null;
            GameBook.Second(utc, key, GameName, server ? SessionTargets.Server : SessionTargets.Public, server ? gs : pub);
        }

        // every 5 seconds: Wi-Fi details, Hallow VPN / Torrents, the game
        void Slow()
        {
            var ph = Physical;
            try { Wifi = ph != null && ph.Kind == Kinds.WiFi ? Net.Wifi(ph, S.ShowNetworkName) : null; } catch { Wifi = null; }
            try { Vpn = VpnSource() ?? new VpnState(); } catch { }
            try { Torrents = TorrentsSource() ?? new TorrentsState(); } catch { }
            if (Vpn.Connected != vpnWas) { Alerts.Raise(EventKinds.Vpn, Vpn.Connected ? "Hallow VPN connected" + (Vpn.Tunnel != null ? " (" + Vpn.Tunnel + ")" : "") + "." : "Hallow VPN disconnected.", false, Gaming); vpnWas = Vpn.Connected; }
            try { Games.Poll(); } catch { }
            GameKey = Games.Current; GameName = Games.CurrentName;
            try { FullScreen = FullScreenNow(); } catch { FullScreen = false; }
            if (Gaming && !wasGaming) { if (GameKey != null) Alerts.Raise(EventKinds.Game, GameName + " started.", false, true); bigRaised.Clear(); }
            if (!Gaming && wasGaming) { Alerts.Raise(EventKinds.Game, (lastGameName ?? "The full-screen app") + " ended.", false, false); Alerts.GameEnded(lastGameName); GameTarget = null; GameTargets = new List<GameTarget>(); UdpGuess.Reset(); }
            if (Gaming) lastGameName = GameName ?? lastGameName;
            if (!Gaming) lastGameName = null;
            wasGaming = Gaming;
        }

        // ================================================================ ping targets
        // the address you set (or 1.1.1.1) - and the one pinged: 1.5 swaps the default 1.1.1.1 for the IPv6 target on IPv6-only networks
        public IPAddress ConfiguredPublic { get { IPAddress ip; return S.PublicOn && IPAddress.TryParse(S.PublicTarget ?? "", out ip) ? ip : null; } }
        public IPAddress PublicIp { get { return S.PublicOn ? PublicPick.Target(S.PublicTarget, S.PublicAutoV6, V6Choice) : null; } }
        public bool PublicIsAutoV6 { get { var p = PublicIp; return p != null && p.Equals(PublicPick.V6Ip) && !p.Equals(ConfiguredPublic); } }
        public IPAddress RouterIp { get { var p = Physical; return p == null ? null : p.Gateway4; } }
        public IPAddress DnsIp
        {
            get
            {
                var a = Active; if (a == null || !S.PingDns) return null;
                var d = a.Dns.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork && !Addr.IsLoopback(x));
                return d;
            }
        }
        public IPAddress GameIp
        {
            get
            {
                IPAddress ip;
                if (S.CustomTarget != null && IPAddress.TryParse(S.CustomTarget, out ip)) return ip;
                var g = GameTarget; return S.PingGame && g != null ? g.Ip : null;
            }
        }
        public void UpdateTargets()
        {
            Pings.SpikeMs = S.SpikeMs;
            var r = RouterIp; Pings.Set(TargetKeys.Router, "Your router", r, null);
            var d = DnsIp; Pings.Set(TargetKeys.Dns, d != null && r != null && d.Equals(r) ? "Your DNS (your router)" : "Your DNS server", d, null);
            var p = PublicIp; Pings.Set(TargetKeys.Public, "Public target", p, null);
            var g = GameIp; var custom = S.CustomTarget != null;
            Pings.Set(TargetKeys.Game, custom ? "Your pick" : (GameName ?? "The game") + "'s server", g, custom ? "you" : GameTarget == null ? null : GameTarget.How);
        }
        // the target alerts and the history follow: the game's server (when it answers), else the public target, else the router
        public string MainKey
        {
            get
            {
                var g = Pings.Get(TargetKeys.Game); if (g != null && !g.NoReply) return TargetKeys.Game;
                if (Pings.Get(TargetKeys.Public) != null) return TargetKeys.Public;
                return TargetKeys.Router;
            }
        }
        public PingSeries Main { get { return Pings.Get(MainKey); } }

        // ================================================================ apps
        public Tuple<string, string> NameOf(int pid)
        {
            lock (names)
            {
                Tuple<string, string> t;
                if (names.TryGetValue(pid, out t)) return t;
                string path = null, n = null; try { n = Net.ProcessName(pid, out path); } catch { }
                t = Tuple.Create(n, path); names[pid] = t; return t;
            }
        }
        public void RefreshApps()
        {
            List<TcpConn> tcp; List<UdpEp> udp;
            try { tcp = Net.Tcp(); } catch { tcp = new List<TcpConn>(); }
            try { udp = Net.Udp(); } catch { udp = new List<UdpEp>(); }
            var pids = new HashSet<int>(tcp.Select(c => c.Pid).Concat(udp.Select(u => u.Pid)));
            lock (names) foreach (var gone in names.Keys.Where(k => !pids.Contains(k)).ToList()) if (names.Count > 400) names.Remove(gone);
            var frame = Helper.Fresh ? Helper.Last : null;
            Dictionary<int, long[]> totals = null;
            if (Helper.State == HelperStates.On) lock (Helper.Totals) totals = Helper.Totals.ToDictionary(k => k.Key, v => (long[])v.Value.Clone());
            else totals = EStatsTotals(tcp);
            var key = GameKey;
            if (key == null) UdpGuess.Reset();
            var rows = AppBook.Build(tcp, udp, NameOf, frame, totals, k => key != null && k == key);
            AppsNow = rows; AppsAt = Now();
            // the game's server
            if (key != null)
            {
                var gp = new HashSet<int>(rows.Where(r => r.IsGame).SelectMany(r => r.Pids)); if (Games.CurrentPid > 0) gp.Add(Games.CurrentPid);
                List<FlowBytes> flows = null;
                if (Helper.State == HelperStates.On) lock (recentFlows) flows = recentFlows.SelectMany(x => x.Item2).ToList();
                var list = AppBook.GameTargets(gp, tcp, flows);
                // 1.3: without the helper's UDP view, a guess from when the game opened its match socket (UDP + TCP tables only)
                list = UdpWatch.Merge(list, UdpGuess.Update(Now(), key, gp, udp, tcp));
                GameTargets = list;
                var cur = GameTarget;
                // keep the current target while it's still among the candidates and no better kind (UDP over TCP over web) turned up
                // (1.3: compared with how the current address is found NOW - e.g. "udp" no longer once the helper is off)
                var best = list.FirstOrDefault();
                var still = cur == null ? null : list.FirstOrDefault(x => x.Ip.Equals(cur.Ip));
                if (best == null) GameTarget = null;
                else if (still == null || Rank(best.How) > Rank(still.How)) GameTarget = best;
                else GameTarget = still;
            }
        }
        static int Rank(string how) { return how == "udp" ? 4 : how == "match" ? 3 : how == "tcp" ? 2 : how == "web" ? 1 : 0; }
        // without the helper: TCP bytes per process from extended statistics - only when collection is already on (checked every 5 min)
        Dictionary<int, long[]> EStatsTotals(List<TcpConn> tcp)
        {
            if (!EStatsOn && (Now() - estatsChecked).TotalMinutes < 5) return null;
            estatsChecked = Now();
            var r = new Dictionary<int, long[]>(); bool any = false; int tried = 0;
            foreach (var c in tcp.Where(x => x.Established && x.Local != null && x.Local.AddressFamily == AddressFamily.InterNetwork))
            {
                if (!EStatsOn && tried++ >= 20) break;
                ulong i, o;
                if (!Net.TcpBytes(c, out i, out o)) continue;
                any = true; long[] t; if (!r.TryGetValue(c.Pid, out t)) { t = new long[2]; r[c.Pid] = t; } t[0] += (long)i; t[1] += (long)o;
            }
            EStatsOn = any;
            return any ? r : null;
        }

        // ================================================================ alerts
        void CheckAlerts(DateTime now)
        {
            var main = Main; bool gaming = Gaming;
            if (main != null)
            {
                var at = main.LastSpikeAt;
                if (at.HasValue && at != lastSpikeSeen)
                {
                    lastSpikeSeen = at;
                    if ((now - lastSpikeEvent).TotalSeconds >= 10)
                    {
                        lastSpikeEvent = now;
                        var text = double.IsNaN(main.LastSpikeMs) ? "3 pings in a row lost to " + Lower(main.Label) + "."
                            : "Ping spike: " + Classifier.Ms(main.LastSpikeMs) + " to " + Lower(main.Label) + " (usually " + Classifier.Ms(main.LastSpikeUsual) + ").";
                        Alerts.Raise(EventKinds.Spike, text, gaming, gaming);   // a toast only as part of the after-game summary
                    }
                }
                var st = main.Stats(30, now);
                if (!inLoss && st.Sent >= 20 && st.LossPct >= 5 && !main.NoReply)
                {
                    inLoss = true;
                    Alerts.Raise(EventKinds.Loss, "Losing " + Classifier.Pct(st.LossPct) + " of pings to " + Lower(main.Label) + ".", true, gaming);
                }
                else if (inLoss && st.Sent >= 20 && st.LossPct < 2) inLoss = false;
            }
            // something started a big download while you're gaming
            if (gaming)
            {
                double lim = S.BigDownloadKBps;
                var f = Helper.Fresh ? Helper.Last : null;
                if (f != null)
                {
                    var byApp = new Dictionary<string, double>();
                    foreach (var p in f.Procs) { var n = NameOf(p.Pid); var k = n == null || n.Item1 == null ? "pid " + p.Pid : n.Item1; double v; byApp.TryGetValue(k, out v); byApp[k] = v + p.In / f.Seconds / 1024; }
                    foreach (var kv in byApp)
                    {
                        if (GameKey != null && kv.Key.ToLowerInvariant() == GameKey) continue;
                        int run; appBigRun.TryGetValue(kv.Key, out run); run = kv.Value >= lim ? run + 1 : 0; appBigRun[kv.Key] = run;
                        if (run == 5 && bigRaised.Add(kv.Key))
                        {
                            var n = AppNames.Pretty(kv.Key, NameOfKey(kv.Key));
                            Alerts.Raise(EventKinds.Download, n + " started a big download (" + Speed(kv.Value) + ") while you're gaming.", true, true);
                        }
                    }
                }
                else
                {
                    var d = Rates.ActiveDownKBps;
                    bigRun = d >= lim ? bigRun + 1 : 0;
                    if (bigRun == 5 && (now - lastAdapterBig).TotalMinutes >= 2)
                    {
                        lastAdapterBig = now;
                        Alerts.Raise(EventKinds.Download, "Download traffic jumped to " + Speed(d) + " while you're gaming (switch on per-app bandwidth in Settings to see which app).", true, true);
                    }
                }
            }
            else { bigRun = 0; appBigRun.Clear(); }
        }
        string NameOfKey(string name) { lock (names) { var t = names.Values.FirstOrDefault(x => x.Item1 == name); return t == null ? null : t.Item2; } }
        static string Lower(string label) { if (string.IsNullOrEmpty(label)) return "the target"; return label.StartsWith("Your") ? "y" + label.Substring(1) : label.StartsWith("The ") ? "t" + label.Substring(1) : label.StartsWith("Public target") ? "the p" + label.Substring(1) : label; }
        public static string Speed(double kbps)
        {
            var inv = CultureInfo.InvariantCulture;
            if (double.IsNaN(kbps)) return "-";
            if (kbps >= 1024) return (kbps / 1024).ToString(kbps >= 10240 ? "0" : "0.0", inv) + " MB/s";
            return Math.Round(kbps).ToString(inv) + " KB/s";
        }
        public static string Bytes(double b)
        {
            var inv = CultureInfo.InvariantCulture;
            if (b >= 1024.0 * 1024 * 1024) return (b / (1024.0 * 1024 * 1024)).ToString("0.0", inv) + " GB";
            if (b >= 1024.0 * 1024) return (b / (1024.0 * 1024)).ToString(b >= 100.0 * 1024 * 1024 ? "0" : "0.0", inv) + " MB";
            if (b >= 1024) return Math.Round(b / 1024).ToString(inv) + " KB";
            return Math.Round(b).ToString(inv) + " B";
        }

        // ================================================================ diagnosis
        public bool StartDiagnosis(bool sync = false)
        {
            if (Diagnosing || LoadChecking) return false;
            var vpn = Vpn.Connected || (Active != null && Active.Kind == Kinds.Vpn);
            var ph = Physical;
            var d = new DiagnosisRun
            {
                Pinger = Pinger, Now = () => Now(), Gateway = RouterIp, PublicTarget = PublicIp, GameTarget = GameIp, WiFi = ph != null && ph.Kind == Kinds.WiFi,
                VpnOn = vpn, OutsideSource = vpn && ph != null && ph.Kind != Kinds.Vpn ? ph.Address4 : null, PublicLabel = PublicIp == null ? "public target" : PublicIp.ToString(), GameName = GameName
            };
            Diag = d;
            Action run = () =>
            {
                try { d.Run(); } catch { d.Result = new Verdict { Kind = VerdictKinds.Unknown, Title = "The check stopped", Text = "Something went wrong during the check. Try again." }; d.Progress = 100; }
                LastVerdict = d.Result;
                Alerts.Raise(EventKinds.Diag, "Check: " + d.Result.Title + ".", false, Gaming);
            };
            if (sync) run(); else new Thread(() => run()) { IsBackground = true, Name = "diagnose" }.Start();
            return true;
        }

        // ================================================================ 1.4: check under load (the user's own download - never one of ours)
        // Idle readings: the last 20 quiet seconds (under 200 KB/s received every second) of the always-on router / public pings from
        // the last 5 minutes, when both have at least 15 readings there; otherwise the run measures 20 seconds idle first.
        // 1.5: the upload check (the user's own upload - the send counter) - the same idea; its quiet window is quiet both ways
        public bool StartLoadCheck(bool sync = false) { return StartLoad(false, sync); }
        public bool StartUploadCheck(bool sync = false) { return StartLoad(true, sync); }
        public bool StartLoad(bool upload, bool sync)
        {
            if (LoadChecking || Diagnosing) return false;
            var ph = Physical; var now = Now();
            var run = new LoadCheckRun { Pinger = Pinger, Traffic = Traffic, Now = () => Now(), Router = RouterIp, Public = PublicIp, PublicLabel = PublicIp == null ? "public target" : PublicIp.ToString(),
                WiFi = ph != null && ph.Kind == Kinds.WiFi, Fast = FastLoad, Upload = upload };
            var end = upload ? IdleWindow.Find(IdleWindow.Both(Rates.ActiveDown.ToArray(), Rates.ActiveUp.ToArray(), LoadGrades.QuietKBps, LoadGrades.QuietUpKBps), now, run.IdleSeconds, 1)
                : IdleWindow.Find(Rates.ActiveDown.ToArray(), now, run.IdleSeconds, LoadGrades.QuietKBps);
            if (end.HasValue)
            {
                var r = Pings.Get(TargetKeys.Router); var p = Pings.Get(TargetKeys.Public);
                var rl = r == null || run.Router == null ? null : IdleWindow.Take(r.Samples(600, now), end.Value, run.IdleSeconds);
                var pl = p == null || run.Public == null ? null : IdleWindow.Take(p.Samples(600, now), end.Value, run.IdleSeconds);
                bool okR = run.Router == null || (rl != null && rl.Count >= 15), okP = run.Public == null || (pl != null && pl.Count >= 15);
                if (okR && okP && (run.Router != null || run.Public != null)) { run.ReuseRouter = rl; run.ReusePublic = pl; }
            }
            Load = run;
            Action go = () =>
            {
                try { run.Run(); } catch { run.Result = new LoadResult { Title = "The check stopped", Text = "Something went wrong during the check. Try again.", When = Now(), Upload = upload }; run.Progress = 100; }
                if (upload) LastUpload = run.Result; else LastLoad = run.Result;
                lock (LoadHistory) { LoadHistory.Add(run.Result); if (LoadHistory.Count > 10) LoadHistory.RemoveAt(0); }
                Alerts.Raise(EventKinds.Diag, "Check under load" + (upload ? " (upload)" : "") + ": " + (run.Result.Grade == null ? run.Result.Title : LoadClassifier.Short(run.Result)) + ".", false, Gaming);
                if (LoadBook.Add(run.Result)) { var f = LoadFinished; if (f != null) try { f(run.Result); } catch { } }
            };
            if (sync) go(); else new Thread(() => go()) { IsBackground = true, Name = "load check" }.Start();
            return true;
        }
        public List<LoadResult> LoadList() { lock (LoadHistory) return LoadHistory.ToList(); }

        // ================================================================ status (numbers only - never an address, Wi-Fi name or app name)
        public Dictionary<string, object> StatusNumbers()
        {
            var m = Main; var st = m == null ? new PingStats() : m.Stats(60, Now());
            var today = Now().Date; var going = Outages.Current; if (going != null && going.Behind) going = null; var o = Outages.Summary(7, Now().ToUniversalTime());
            return new Dictionary<string, object> {
                { "pingMs", R(st.P50) }, { "pingP95Ms", R(st.P95) }, { "jitterMs", R(st.Jitter) }, { "lossPct", R(st.LossPct) },
                { "downKBps", Math.Round(Rates.ActiveDownKBps, 1) }, { "upKBps", Math.Round(Rates.ActiveUpKBps, 1) },
                { "pingTarget", m == null ? null : m.Key }, { "gameTarget", Pings.Get(TargetKeys.Game) != null }, { "gaming", Gaming },
                { "helper", Helper.State == HelperStates.On }, { "helperState", Helper.State }, { "adapter", Active == null ? "none" : Active.Kind },
                { "wifiSignalPct", Wifi != null && Wifi.Connected && Wifi.Hidden == null ? (object)Wifi.SignalPct : null },
                { "vpn", Vpn.Connected }, { "diagnosing", Diagnosing }, { "verdict", LastVerdict == null ? null : LastVerdict.Kind },
                { "alertsToday", Alerts.List().Count(e => e.T.Date == today && (e.Kind == EventKinds.Spike || e.Kind == EventKinds.Loss || e.Kind == EventKinds.Download)) },
                // 1.6: the outage log, the last 7 days (always numbers; outages = confirmed ones, silence behind a VPN is counted apart)
                { "outages7d", o.Outages.Count }, { "outageSeconds7d", (long)Math.Round(o.DownTotal) }, { "watchedSeconds7d", (long)Math.Round(o.Watched) }, { "vpnSilences7d", o.Behind.Count }, { "outageNowSeconds", going == null ? 0L : (long)Math.Round(going.Seconds) },
            };
        }
        static object R(double v) { return double.IsNaN(v) ? null : (object)Math.Round(v, 1); }

        public void Dispose() { Pings.Dispose(); Helper.Dispose(); }
    }

    public static class AppNames
    {
        public static string Pretty(string name, string path) { return GameWatcher.Friendly(path, name); }
    }
}
