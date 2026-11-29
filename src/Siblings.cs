// Hallow Net - what Hallow VPN and Hallow Torrents say about themselves, read from their status.json (read only; nothing is sent to
// them, they're never started). Hallow VPN: %APPDATA%\HallowVPN\status.json ("running", "connected", "protocol", "server", "updated");
// its adapters are named "Hallow VPN" (IKEv2) and "HallowNordLynx" (WireGuard). Hallow Torrents: %APPDATA%\HallowTorrents\status.json
// ("running", "downKBps", "upKBps"). A file older than 2 minutes, or "running": false, counts as not running.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace HallowNet
{
    public class VpnState
    {
        public bool Running, Connected, Connecting; public string Protocol, Server;
        // 1.1.1: the protocol in Hallow's own words for screens and the timeline (status.json's "protocol" itself is unchanged)
        public string Tunnel { get { return TunnelWord(Protocol); } }
        public static string TunnelWord(string p)
        {
            if (string.IsNullOrEmpty(p)) return null;
            var l = p.ToLowerInvariant();
            if (l.Contains("nordlynx") || l.Contains("wireguard")) return "fast tunnel";
            if (l.Contains("ikev2") || l.Contains("openvpn")) return "compatible tunnel";
            return "secure tunnel";
        }
    }
    public class TorrentsState { public bool Running; public double DownKBps, UpKBps; public int Active; }

    public static class Siblings
    {
        public static Func<DateTime> Now = () => DateTime.Now;
        static Dictionary<string, object> Read(string folder)
        {
            try
            {
                var f = Path.Combine(Paths.Sibling(folder), "status.json");
                if (!File.Exists(f)) return null;
                string text; using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(s)) text = r.ReadToEnd();
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
                if (d == null) return null;
                object u; DateTime t;
                if (d.TryGetValue("updated", out u) && u is string && DateTime.TryParse((string)u, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out t) && (Now() - t).TotalMinutes > 2) return null;
                object run; if (d.TryGetValue("running", out run) && run is bool && !(bool)run) return null;
                return d;
            }
            catch { return null; }
        }
        static bool B(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
        static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v as string : null; }
        static double N(Dictionary<string, object> d, string k) { object v; if (!d.TryGetValue(k, out v) || v == null) return 0; try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return 0; } }

        public static VpnState Vpn()
        {
            var d = Read("HallowVPN"); if (d == null) return new VpnState();
            return new VpnState { Running = true, Connected = B(d, "connected"), Connecting = B(d, "connecting"), Protocol = S(d, "protocol"), Server = S(d, "server") };
        }
        public static TorrentsState Torrents()
        {
            var d = Read("HallowTorrents"); if (d == null) return new TorrentsState();
            return new TorrentsState { Running = true, DownKBps = N(d, "downKBps"), UpKBps = N(d, "upKBps"), Active = (int)N(d, "active") };
        }
    }
}
