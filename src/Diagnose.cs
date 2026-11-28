// Hallow Net - "Is it my Wi-Fi, my internet or the game?": one click, 20 seconds. First a tiny traceroute toward the public target
// (TTL-limited pings, 1..8 hops) finds your ISP's first router; then the router, that ISP hop, the public target and the game's server
// are pinged side by side, twice a second, and the classifier says where latency or loss starts - in plain words.
// Honest rules it follows:
//   - routers answer TTL-expired probes on their slow path, so a hop that looks slow or lossy only counts when the hops after it are
//     slow or lossy too (otherwise it's the router deprioritising ping, not your problem)
//   - a target that never answers (many game servers drop ping) is "doesn't answer ping", never "100% loss"
//   - with Hallow VPN connected, the public target is also pinged from the physical adapter's address (outside the tunnel) when the
//     VPN's kill switch allows it; the difference is what the VPN adds. If it can't be measured, it says so.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;

namespace HallowNet
{
    public class HopStats
    {
        public string Key, Label; public IPAddress Ip; public PingStats S = new PingStats(); public bool Measured;
        public bool Answers { get { return Measured && S.Replied; } }
        public static HopStats Of(string key, string label, IPAddress ip, IList<double> ms) { return new HopStats { Key = key, Label = label, Ip = ip, Measured = ms != null && ms.Count > 0, S = PingStats.Compute(ms ?? new double[0]) }; }
    }

    public class DiagInput
    {
        public bool WiFi, VpnOn;
        public HopStats Gateway, IspHop, Public, Game, PublicOutsideVpn, VpnFirstHop;
        public string GameName;
    }

    public static class VerdictKinds { public const string Good = "good", WiFi = "wifi", Home = "home", Isp = "isp", Internet = "internet", Game = "game", Vpn = "vpn", Offline = "offline", Unknown = "unknown"; }

    public class Verdict
    {
        public string Kind = VerdictKinds.Unknown, Title, Text;
        public List<string> Lines = new List<string>();    // one per part of the path, in order
        public double VpnAddsMs = double.NaN;
        public string VpnNote;
        public DateTime When;
    }

    public static class Classifier
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string Ms(double v) { return double.IsNaN(v) ? "-" : v < 10 ? v.ToString("0.0", Inv) + " ms" : Math.Round(v).ToString(Inv) + " ms"; }
        public static string Pct(double v) { return double.IsNaN(v) ? "-" : (v < 1 && v > 0 ? v.ToString("0.0", Inv) : Math.Round(v).ToString(Inv)) + "%"; }
        static double Z(double v) { return double.IsNaN(v) ? 0 : v; }

        // home: the router answers badly. Wi-Fi gets looser limits than a cable.
        public static bool HomeBad(HopStats gw, bool wifi, out string why)
        {
            why = null;
            if (gw == null || !gw.Answers) return false;
            var s = gw.S;
            if (Z(s.LossPct) >= 2) { why = Pct(s.LossPct) + " of pings to your router are lost"; return true; }
            if (s.P95 >= (wifi ? 30 : 10)) { why = "your router takes up to " + Ms(s.P95) + " to answer (it should be a few ms)"; return true; }
            if (s.Jitter >= (wifi ? 8 : 4)) { why = "replies from your router jump around by " + Ms(s.Jitter) + " on average"; return true; }
            return false;
        }

