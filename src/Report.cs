// Hallow Net 1.2 - "Share a connection report": a plain-text summary you can paste into a support chat, a Discord channel or a
// forum post - your connection type and Wi-Fi quality, ping / jitter / loss right now, the last check, the last 24 hours and the
// ping history per game. Built for sharing, so it never contains an IP address, a Wi-Fi network name (SSID) or access point (BSSID /
// MAC), your Windows user name, your PC's name or a folder path: it's written without them, and a last pass scrubs anything that
// looks like one anyway. You see the whole text before you save or copy it; nothing is sent anywhere.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HallowNet
{
    public static class ConnectionReport
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static Func<string> Os = () => "Windows build " + Environment.OSVersion.Version.Build.ToString(Inv);   // no registry, no names

        public static string Build(Engine e, NetSettings s, DateTime now)
        {
            var sb = new StringBuilder();
            Action<string> line = t => sb.Append(t).Append('\n');
            line("HALLOW NET CONNECTION REPORT");
            line("Made " + now.ToString("yyyy-MM-dd HH:mm", Inv) + " with Hallow Net " + Program.Version + " on " + Os() + ".");
            line("No IP addresses, Wi-Fi network names, user names or PC names are in this report.");
            line("");

            // ---- the connection
            line("CONNECTION");
            var act = e.Active; var ph = e.Physical;
            if (act == null) line("  Facing the internet: nothing - no adapter has a route to the internet");
            else line("  Facing the internet: " + act.KindWord + (act.SpeedBps > 0 && act.Kind != Kinds.Vpn ? ", " + Mbps(act.SpeedBps) + " link" : ""));
            if (act != null && act.Kind == Kinds.Vpn && ph != null && ph != act) line("  Underneath: " + ph.KindWord + (ph.SpeedBps > 0 ? ", " + Mbps(ph.SpeedBps) + " link" : ""));
            var w = e.Wifi;
            if (ph != null && ph.Kind == Kinds.WiFi)
            {
                if (w == null || w.Hidden != null || !w.Connected) line("  Wi-Fi: connected (Windows didn't share the details)");
                else
                {
                    var parts = new List<string> { "signal " + w.SignalPct + "%" + (w.Rssi < 0 ? " (" + w.Rssi + " dBm)" : "") };
                    if (w.Band != null) parts.Add(w.Band); if (w.Channel > 0) parts.Add("channel " + w.Channel);
                    if (w.Phy != null) parts.Add(w.Phy);
                    if (w.RxMbps > 0) parts.Add("link " + Math.Round(w.RxMbps).ToString(Inv) + " / " + Math.Round(w.TxMbps).ToString(Inv) + " Mbps");
                    line("  Wi-Fi: " + string.Join(", ", parts));
                }
            }
            line("  VPN: " + (e.Vpn.Connected ? "Hallow VPN connected" + (e.Vpn.Tunnel != null ? " (" + e.Vpn.Tunnel + ")" : "") : act != null && act.Kind == Kinds.Vpn ? "a VPN is connected" : "off"));
            line("  Right now: " + Engine.Speed(e.Rates.ActiveDownKBps) + " down, " + Engine.Speed(e.Rates.ActiveUpKBps) + " up");
            if (e.Gaming) line("  Gaming: " + (e.GameName ?? "a full-screen app") + " is running");
            line("");

            // ---- ping now
            line("PING (LAST 5 MINUTES)");
            var order = new[] { TargetKeys.Game, TargetKeys.Public, TargetKeys.Router, TargetKeys.Dns };
            var list = e.Pings.List().OrderBy(x => Array.IndexOf(order, x.Key)).ToList();
            if (list.Count == 0) line("  Nothing to ping - no connection.");
            foreach (var p in list)
            {
                var name = p.Key == TargetKeys.Game ? (s.CustomTarget != null ? "An address I picked" : (e.GameName ?? "The game") + "'s server") : p.Key == TargetKeys.Public ? "A public server on the internet" : p.Key == TargetKeys.Router ? "My router" : "My DNS server";
                if (p.NoReply) { line("  " + name + ": doesn't answer ping"); continue; }
                var st = p.Stats(300, now);
                if (!st.Replied) { line("  " + name + ": no replies yet"); continue; }
                line("  " + name + ": typical " + Classifier.Ms(st.P50) + ", p95 " + Classifier.Ms(st.P95) + ", jitter " + Classifier.Ms(st.Jitter) + ", loss " + Classifier.Pct(st.LossPct) + ", " + st.Spikes + (st.Spikes == 1 ? " spike" : " spikes"));
            }
            line("");

            // ---- the last check
            var v = e.LastVerdict;
            if (v != null)
            {
                line("LAST CHECK" + (v.When.Year > 2000 ? " (" + v.When.ToString("yyyy-MM-dd HH:mm", Inv) + ")" : ""));
                line("  " + v.Title);
                line("  " + v.Text);
                foreach (var l in v.Lines) line("  - " + l);
                if (v.VpnNote != null) line("  " + v.VpnNote);
                line("");
            }

            // ---- the last 24 hours
            var mins = e.History.List();
            var valid = mins.Where(x => !double.IsNaN(x.PingP95)).ToList();
            line("LAST 24 HOURS");
            if (valid.Count == 0) line("  No history yet.");
            else
            {
                var worst = valid.OrderByDescending(x => x.PingP95).First();
                line("  Ping (p95 per minute): typical " + Classifier.Ms(PingStats.Percentile(valid.Select(x => x.PingP95).OrderBy(x => x).ToList(), 50)) + ", worst " + Classifier.Ms(worst.PingP95) + " at " + worst.Local.ToString("HH:mm", Inv));
                line("  Minutes with packet loss of 2% or more: " + mins.Count(x => !double.IsNaN(x.LossPct) && x.LossPct >= 2) + " of " + mins.Count);
                line("  Average download / upload: " + Engine.Speed(mins.Average(x => x.DownKBps)) + " / " + Engine.Speed(mins.Average(x => x.UpKBps)));
            }
            var ev = e.Alerts.List().Where(x => (now - x.T).TotalHours <= 24).ToList();
            line("  Timeline: " + Count(ev, EventKinds.Spike, "ping spike") + ", " + Count(ev, EventKinds.Loss, "packet loss alert") + ", " + Count(ev, EventKinds.Download, "big download while gaming") + ", " + Count(ev, EventKinds.Offline, "connection drop or return") + ", " + Count(ev, EventKinds.Switch, "network change"));
            line("");

            // ---- games
            var games = e.GameBook.Summaries();
            line("PING PER GAME");
            if (games.Count == 0) line("  No games recorded yet.");
            foreach (var g in games.Take(10))
            {
                var t = "  " + g.Name + ": " + g.Sessions + (g.Sessions == 1 ? " session" : " sessions") + " (" + GameHistoryBook.Duration(g.PlayMinutes) + "), average " + Classifier.Ms(g.AvgMs) + ", typical p95 " + Classifier.Ms(g.P95) + ", loss " + Classifier.Pct(g.LossPct);
                if (g.Worst != null) t += ", worst session " + g.Worst.LocalStart.ToString("yyyy-MM-dd HH:mm", Inv) + " (p95 " + Classifier.Ms(g.Worst.P95) + ")";
                line(t);
                var byHour = GameHistoryBook.ByHour(e.GameBook.Of(g.Key), d => d.ToLocalTime()); double avg;
                var hrs = GameHistoryBook.WorstHours(byHour, out avg);
                if (hrs != null) line("    worst time of day: " + hrs + " (p95 " + Classifier.Ms(avg) + ")");
            }
            line("");
            line("Measured on this PC by Hallow Net. Nothing was sent anywhere to make this report.");
            return Scrub(sb.ToString(), Secrets(e, s));
        }
        static string Count(List<TimelineEvent> ev, string kind, string word) { var n = ev.Count(x => x.Kind == kind); return n + " " + (word.EndsWith(" return") && n != 1 ? "connection drops or returns" : word) + (n == 1 || word.EndsWith(" return") ? "" : "s"); }
        static string Mbps(long bps) { return bps >= 1000000000 ? (bps / 1e9).ToString(bps % 1000000000 == 0 ? "0" : "0.#", Inv) + " Gbps" : Math.Round(bps / 1e6).ToString(Inv) + " Mbps"; }

        // what must never be in the report even if a name or message happened to carry it
        public static List<string> Secrets(Engine e, NetSettings s)
        {
            var l = new List<string>();
            try { l.Add(Environment.UserName); } catch { }
            try { l.Add(Environment.MachineName); } catch { }
            try { l.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); } catch { }
            try { l.Add(Environment.UserDomainName); } catch { }
            var w = e.Wifi; if (w != null) { l.Add(w.Ssid); }
            return l.Where(x => !string.IsNullOrWhiteSpace(x) && x.Trim().Length >= 3).Select(x => x.Trim()).Distinct().OrderByDescending(x => x.Length).ToList();
        }
        static readonly Regex Ip4 = new Regex(@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])");
        static readonly Regex Ip6 = new Regex(@"(?<![\w:])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}(?:%\w+)?(?![\w:])");
        static readonly Regex Mac = new Regex(@"(?<![0-9A-Fa-f])(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}(?![0-9A-Fa-f])");
        static readonly Regex Email = new Regex(@"[\w.+-]+@[\w-]+\.[\w.-]+");
        static readonly Regex UserPath = new Regex(@"[A-Za-z]:\\Users\\[^\\\s]+", RegexOptions.IgnoreCase);
        // the last pass: addresses, MACs, e-mail addresses, user folders, and the names above - whole words, any case
        public static string Scrub(string text, IEnumerable<string> secrets)
        {
            var t = text ?? "";
            t = Mac.Replace(t, "[hidden]");
            t = Ip4.Replace(t, "[address]");
            t = Ip6.Replace(t, m => m.Value.Contains("::") || Regex.IsMatch(m.Value, "[A-Fa-f]") || m.Value.Count(ch => ch == ':') >= 3 ? "[address]" : m.Value);
            t = Email.Replace(t, "[hidden]");
            t = UserPath.Replace(t, "[folder]");
            foreach (var sec in secrets ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(sec) || sec.Length < 3) continue;
                t = Regex.Replace(t, @"(?<![\w])" + Regex.Escape(sec) + @"(?![\w])", "[hidden]", RegexOptions.IgnoreCase);
            }
            return t;
        }
        public static string FileName(DateTime now) { return "Hallow Net report " + now.ToString("yyyy-MM-dd HHmm", Inv) + ".txt"; }
    }
}
