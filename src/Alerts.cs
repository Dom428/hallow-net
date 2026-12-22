// Hallow Net - alerts. Everything goes on the Timeline (kept for 24 hours on this PC). A Windows toast only when it's worth it, and
// NEVER while a game or any full-screen app runs: then alerts wait, and when the game ends you get ONE summary toast instead.
//   "all"    toasts outside games (losing packets, connection dropped, a big download), the summary after a game
//   "after"  only the summary after a game
//   "none"   no toasts at all (the Timeline still records)
// Toasts use the AppUserModelID "Hallow.Net" on Hallow Net's own Start menu shortcut, like Hallow Gear; without it, the tray balloon
// (or Hallow Hub's "notify" when Hub hosts the icon).
// 1.5: the after-game summary toast carries two buttons, "Open Timeline" and "Run the check" (Windows toast <actions>, handled in
// Hallow Net's own process while it runs). The tray balloon / Hub fallback can't carry buttons: clicking it opens the Timeline.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security;
using System.Text;

namespace HallowNet
{
    public static class EventKinds { public const string Spike = "spike", Loss = "loss", Download = "download", Switch = "switch", Vpn = "vpn", Diag = "diagnose", Game = "game", Offline = "offline", Helper = "helper"; }

    public class TimelineEvent
    {
        public DateTime T; public string Kind, Text; public bool DuringGame;
        public string Icon
        {
            get
            {
                switch (Kind)
                {
                    case EventKinds.Spike: return "wave-square"; case EventKinds.Loss: return "triangle-exclamation"; case EventKinds.Download: return "download";
                    case EventKinds.Switch: return "network-wired"; case EventKinds.Vpn: return "shield-halved"; case EventKinds.Diag: return "stethoscope";
                    case EventKinds.Game: return "gamepad"; case EventKinds.Offline: return "ban"; case EventKinds.Helper: return "user-shield";
                }
                return "circle-info";
            }
        }
    }

    public class AlertCenter
    {
        public readonly List<TimelineEvent> Timeline = new List<TimelineEvent>();
        readonly List<TimelineEvent> pending = new List<TimelineEvent>();   // toast-worthy, waiting for the game to end
        readonly Dictionary<string, DateTime> lastToast = new Dictionary<string, DateTime>();
        public Func<string> Mode = () => AlertModes.All;
        public Func<DateTime> Now = () => DateTime.Now;
        public Action<string, string> Toast;            // (title, text)
        public Action<string, string> SummaryToast;     // 1.5: the after-game summary (title, text) - shown with the two buttons; null = Toast
        public int CooldownSeconds = 300;
        public readonly List<string> Sent = new List<string>();   // what was toasted (tests, test mode)
        public int Pending { get { lock (pending) return pending.Count; } }

        // gaming: a game or a full-screen app is in front right now
        public void Raise(string kind, string text, bool toastWorthy, bool gaming)
        {
            var e = new TimelineEvent { T = Now(), Kind = kind, Text = text, DuringGame = gaming };
            lock (Timeline) { Timeline.Add(e); Prune(); }
            if (!toastWorthy || Mode() == AlertModes.None) return;
            if (gaming) { lock (pending) pending.Add(e); return; }
            if (Mode() == AlertModes.AfterGames) return;
            DateTime last;
            lock (lastToast) { if (lastToast.TryGetValue(kind, out last) && (e.T - last).TotalSeconds < CooldownSeconds) return; lastToast[kind] = e.T; }
            Send(Title(kind), text);
        }
        // the game (or full-screen app) ended: one toast for everything that waited
        public void GameEnded(string gameName)
        {
            List<TimelineEvent> l; lock (pending) { l = pending.ToList(); pending.Clear(); }
            if (l.Count == 0 || Mode() == AlertModes.None) return;
            var sum = Summary(l, gameName);
            Send(sum.Item1, sum.Item2, true);
        }
        public static Tuple<string, string> Summary(List<TimelineEvent> l, string gameName)
        {
            int spikes = l.Count(x => x.Kind == EventKinds.Spike), loss = l.Count(x => x.Kind == EventKinds.Loss), dl = l.Count(x => x.Kind == EventKinds.Download), other = l.Count - spikes - loss - dl;
            var parts = new List<string>();
            if (spikes > 0) parts.Add(spikes + (spikes == 1 ? " ping spike" : " ping spikes"));
            if (loss > 0) parts.Add(loss + (loss == 1 ? " stretch of packet loss" : " stretches of packet loss"));
            if (dl > 0) parts.Add(dl + (dl == 1 ? " big download" : " big downloads"));
            if (other > 0) parts.Add(other + (other == 1 ? " other change" : " other changes"));
            var title = string.IsNullOrEmpty(gameName) ? "While you were in full screen" : "While you played " + gameName;
            return Tuple.Create(title, string.Join(", ", parts) + ". The Timeline in Hallow Net has the details.");
        }
        static string Title(string kind)
        {
            switch (kind)
            {
                case EventKinds.Loss: return "Losing packets"; case EventKinds.Spike: return "Ping spike"; case EventKinds.Download: return "Big download";
                case EventKinds.Offline: return "Connection dropped"; case EventKinds.Vpn: return "Hallow VPN"; case EventKinds.Switch: return "Network changed";
            }
            return "Hallow Net";
        }
        void Send(string title, string text) { Send(title, text, false); }
        void Send(string title, string text, bool summary)
        {
            lock (Sent) { Sent.Add(title + " | " + text); if (Sent.Count > 100) Sent.RemoveAt(0); }
            var t = summary && SummaryToast != null ? SummaryToast : Toast; if (t != null) try { t(title, text); } catch { }
        }
        void Prune()
        {
            var cut = Now().AddHours(-24);
            Timeline.RemoveAll(x => x.T < cut);
            if (Timeline.Count > 2000) Timeline.RemoveRange(0, Timeline.Count - 2000);
        }
        public List<TimelineEvent> List() { lock (Timeline) return Timeline.ToList(); }
        public void Clear() { lock (Timeline) Timeline.Clear(); }