        public static Verdict Classify(DiagInput d)
        {
            var v = new Verdict();
            var gw = d.Gateway; var isp = d.IspHop; var pub = d.Public; var game = d.Game;
            bool any = (gw != null && gw.Answers) || (isp != null && isp.Answers) || (pub != null && pub.Answers) || (game != null && game.Answers);
            Lines(d, v);
            VpnPart(d, v);
            if (!any)
            {
                v.Kind = VerdictKinds.Offline; v.Title = "Nothing answered";
                v.Text = "Not even your router answered. You're probably offline - or Windows' firewall (or another security app) blocks ping. Check that the network icon shows a connection.";
                return v;
            }
            string why;
            // 1. home: the router itself
            if (HomeBad(gw, d.WiFi, out why))
            {
                v.Kind = d.WiFi ? VerdictKinds.WiFi : VerdictKinds.Home;
                v.Title = d.WiFi ? "It's your Wi-Fi" : "It's between your PC and your router";
                v.Text = "The problem starts right at home: " + why + ". Everything after the router inherits it. " +
                    (d.WiFi ? "Move closer to the router, switch to 5 GHz (or 6 GHz), or plug in a cable for gaming." : "Try another cable or router port, and restart the router.");
                return v;
            }
            double gwP95 = gw != null && gw.Answers ? gw.S.P95 : 0, gwLoss = gw != null && gw.Answers ? Z(gw.S.LossPct) : 0;
            double gwJ = gw != null && gw.Answers ? Z(gw.S.Jitter) : 0;
            bool pubOk = pub != null && pub.Answers;
            // 2. your ISP: the first router after yours - only if the problem carries on to the public target
            if (isp != null && isp.Answers && pubOk)
            {
                double addP95 = isp.S.P95 - gwP95, addLoss = Z(isp.S.LossPct) - gwLoss, addJ = Z(isp.S.Jitter) - gwJ;
                bool carriesLatency = pub.S.P95 - gwP95 >= 40;
                bool carriesLoss = Z(pub.S.LossPct) - gwLoss >= 2;
                bool carriesJitter = Z(pub.S.Jitter) - gwJ >= 10;
                if ((addLoss >= 2 && carriesLoss) || (addP95 >= 40 && carriesLatency) || (addJ >= 10 && carriesJitter))
                {
                    v.Kind = VerdictKinds.Isp; v.Title = d.VpnOn ? "It's past the VPN server (the VPN provider's network)" : "It's your internet connection (your ISP)";
                    var what = addLoss >= 2 && carriesLoss ? Pct(isp.S.LossPct) + " of pings are lost" : addP95 >= 40 && carriesLatency ? "replies take up to " + Ms(isp.S.P95) : "replies jump around by " + Ms(isp.S.Jitter);
                    v.Text = d.VpnOn ? "Your home network is fine (your router answers in " + Ms(gwP95) + "), but at the first router after Hallow VPN's server " + what + ", and it carries on to the internet. Try another VPN server, or disconnect the VPN and run the check again to see whether your own line is fine."
                        : "Your home network is fine (your router answers in " + Ms(gwP95) + "), but at your ISP's first router " + what + ", and it carries on to the internet. That's the line or your ISP - restarting the modem helps sometimes; if it keeps happening, tell your ISP (the History page shows when).";
                    return v;
                }
            }
            // 3. beyond the ISP: the public target is bad but the ISP hop wasn't
            if (pubOk)
            {
                double refP95 = isp != null && isp.Answers ? isp.S.P95 : gwP95, refLoss = isp != null && isp.Answers ? Math.Max(Z(isp.S.LossPct), gwLoss) : gwLoss;
                if (Z(pub.S.LossPct) - refLoss >= 3 || pub.S.P95 - refP95 >= 80)
                {
                    v.Kind = VerdictKinds.Internet; v.Title = "It's out on the internet, past your ISP";
                    v.Text = "Your router and your ISP look fine, but the public target (" + pub.Label + ") " + (Z(pub.S.LossPct) - refLoss >= 3 ? "loses " + Pct(pub.S.LossPct) + " of pings" : "takes up to " + Ms(pub.S.P95)) + ". That's further out than you or your ISP can fix - usually it passes.";
                    return v;
                }
            }
            // 4. the game's server
            if (game != null && game.Measured)
            {
                if (!game.Answers)
                {
                    // not a verdict on its own: lots of servers ignore ping
                }
                else
                {
                    double refLoss = pubOk ? Z(pub.S.LossPct) : gwLoss, refJ = pubOk ? Z(pub.S.Jitter) : gwJ;
                    bool lossy = Z(game.S.LossPct) - refLoss >= 2, jittery = Z(game.S.Jitter) - refJ >= 10, spiky = game.S.P95 - game.S.P50 >= 40 && (!pubOk || pub.S.P95 - pub.S.P50 < 20);
                    if (lossy || jittery || spiky)
                    {
                        v.Kind = VerdictKinds.Game; v.Title = "It's the game's server (or the way to it)";
                        var what = lossy ? "loses " + Pct(game.S.LossPct) + " of pings" : jittery ? "jumps around by " + Ms(game.S.Jitter) : "spikes up to " + Ms(game.S.P95) + " (usually " + Ms(game.S.P50) + ")";
                        v.Text = "Your Wi-Fi, your ISP and the internet look fine" + (pubOk ? " (" + pub.Label + ": " + Ms(pub.S.P50) + ", " + Pct(pub.S.LossPct) + " lost)" : "") + ", but " + (d.GameName ?? "the game") + "'s server " + what + ". Nothing on your side will fix that - try another server or region, or try later.";
                        return v;
                    }
                }
            }
            // 5. the VPN adds the most
            if (!double.IsNaN(v.VpnAddsMs) && v.VpnAddsMs >= 25)
            {
                v.Kind = VerdictKinds.Vpn; v.Title = "Everything's fine - the VPN adds " + Ms(v.VpnAddsMs);
                v.Text = "No losses and no spikes, but Hallow VPN adds about " + Ms(v.VpnAddsMs) + " to every trip. For gaming, pick a VPN server close to you or the game's server - or let Hallow VPN pause while you play.";
                return v;
            }
            v.Kind = VerdictKinds.Good; v.Title = "All good right now";
            v.Text = "Your router, your ISP" + (pubOk ? ", the internet" : "") + (game != null && game.Answers ? " and the game's server" : "") + " all answer quickly and steadily. If the game still feels laggy, it may be the game itself (frame rate) or a problem that comes and goes - Hallow Net keeps watching and logs spikes on the Timeline.";
            if (game != null && game.Measured && !game.Answers) v.Text += " (The game's server doesn't answer ping, so it couldn't be checked directly.)";
            return v;
        }

