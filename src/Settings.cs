// Hallow Net settings: %APPDATA%\HallowNet\settings.json (also status.json and crashes\ there). The 24-hour history is kept in
// %LOCALAPPDATA%\HallowNet\history.csv - local only, never roams, never synced or sent.
// Developer tests: HALLOW_NET_TESTDIR = the data folder AND the history folder; a fake network layer (no packets leave the PC),
// its own pipe and mutex, no tray, no toasts (they go to notice.log), no update check, and the helper never elevates.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace HallowNet
{
    public static class Paths
    {
        static string Env(string n) { var v = Environment.GetEnvironmentVariable(n); return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
        public static string TestDir { get { var t = Env("HALLOW_NET_TESTDIR"); return t == null ? null : Path.GetFullPath(t).TrimEnd('\\'); } }
        public static bool TestMode { get { return TestDir != null; } }
        public static string Dir { get { return TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HallowNet"); } }
        public static string LocalDir { get { return TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HallowNet"); } }
        public static string HistoryFile { get { return Path.Combine(LocalDir, "history.csv"); } }
        public static string GamesFile { get { return Path.Combine(LocalDir, "games.csv"); } }   // 1.2: ping history per game
        public static string AppsFile { get { return Path.Combine(LocalDir, "apps.csv"); } }     // 1.3: per-app history (opt-in)
        public static string LoadFile { get { return Path.Combine(LocalDir, "load.csv"); } }     // 1.5: checks under load (the last 500)
        public static string OutagesFile { get { return Path.Combine(LocalDir, "outages.csv"); } }   // 1.6: the outage log
        // another Hallow app's data folder (its status.json). Test mode: <testdir>\siblings\<folder>
        public static string Sibling(string folder)
        {
            if (TestMode) return Path.Combine(TestDir, "siblings", folder);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), folder);
        }
    }

    public static class AlertModes
    {
        public const string All = "all";            // toasts when not gaming; queued while a game / full-screen app runs
        public const string AfterGames = "after";   // only the summary after a game ends (and nothing outside games)
        public const string None = "none";          // never a toast (the timeline still records)
    }
    public static class HelperModes
    {
        public const string Off = "off";            // no per-app bandwidth (connections per app only)
        public const string Session = "session";    // you click "Turn on": one UAC prompt, the helper runs until Hallow Net closes
        public const string AtStart = "start";      // also asks (UAC) each time Hallow Net starts - never while a game runs
    }

    [DataContract]
    public class NetSettings
    {
        public static bool Frozen;   // --snap: never saved
        static string FilePath { get { return Path.Combine(Paths.Dir, "settings.json"); } }

        // ---- ping
        [DataMember] public bool PublicOn = true;               // the public target (off = only router / DNS / game)
        [DataMember] public string PublicTarget = "1.1.1.1";    // an IP address (no names: nothing is looked up)
        [DataMember] public bool PublicAutoV6 = true;           // 1.5: the default 1.1.1.1 becomes 2606:4700:4700::1111 when the network only has IPv6 (or only CGNAT IPv4)
        [DataMember] public bool PingDns = true;
        [DataMember] public bool PingGame = true;               // the game's server while a game runs (when one can be found)
        [DataMember] public string CustomTarget;                // "Ping this" from an app's detail (an IP) - replaces the automatic game target
        // ---- what's shown
        [DataMember] public bool ShowNetworkName;               // the Wi-Fi network's name (SSID) - hidden unless you tick it
        [DataMember] public bool KeepGameHistory = true;        // 1.2: ping history per game (games.csv, local only)
        [DataMember] public bool KeepAppHistory;                // 1.3: per-app history (apps.csv, local only) - off unless you switch it on (it keeps app names)
        [DataMember] public bool KeepOutages = true;            // 1.6: the outage log (outages.csv, local only - times and numbers)
        // ---- 1.2: upload limits Hallow Net added as Windows QoS policies (ActiveStore - they end when Windows restarts)
        [DataMember] public List<AppLimit> Limits = new List<AppLimit>();
        // ---- alerts
        [DataMember] public string Alerts = AlertModes.All;
        [DataMember] public int SpikeMs = 80;                   // a reply this much above the usual is a spike
        [DataMember] public int BigDownloadKBps = 2048;         // "something started a big download while you're gaming"
        // ---- per-app bandwidth helper
        [DataMember] public string Helper = HelperModes.Off;
        // ---- family
        [DataMember] public bool UseHallowIcon = true;
        [DataMember] public bool UseHallowAccent = true;
        [DataMember] public string Look = HallowNet.Look.Follow;
        [DataMember] public string LastUpdateCheck;
        [DataMember] public string LastCrashShown;
        [DataMember] public bool TrayHintShown;

        [OnDeserializing] void Defaults(StreamingContext c) { PublicOn = true; PublicTarget = "1.1.1.1"; PublicAutoV6 = true; PingDns = true; PingGame = true; Alerts = AlertModes.All; SpikeMs = 80; BigDownloadKBps = 2048; Helper = HelperModes.Off; KeepGameHistory = true; KeepAppHistory = false; KeepOutages = true; UseHallowIcon = true; UseHallowAccent = true; Look = HallowNet.Look.Follow; }

        public void Fix()
        {
            IPAddress ip;
            if (string.IsNullOrWhiteSpace(PublicTarget) || !IPAddress.TryParse(PublicTarget.Trim(), out ip)) PublicTarget = "1.1.1.1"; else PublicTarget = ip.ToString();
            if (CustomTarget != null && !IPAddress.TryParse(CustomTarget.Trim(), out ip)) CustomTarget = null;
            if (Alerts != AlertModes.All && Alerts != AlertModes.AfterGames && Alerts != AlertModes.None) Alerts = AlertModes.All;
            if (Helper != HelperModes.Off && Helper != HelperModes.Session && Helper != HelperModes.AtStart) Helper = HelperModes.Off;
            SpikeMs = Math.Max(20, Math.Min(1000, SpikeMs <= 0 ? 80 : SpikeMs));
            BigDownloadKBps = Math.Max(256, Math.Min(1024 * 1024, BigDownloadKBps <= 0 ? 2048 : BigDownloadKBps));
            Look = HallowNet.Look.Normalize(Look);
            if (Limits == null) Limits = new List<AppLimit>();
            Limits = Limits.Where(l => l != null && QosLimits.Valid(l.Exe) && l.KBps > 0).GroupBy(l => l.Exe.ToLowerInvariant()).Select(g => g.Last()).ToList();
        }

        static DataContractJsonSerializer Ser() { return new DataContractJsonSerializer(typeof(NetSettings), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }); }
        public static NetSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    using (var f = File.OpenRead(FilePath)) { var s = (NetSettings)Ser().ReadObject(f); if (s != null) { s.Fix(); return s; } }
            }
            catch { }
            var d = new NetSettings(); d.Fix(); return d;
        }
        static readonly object saveLock = new object();
        public void Save()
        {
            if (Frozen) return;
            lock (saveLock)
            {
                try
                {
                    Directory.CreateDirectory(Paths.Dir);
                    var tmp = FilePath + ".tmp";
                    using (var f = File.Create(tmp)) Ser().WriteObject(f, this);
                    if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
                }
                catch { }
            }
        }
    }
}