        // ---- the Timeline file: %LOCALAPPDATA%\HallowNet\timeline.csv (time, kind, during game, text) - local only
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public void Save(string path)
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var e in List()) sb.Append(e.T.ToString("yyyy-MM-ddTHH:mm:ss", Inv)).Append(',').Append(e.Kind).Append(',').Append(e.DuringGame ? 1 : 0).Append(',').AppendLine((e.Text ?? "").Replace("\r", " ").Replace("\n", " "));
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
                var cut = Now().AddHours(-24);
                lock (Timeline)
                    foreach (var line in File.ReadAllLines(path))
                    {
                        var p = line.Split(new[] { ',' }, 4); DateTime t;
                        if (p.Length == 4 && DateTime.TryParseExact(p[0], "yyyy-MM-ddTHH:mm:ss", Inv, DateTimeStyles.None, out t) && t >= cut)
                            Timeline.Add(new TimelineEvent { T = t, Kind = p[1], DuringGame = p[2] == "1", Text = p[3] });
                    }
            }
            catch { }
        }
    }

    // ======================================================================== toasts (the same way as Hallow Gear 1.2+)
    public enum ToastState { On, Off, Unavailable }
    // 1.5: a button on a toast - its label and the argument Windows hands back when it's clicked
    public class ToastButton { public string Label, Args; public ToastButton(string label, string args) { Label = label; Args = args; } }
    public static class Toasts
    {
        public const string Aumid = "Hallow.Net";
        public static string StartMenuShortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Hallow Net.lnk"); } }
        public static string Xml(string title, string text) { return Xml(title, text, null); }
        // 1.5: with buttons (<actions>, foreground activation: the click comes back to Hallow Net's running process as its arguments)
        public static string Xml(string title, string text, IList<ToastButton> buttons)
        {
            var acts = "";
            if (buttons != null && buttons.Count > 0)
                acts = "<actions>" + string.Join("", buttons.Take(5).Select(b => "<action content=\"" + Esc(b.Label) + "\" arguments=\"" + Esc(b.Args) + "\" activationType=\"foreground\"/>")) + "</actions>";
            return "<toast launch=\"net timeline\" activationType=\"foreground\"><visual><binding template=\"ToastGeneric\"><text hint-maxLines=\"1\">" + Esc(title) +
                "</text><text>" + Esc(text) + "</text><text placement=\"attribution\">Hallow Net</text></binding></visual>" + acts + "</toast>";
        }
        // 1.5: the after-game summary's buttons
        public static readonly ToastButton[] SummaryButtons = { new ToastButton("Open Timeline", "net timeline"), new ToastButton("Run the check", "net diagnose") };
        // what a click asks for: "diagnose" (the Run the check button) or "timeline" (the Open Timeline button, the toast itself, anything else)
        public static string Route(string args)
        {
            var a = (args ?? "").Trim().ToLowerInvariant();
            if (a.StartsWith("net ")) a = a.Substring(4).Trim();
            return a == "diagnose" ? "diagnose" : "timeline";
        }
        static string Esc(string s) { return SecurityElement.Escape(s ?? "") ?? ""; }
        public static ToastState State()
        {
            try
            {
                var lnk = StartMenuShortcut;
                if (!File.Exists(lnk) || ShellLink.GetAumid(lnk) != Aumid) return ToastState.Unavailable;
                string s; try { s = WinToast.Setting(Aumid); } catch (Exception e) { if (NotYetKnown(e)) return ToastState.On; throw; }
                if (s == "Enabled") return ToastState.On;
                if (s.StartsWith("Disabled")) return ToastState.Off;
                return ToastState.Unavailable;
            }
            catch { return ToastState.Unavailable; }
        }
        static bool NotYetKnown(Exception e) { return e != null && (e.HResult == unchecked((int)0x80070490) || NotYetKnown(e.InnerException)); }
        // at start: put the ID on Hallow Net's own Start menu shortcut (only if it points at this exe and doesn't have it yet)
        public static string EnsureShortcutId(string exe)
        {
            var lnk = StartMenuShortcut;
            try
            {
                if (!File.Exists(lnk)) return "no shortcut";
                if (!string.Equals(Path.GetFullPath(ShellLink.GetTarget(lnk) ?? ""), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) return "shortcut points elsewhere";
                if (ShellLink.GetAumid(lnk) == Aumid) return "ok";
                ShellLink.SetAumid(lnk, Aumid); return ShellLink.GetAumid(lnk) == Aumid ? "set" : "not set";
            }
            catch (Exception e) { return "error " + e.Message; }
        }
    }

    public static class WinToast
    {
        static readonly List<object> alive = new List<object>();
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string Setting(string aumid) { return Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(aumid).Setting.ToString(); }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Show(string aumid, string xml, Action clicked) { Show(aumid, xml, clicked == null ? (Action<string>)null : a => clicked()); }
        // 1.5: clicked gets the arguments of what was clicked (a button's, or the toast's launch argument)
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Show(string aumid, string xml, Action<string> clicked)
        {
            var doc = new Windows.Data.Xml.Dom.XmlDocument(); doc.LoadXml(xml);
            var t = new Windows.UI.Notifications.ToastNotification(doc) { Group = "net" };
            if (clicked != null) t.Activated += (s, e) => { try { var a = e as Windows.UI.Notifications.ToastActivatedEventArgs; clicked(a == null ? null : a.Arguments); } catch { } };
            Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(aumid).Show(t);
            lock (alive) { alive.Add(t); if (alive.Count > 12) alive.RemoveAt(0); }
        }
    }

    // the System.AppUserModel.ID of a .lnk (IShellLinkW + IPropertyStore), per user, no admin (from Hallow Gear)
    public static class ShellLink
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class CShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW { void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr fd, uint flags); }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        interface IPropertyStore
        {
            void GetCount(out uint count); void GetAt(uint i, out PropertyKey key);
            void GetValue([In] ref PropertyKey key, out PropVariant v); void SetValue([In] ref PropertyKey key, [In] ref PropVariant v); void Commit();
        }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropertyKey { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort vt; ushort r1, r2, r3; public IntPtr p; IntPtr p2; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
        static PropertyKey AumidKey = new PropertyKey { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
        const ushort VT_LPWSTR = 31; const int STGM_READ = 0, STGM_READWRITE = 2;
        public static string GetTarget(string lnk)
        {
            var o = new CShellLink();
            try { ((IPersistFile)o).Load(lnk, STGM_READ); var sb = new StringBuilder(1024); ((IShellLinkW)o).GetPath(sb, sb.Capacity, IntPtr.Zero, 0); return sb.ToString(); }
            finally { Marshal.ReleaseComObject(o); }
        }
        public static string GetAumid(string lnk)
        {
            var o = new CShellLink();
            try
            {
                ((IPersistFile)o).Load(lnk, STGM_READ);
                PropVariant v; ((IPropertyStore)o).GetValue(ref AumidKey, out v);
                try { return v.vt == VT_LPWSTR ? Marshal.PtrToStringUni(v.p) : null; } finally { PropVariantClear(ref v); }
            }
            finally { Marshal.ReleaseComObject(o); }
        }
        public static void SetAumid(string lnk, string aumid)
        {
            var o = new CShellLink();
            try
            {
                ((IPersistFile)o).Load(lnk, STGM_READWRITE);
                var v = new PropVariant { vt = VT_LPWSTR, p = Marshal.StringToCoTaskMemUni(aumid) };
                try { var ps = (IPropertyStore)o; ps.SetValue(ref AumidKey, ref v); ps.Commit(); } finally { PropVariantClear(ref v); }
                ((IPersistFile)o).Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(o); }
        }
    }
}