        static void Lines(DiagInput d, Verdict v)
        {
            Action<HopStats, string> line = (h, name) =>
            {
                if (h == null || !h.Measured) return;
                if (!h.Answers) { v.Lines.Add(name + ": doesn't answer ping"); return; }
                v.Lines.Add(name + ": " + Ms(h.S.P50) + " typical, 95% within " + Ms(h.S.P95) + ", jitter " + Ms(h.S.Jitter) + ", " + Pct(h.S.LossPct) + " lost");
            };
            line(d.Gateway, d.WiFi ? "Your router (over Wi-Fi)" : "Your router");
            if (d.VpnOn) line(d.VpnFirstHop, "Hallow VPN's server (first hop in the tunnel)");
            line(d.IspHop, d.VpnOn ? "First router after the VPN server" : "Your ISP's first router");
            line(d.Public, d.Public != null ? "Public target (" + d.Public.Label + ")" : "Public target");
            if (d.VpnOn) line(d.PublicOutsideVpn, "Public target without the VPN");
            line(d.Game, "The game's server");
        }
        static void VpnPart(DiagInput d, Verdict v)
        {
            if (!d.VpnOn) return;
            if (d.PublicOutsideVpn != null && d.PublicOutsideVpn.Answers && d.Public != null && d.Public.Answers)
            {
                v.VpnAddsMs = Math.Max(0, d.Public.S.P50 - d.PublicOutsideVpn.S.P50);
                v.VpnNote = "Hallow VPN adds about " + Ms(v.VpnAddsMs) + " (public target " + Ms(d.Public.S.P50) + " through the tunnel, " + Ms(d.PublicOutsideVpn.S.P50) + " without it).";
            }
            else if (d.VpnFirstHop != null && d.VpnFirstHop.Answers)
                v.VpnNote = "Couldn't ping outside the tunnel (Hallow VPN's kill switch blocks that - it's doing its job), so the VPN's share can't be split out. Its server answers in " + Ms(d.VpnFirstHop.S.P50) + ".";
            else v.VpnNote = "Couldn't measure what the VPN adds: nothing outside the tunnel answered.";
        }
    }

    // the 20-second run
    public class DiagnosisRun
    {
        public IPinger Pinger; public Func<DateTime> Now = () => DateTime.Now;
        public IPAddress Gateway, PublicTarget, GameTarget, OutsideSource; public bool WiFi, VpnOn; public string PublicLabel = "1.1.1.1", GameName;
        public int Seconds = 20, EveryMs = 500, TimeoutMs = 1000;
        public volatile int Progress; public volatile string Step = "";
        public Verdict Result; public IPAddress IspHopIp, VpnHopIp;
        public List<Tuple<int, IPAddress, double>> Hops = new List<Tuple<int, IPAddress, double>>();   // ttl, who answered, ms (the tiny traceroute)
        public bool Fast;   // tests: no sleeping

        // TTL 1..8 toward the public target: the first answer past your router that isn't a home address is your ISP's first router
        public void FindHops()
        {
            Step = "Finding your ISP's first router";
            if (PublicTarget == null) return;
            for (int ttl = 1; ttl <= 8; ttl++)
            {
                PingResult r = PingResult.Lost;
                for (int tries = 0; tries < 2 && r.From == null; tries++) r = Pinger.Send(PublicTarget, ttl, TimeoutMs, null);
                Hops.Add(Tuple.Create(ttl, r.From, r.Ms));
                if (r.From == null) continue;
                if (r.Status == PingStatus.Ok) break;   // reached the target itself
                if (ttl == 1 && VpnOn) { VpnHopIp = r.From; continue; }
                if (r.From.Equals(Gateway) || Addr.IsPrivate(r.From)) continue;
                if (VpnOn && VpnHopIp == null) { VpnHopIp = r.From; continue; }
                IspHopIp = r.From; break;
            }
        }
        public void Run()
        {
            Progress = 0; FindHops(); Progress = 10;
            var targets = new List<Tuple<string, IPAddress, IPAddress>>();   // key, address, source
            if (Gateway != null) targets.Add(Tuple.Create("gw", Gateway, (IPAddress)null));
            if (IspHopIp != null) targets.Add(Tuple.Create("isp", IspHopIp, (IPAddress)null));
            if (VpnOn && VpnHopIp != null) targets.Add(Tuple.Create("vpnhop", VpnHopIp, (IPAddress)null));
            if (PublicTarget != null) targets.Add(Tuple.Create("pub", PublicTarget, (IPAddress)null));
            if (VpnOn && PublicTarget != null && OutsideSource != null) targets.Add(Tuple.Create("pubout", PublicTarget, OutsideSource));
            if (GameTarget != null) targets.Add(Tuple.Create("game", GameTarget, (IPAddress)null));
            var results = targets.ToDictionary(t => t.Item1, t => new List<double>());
            Step = "Pinging " + targets.Count + " places side by side";
            int rounds = Math.Max(1, Seconds * 1000 / EveryMs);
            for (int i = 0; i < rounds; i++)
            {
                var start = DateTime.UtcNow;
                if (Fast) foreach (var t in targets) results[t.Item1].Add(One(t));
                else
                {
                    var ths = targets.Select(t => { var th = new Thread(() => { var v = One(t); lock (results) results[t.Item1].Add(v); }) { IsBackground = true }; th.Start(); return th; }).ToList();
                    foreach (var th in ths) th.Join(TimeoutMs + 500);
                    var rest = EveryMs - (int)(DateTime.UtcNow - start).TotalMilliseconds;
                    if (rest > 0) Thread.Sleep(rest);
                }
                Progress = 10 + 90 * (i + 1) / rounds;
            }
            var d = new DiagInput { WiFi = WiFi, VpnOn = VpnOn, GameName = GameName };
            Func<string, string, IPAddress, HopStats> hop = (k, label, ip) => { List<double> l; return results.TryGetValue(k, out l) ? HopStats.Of(k, label, ip, l) : null; };
            d.Gateway = hop("gw", "your router", Gateway); d.IspHop = hop("isp", VpnOn ? "the first router after the VPN server" : "your ISP's first router", IspHopIp); d.VpnFirstHop = hop("vpnhop", "Hallow VPN's server", VpnHopIp);
            d.Public = hop("pub", PublicLabel, PublicTarget); d.PublicOutsideVpn = hop("pubout", PublicLabel + " without the VPN", PublicTarget); d.Game = hop("game", "the game's server", GameTarget);
            Result = Classifier.Classify(d); Result.When = Now(); Step = "Done"; Progress = 100;
        }
        double One(Tuple<string, IPAddress, IPAddress> t)
        {
            var r = Pinger.Send(t.Item2, 64, TimeoutMs, t.Item3);
            return r.Status == PingStatus.Ok ? r.Ms : double.NaN;
        }
    }
}
