// Hallow Net - what your connection is really doing, for gamers on Windows 11: live download / upload per adapter, which apps are
// online (and, with the optional helper, how much each one uses), ping / jitter / loss to your router, DNS, a public target and the
// game's server, a one-click "Is it my Wi-Fi, my internet or the game?" check, alerts that wait until your game ends, and 24 hours of
// history. Part of the Hallow family: single instance in the tray (or in Hallow Hub's one Hallow icon), the family pipe, status.json,
// theme.json light / dark + accent, crash reports on this PC, updates from GitHub that ask first. Runs as you - no admin, no driver,
// no service; nothing it measures leaves this PC.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

[assembly: AssemblyTitle("Hallow Net")]
[assembly: AssemblyProduct("Hallow Net")]
[assembly: AssemblyCompany("Hallow")]
[assembly: AssemblyDescription("What your connection is really doing: speeds, apps, ping, and whether it's your Wi-Fi, your internet or the game")]
[assembly: AssemblyVersion("1.6.0.0")]
[assembly: AssemblyFileVersion("1.6.0.0")]

namespace HallowNet
{
    public static class Program
    {
        public const string Version = "1.6";
        [STAThread]
        public static int Main(string[] args)
        {
            int ci = Array.IndexOf(args, "--cmd");
            if (ci >= 0) return Family.RunCmd(ci + 1 < args.Length ? string.Join(" ", args.Skip(ci + 1)) : "");
            // the per-app bandwidth helper (started by Hallow Net through UAC, or without elevation in test mode)
            if (args.Contains("--helper"))
            {
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { Crash.Write(e.ExceptionObject as Exception, "helper"); Environment.Exit(1); };
                return HelperMain.Run(args);
            }
            // developer checks (read-only, no admin, print numbers only)
            if (args.Contains("--net-check")) return DevTools.NetCheck();
            int ei = Array.IndexOf(args, "--etl-check");
            if (ei >= 0 && ei + 1 < args.Length) { var o = Family.ConsoleOut(); o.WriteLine(EtwSession.CheckFile(args[ei + 1])); return 0; }
            if (args.Contains("--etw-selfcheck")) { var o = Family.ConsoleOut(); o.WriteLine("StartTrace without admin returned " + EtwSession.CheckProps() + " (5 = access denied, the expected answer)"); return 0; }
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Crash.Write(e.ExceptionObject as Exception, "app"); Environment.Exit(1); };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Crash.Write(e.Exception, "background task"); e.SetObserved(); };
            int si = Array.IndexOf(args, "--snap");
            if (si >= 0 && si + 1 < args.Length)
            {
                Snap.On = true; NetSettings.Frozen = true;
                var sa = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Snaps.All(sa, args[si + 1]); return 0;
            }
            var startS = NetSettings.Load();
            Accent.Hex = Accent.Pick(startS.UseHallowAccent);
            Look.IsLight = Look.Resolve(startS.Look, Accent.FilePath);
            var leaf = Paths.TestMode ? ".Test" + (Paths.TestDir.ToLowerInvariant().GetHashCode() & 0x7FFFFFFF) : "";
            bool created;
            var mutex = new Mutex(true, @"Local\HallowNet" + leaf, out created);
            var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HallowNetShow" + leaf);
            if (!created) { showEvent.Set(); return 0; }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; LoadTheme(app);
            app.DispatcherUnhandledException += (s, e) => { Crash.Write(e.Exception, "window"); e.Handled = true; Environment.Exit(1); };
            var c = new Controller(false);
            c.Start(args.Contains("--tray") || Paths.TestMode);
            new Thread(() => { while (showEvent.WaitOne()) app.Dispatcher.BeginInvoke(new Action(() => c.OpenMain(null))); }) { IsBackground = true }.Start();
            app.Run();
            GC.KeepAlive(mutex);
            return 0;
        }
        public static void LoadTheme(Application app)
        {
            string xaml; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowNet.Theme.xaml")) using (var r = new StreamReader(s)) xaml = r.ReadToEnd();
            xaml = xaml.Replace(";assembly=HallowNet\"", ";assembly=" + Assembly.GetExecutingAssembly().GetName().Name + "\"");   // the tests' exe has its own name
            using (var m = new MemoryStream(Encoding.UTF8.GetBytes(Accent.Themed(xaml))))
            {
                var d = (ResourceDictionary)XamlReader.Load(m);
                app.Resources.MergedDictionaries.Clear(); app.Resources.MergedDictionaries.Add(d);
            }
        }
        static ImageSource icon;
        public static ImageSource AppIcon()
        {
            if (icon != null) return icon;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowNet.hallow.ico"))
            {
                if (s == null) return null;
                var d = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                icon = d.Frames.OrderByDescending(f => f.PixelWidth).First(); icon.Freeze(); return icon;
            }
        }
        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
    }

    public class Controller
    {
        public readonly NetSettings S;
        public readonly Engine E;
        public readonly bool SnapMode;
        readonly bool fake;
        WF.NotifyIcon tray; WF.ContextMenuStrip trayMenu;
        readonly Notice notice = new Notice();
        public MainWindow Main;
        bool exiting, hostedByHub, checkingHost, helperAtStartDone;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        System.Threading.Timer tickTimer; int ticking;

        public Controller(bool snap) : this(snap, null, null, null) { }
        // tests hand in their own network / pinger / processes; test mode and --snap use the made-up ones
        public Controller(bool snap, INet net, IPinger pinger, IProcessSource procs)
        {
            SnapMode = snap;
            S = snap ? new NetSettings() : NetSettings.Load(); S.Fix();
            fake = snap || Paths.TestMode;
            E = new Engine(S, net ?? (fake ? (INet)FakeNet.Sample() : new RealNet()), pinger ?? (fake ? (IPinger)FakePinger.Scenario("spiky") : new RealPinger()), procs ?? (fake ? (IProcessSource)FakeProcs() : new RealProcesses()));
            E.Helper.TestMode = fake;
            Elevated = fake ? (IElevated)new FakeElevated() : new RealElevated();   // 1.2: test mode and --snap never elevate
            if (fake) { E.FullScreenNow = () => false; TraceRights.GroupSids = () => new[] { "S-1-1-0", "S-1-5-32-545" }; }   // 1.3: made-up groups, never this PC's token
            else E.Games.FindRoots();
        }
        public static FakeProcesses FakeProcs() { return new FakeProcesses(); }
        public IElevated Elevated;

        // ================================================================ start
        public void Start(bool hidden)
        {
            if (Paths.TestMode) Notice.Log = msg => { try { File.AppendAllText(Path.Combine(Paths.Dir, "notice.log"), DateTime.Now.ToString("HH:mm:ss") + " " + msg + Environment.NewLine); } catch { } };
            E.History.Load(Paths.HistoryFile, DateTime.UtcNow);
            E.Alerts.Load(TimelineFile);
            E.GameBook.Load(Paths.GamesFile, DateTime.UtcNow);
            E.AppHistory.Load(Paths.AppsFile, DateTime.UtcNow);   // 1.3: loaded even while recording is off, so you can still see or delete it
            E.LoadBook.Load(Paths.LoadFile);                       // 1.5: checks under load from earlier sessions
            E.LoadFinished = r => SaveLoads();
            E.Outages.Load(Paths.OutagesFile);                     // 1.6: before the first tick - an outage may still be going
            E.Outages.Changed = SaveOutages;
            ForgetEndedLimits();
            E.Alerts.Toast = (t, x) => ui.BeginInvoke(new Action(() => ShowToast(t, x)));
            E.Alerts.SummaryToast = (t, x) => ui.BeginInvoke(new Action(() => ShowToast(t, x, Toasts.SummaryButtons)));   // 1.5: with Open Timeline / Run the check
            if (!Paths.TestMode) { SetupTray(); try { Toasts.EnsureShortcutId(Program.ExePath); } catch { } }
            Family.Serve("Net", Command);
            E.Tick(); E.Pings.StartThreads();
            tickTimer = new System.Threading.Timer(_ => { if (exiting || Interlocked.Exchange(ref ticking, 1) == 1) return; try { E.Tick(); } catch (Exception ex) { Crash.Write(ex, "tick"); } finally { Interlocked.Exchange(ref ticking, 0); } }, null, 1000, 1000);
            var view = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; view.Tick += (s, e) => OnSecond(); view.Start();
            var look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; look.Tick += (s, e) => ApplyLook(false); look.Start();
            var save = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) }; save.Tick += (s, e) => SaveData(); save.Start();
            if (!Paths.TestMode) { var host = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; host.Tick += (s, e) => CheckTrayHost(); host.Start(); CheckTrayHost(); }
            WriteStatus();
            DateTime lastCheck;
            if (!Paths.TestMode && (!DateTime.TryParse(S.LastUpdateCheck, out lastCheck) || (DateTime.Now - lastCheck).TotalHours > 20)) CheckForUpdate(false);
            if (!hidden) OpenMain(null);
            else if (!Paths.TestMode && !S.TrayHintShown) { S.TrayHintShown = true; S.Save(); Balloon("Hallow Net", "Running in the tray - click the icon to see what your connection is doing."); }
            ShowCrashNotice();
        }
        string TimelineFile { get { return Path.Combine(Paths.LocalDir, "timeline.csv"); } }
        int seconds;
        void OnSecond()
        {
            if (exiting) return;
            seconds++;
            if (Main != null && Main.IsVisible) Main.Tick();
            E.WantApps = Main != null && Main.IsVisible && Main.Page == "apps";
            if (tray != null) tray.Text = TrayText();
            if (seconds % 5 == 0) WriteStatus();
            // "ask each time Hallow Net starts": once per start, never while a game / full-screen app runs (the UAC prompt would pull you out)
            if (!helperAtStartDone && S.Helper == HelperModes.AtStart && seconds >= 8 && !E.Gaming) { helperAtStartDone = true; TurnOnHelper(); }
        }
        public string TrayText()
        {
            var m = E.Main; var st = m == null ? null : m.Stats(30, E.Now());
            var t = "Hallow Net - " + Engine.Speed(E.Rates.ActiveDownKBps) + " down, " + Engine.Speed(E.Rates.ActiveUpKBps) + " up";
            if (st != null && st.Replied) t += ", ping " + Classifier.Ms(st.P50);
            return t.Length > 63 ? t.Substring(0, 63) : t;
        }
        void SaveData() { if (SnapMode) return; var h = E.History; var a = E.Alerts; var g = E.GameBook; var ap = E.AppHistory; new Thread(() => { h.Save(Paths.HistoryFile); a.Save(TimelineFile); g.Save(Paths.GamesFile); SaveAppsIfAny(ap); SaveLoadsIfAny(E.LoadBook); SaveOutagesIfAny(E.Outages); }) { IsBackground = true }.Start(); }
        // 1.5: load.csv is written once there's a check in it
        static void SaveLoadsIfAny(LoadBook b) { if (b.Count > 0 || File.Exists(Paths.LoadFile)) b.Save(Paths.LoadFile); }
        public void SaveLoads() { if (SnapMode) return; var b = E.LoadBook; new Thread(() => SaveLoadsIfAny(b)) { IsBackground = true }.Start(); }
        // 1.6: outages.csv - every 5 minutes, and at once when an outage opens, goes on for a minute or ends (a crash loses little)
        static void SaveOutagesIfAny(OutageBook b) { if (!b.Empty || File.Exists(Paths.OutagesFile)) b.Save(Paths.OutagesFile); }
        public void SaveOutages() { if (SnapMode) return; var b = E.Outages; new Thread(() => SaveOutagesIfAny(b)) { IsBackground = true }.Start(); }
        // 1.3: apps.csv is only written once there is (or was) something in it - recording is what creates it
        static void SaveAppsIfAny(AppHistoryBook ap) { if (ap.List().Count > 0 || ap.CanUndo || File.Exists(Paths.AppsFile)) ap.Save(Paths.AppsFile); }
        public void SaveApps() { if (SnapMode) return; var ap = E.AppHistory; new Thread(() => SaveAppsIfAny(ap)) { IsBackground = true }.Start(); }
        public void SaveGames() { if (SnapMode) return; var g = E.GameBook; new Thread(() => g.Save(Paths.GamesFile)) { IsBackground = true }.Start(); }

        // ================================================================ 1.2: upload limits (Windows QoS policies - asks Windows for admin each time)
        public volatile bool LimitBusy; public string LimitProblem;
        // the limits Hallow Net added before Windows restarted are gone (ActiveStore) - forget them and say so on the Timeline
        public void ForgetEndedLimits()
        {
            var ended = QosLimits.Ended(S.Limits);
            if (ended.Count == 0) return;
            foreach (var l in ended) S.Limits.Remove(l);
            S.Save();
            E.Alerts.Raise(EventKinds.Switch, "Upload limits ended with the Windows restart: " + string.Join(", ", ended.Select(l => l.Name ?? l.Exe)) + ".", false, false);
        }
        public AppLimit LimitOf(string exe) { return exe == null ? null : S.Limits.FirstOrDefault(l => string.Equals(l.Exe, exe, StringComparison.OrdinalIgnoreCase)); }
        // kbps > 0 adds / changes the limit, 0 removes it. Runs in the background; done(null) = it worked, done("declined"), or the problem.
        public void SetLimit(string exe, string name, int kbps, Action<string> done)
        {
            if (SnapMode || LimitBusy || !QosLimits.Valid(exe)) { if (done != null) done("not now"); return; }
            string script;
            try { script = kbps > 0 ? QosLimits.AddScript(exe, kbps) : QosLimits.RemoveScript(new[] { exe }); } catch { if (done != null) done("not a program Windows can limit"); return; }
            RunLimits(script, () =>
            {
                var old = LimitOf(exe); if (old != null) S.Limits.Remove(old);
                if (kbps > 0) S.Limits.Add(new AppLimit { Exe = exe, Name = name ?? exe, KBps = kbps, SetAt = DateTime.Now.ToString("s"), BootAt = QosLimits.BootStamp() });
                E.Alerts.Raise(EventKinds.Switch, kbps > 0 ? "Upload limit for " + (name ?? exe) + ": " + Engine.Speed(kbps) + " (until Windows restarts)." : "Upload limit for " + (name ?? exe) + " removed.", false, E.Gaming);
            }, done);
        }
        public void RemoveAllLimits(Action<string> done)
        {
            var exes = S.Limits.Select(l => l.Exe).ToList();
            if (SnapMode || LimitBusy || exes.Count == 0) { if (done != null) done("not now"); return; }
            RunLimits(QosLimits.RemoveScript(exes), () => { S.Limits.Clear(); E.Alerts.Raise(EventKinds.Switch, "All upload limits removed.", false, E.Gaming); }, done);
        }
        // one elevated PowerShell run (Windows asks); the settings change only when it worked
        void RunLimits(string script, Action worked, Action<string> done)
        {
            LimitBusy = true; LimitProblem = null;
            var runner = Elevated;
            Action work = () =>
            {
                string err; int code;
                try { code = runner.Run(script, out err); } catch (Exception ex) { code = 1; err = ex.Message; }
                Action finish = () =>
                {
                    LimitBusy = false;
                    string result = code == 0 ? null : code == 1223 ? "declined" : (err ?? "Windows refused the change.");
                    if (code == 0) { worked(); S.Save(); }
                    else LimitProblem = code == 1223 ? "You said no at the Windows prompt - nothing was changed." : "Nothing was changed: " + result;
                    if (done != null) done(result);
                    if (Main != null) Main.Refresh();
                };
                if (runner is FakeElevated) finish(); else ui.BeginInvoke(finish);
            };
            if (runner is FakeElevated) work(); else new Thread(() => work()) { IsBackground = true, Name = "qos" }.Start();
        }

        // ================================================================ 1.2: share a connection report (you see it first; nothing is sent)
        public string Report() { return ConnectionReport.Build(E, S, E.Now()); }
        public string SaveReport(Window owner, string text)
        {
            if (SnapMode || Paths.TestMode) return null;
            var d = new Microsoft.Win32.SaveFileDialog { FileName = ConnectionReport.FileName(DateTime.Now), DefaultExt = ".txt", Filter = "Text file (*.txt)|*.txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            if (d.ShowDialog(owner) != true) return null;
            try { File.WriteAllText(d.FileName, text.Replace("\n", "\r\n"), new UTF8Encoding(false)); return d.FileName; } catch (Exception e) { Flash("triangle-exclamation", "Couldn't save the report: " + e.Message, 4); return null; }
        }
        // 1.6: the outage report for the provider, as text or CSV
        public OutageSummary OutageSummary(int days) { return E.Outages.Summary(days, E.Now().ToUniversalTime()); }
        public string SaveOutageReport(Window owner, string text, bool csv)
        {
            if (SnapMode || Paths.TestMode) return null;
            var d = new Microsoft.Win32.SaveFileDialog { FileName = OutageReport.FileName(DateTime.Now, csv), DefaultExt = csv ? ".csv" : ".txt", Filter = csv ? "CSV table (*.csv)|*.csv" : "Text file (*.txt)|*.txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            if (d.ShowDialog(owner) != true) return null;
            try { File.WriteAllText(d.FileName, text.Replace("\n", "\r\n"), new UTF8Encoding(false)); return d.FileName; } catch (Exception e) { Flash("triangle-exclamation", "Couldn't save the report: " + e.Message, 4); return null; }
        }
        public bool CopyReport(string text)
        {
            if (SnapMode || Paths.TestMode) return false;
            try { Clipboard.SetText(text.Replace("\n", "\r\n")); return true; } catch { return false; }
        }

        // ================================================================ helper
        public string TurnOnHelper()
        {
            if (SnapMode) return null;
            var err = E.Helper.Start(Program.ExePath);
            E.Alerts.Raise(EventKinds.Helper, err == null ? "Per-app bandwidth: helper starting." : "Per-app bandwidth: " + err, false, E.Gaming);
            if (Main != null) Main.Refresh();
            return err;
        }
        public void TurnOffHelper() { E.Helper.Stop(); E.Helper.State = HelperStates.Off; E.Helper.Problem = null; if (Main != null) Main.Refresh(); }

        // ================================================================ windows
        public bool ShowsWindows { get { return !Paths.TestMode || Environment.GetEnvironmentVariable("HALLOW_NET_TEST_SHOW") == "1"; } }
        public void OpenMain(string page)
        {
            if (!ShowsWindows || exiting) return;
            if (Main == null) { Main = new MainWindow(this); Main.Closed += (s, e) => Main = null; }
            if (page != null) Main.Go(page); else Main.Refresh();
            Main.Show(); if (Main.WindowState == WindowState.Minimized) Main.WindowState = WindowState.Normal; Main.Activate();
        }
        public void OpenFolder(string path)
        {
            if (SnapMode || Paths.TestMode) return;
            try { Directory.CreateDirectory(path); Process.Start("explorer.exe", "\"" + path + "\""); } catch { }
        }
        void ShowCrashNotice()
        {
            if (Paths.TestMode) return;
            var f = Crash.Files().FirstOrDefault(); if (f == null || f.Name == S.LastCrashShown) return;
            S.LastCrashShown = f.Name; S.Save();
            if (f.LastWriteTime < DateTime.Now.AddDays(-30)) return;
            Balloon("Hallow Net closed unexpectedly last time", "A crash report was saved on this PC (Settings > About > Crash reports). Nothing was sent anywhere.");
        }
        public void Flash(string icon, string msg, double seconds) { if (!SnapMode) notice.Flash(icon, msg, seconds); }

        string lookKey;
        public void ApplyLook(bool force)
        {
            try
            {
                var hex = Accent.Pick(S.UseHallowAccent); var light = Look.Resolve(S.Look, Accent.FilePath); var key = hex + light;
                if (!force && (key == lookKey || (lookKey == null && hex == Accent.Hex && light == Look.IsLight))) { lookKey = key; return; }
                lookKey = key; Accent.Hex = hex; Look.IsLight = light; Program.LoadTheme(Application.Current);
                Look.TitleBars();
                if (Main != null) Main.Rebuild();
                WriteStatus();
            }
            catch { }
        }

        // ================================================================ toasts: never over a game (the AlertCenter already queued those)
        void ShowToast(string title, string text) { ShowToast(title, text, null); }
        // 1.5: buttons (the after-game summary's Open Timeline / Run the check) - only a Windows toast can carry them; the balloon fallback
        // opens the Timeline when clicked
        void ShowToast(string title, string text, ToastButton[] buttons)
        {
            if (Paths.TestMode) { if (Notice.Log != null) Notice.Log("toast: " + title + " | " + text + (buttons == null ? "" : " | buttons: " + string.Join(", ", buttons.Select(b => b.Label)))); return; }
            if (SnapMode || E.Gaming) return;
            var st = Toasts.State();
            if (st == ToastState.Off) return;
            if (st == ToastState.On) { try { WinToast.Show(Toasts.Aumid, Toasts.Xml(title, text, buttons), (Action<string>)(a => ui.BeginInvoke(new Action(() => ToastClicked(a))))); return; } catch { } }
            Balloon(title, text);
        }
        // 1.5: a toast or one of its buttons was clicked: Run the check starts the 20-second check (not while a game runs or a check is
        // already running) and shows Diagnose; everything else opens the Timeline
        public string ToastClicked(string args)
        {
            var to = Toasts.Route(args);
            if (to == "diagnose") { if (!E.Gaming) E.StartDiagnosis(); OpenMain("diagnose"); }
            else OpenMain("timeline");
            return to;
        }

        // ================================================================ tray / Hallow Hub's one icon
        void SetupTray()
        {
            trayMenu = new WF.ContextMenuStrip();
            trayMenu.Opening += (s, e) => FillTrayMenu();
            tray = new WF.NotifyIcon { Text = "Hallow Net", ContextMenuStrip = trayMenu, Visible = true };
            try { tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Program.ExePath); } catch { }
            tray.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) ui.BeginInvoke(new Action(() => OpenMain(null))); };
            tray.BalloonTipClicked += (s, e) => ui.BeginInvoke(new Action(() => OpenMain("timeline")));
            FillTrayMenu();
        }
        void FillTrayMenu()
        {
            trayMenu.Items.Clear();
            Func<string, Action, WF.ToolStripMenuItem> add = (text, a) => { var it = new WF.ToolStripMenuItem(text); it.Click += (s, e) => ui.BeginInvoke(a, DispatcherPriority.Background); trayMenu.Items.Add(it); return it; };
            var open = add("Open Hallow Net", () => OpenMain(null)); open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
            trayMenu.Items.Add(new WF.ToolStripSeparator());
            var dg = add(E.Diagnosing ? "Checking..." : "Diagnose now", () => { E.StartDiagnosis(); OpenMain("diagnose"); }); dg.Enabled = !E.Diagnosing;
            add("Ping", () => OpenMain("ping"));
            add("Settings", () => OpenMain("settings"));
            trayMenu.Items.Add(new WF.ToolStripSeparator());
            add("Quit", Quit);
        }
        void CheckTrayHost()
        {
            if (tray == null || checkingHost) return;
            if (!S.UseHallowIcon) { SetHosted(false); return; }
            checkingHost = true;
            new Thread(() =>
            {
                var r = Family.Send("Hub", "tray-host", 1500);
                bool on = r != null && r.StartsWith("ok ") && System.Text.RegularExpressions.Regex.IsMatch(r, "\"on\"\\s*:\\s*true");
                ui.BeginInvoke(new Action(() => { checkingHost = false; SetHosted(on && S.UseHallowIcon); }));
            }) { IsBackground = true }.Start();
        }
        void SetHosted(bool on) { var was = hostedByHub; hostedByHub = on; if (tray != null && !exiting) tray.Visible = !on; if (was != on) WriteStatus(); }
        void Balloon(string title, string text)
        {
            if (Paths.TestMode) { if (Notice.Log != null) Notice.Log(title + " | " + text); return; }
            if (tray == null) return;
            if (!hostedByHub) { tray.ShowBalloonTip(5000, title, text, WF.ToolTipIcon.None); return; }
            new Thread(() =>
            {
                var r = Family.Send("Hub", "notify Net\t" + title + "\t" + text, 3000);
                if (r == null || !(r == "ok" || r.StartsWith("ok "))) ui.BeginInvoke(new Action(() => { tray.Visible = true; tray.ShowBalloonTip(5000, title, text, WF.ToolTipIcon.None); }));
            }) { IsBackground = true }.Start();
        }

        // ================================================================ the family pipe
        bool OnUi(Action a) { var op = ui.BeginInvoke(a); return op.Wait(TimeSpan.FromSeconds(10)) == DispatcherOperationStatus.Completed; }
        static string Ok(Dictionary<string, object> d) { return "ok " + Family.Json(d); }
        public static readonly string[] PageIds = { "overview", "apps", "ping", "diagnose", "timeline", "history", "settings" };
        public static readonly string[] MorePages = { "games", "report", "app-history", "outages" };   // 1.2: History > Per game, the connection report (no tabs of their own); 1.3: History > Per app; 1.6: History > Outages
        public string Command(string line)
        {
            var parts = (line ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "error no command";
            var cmd = parts[0].ToLowerInvariant(); var arg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
            if (cmd == "ping") return Ok(new Dictionary<string, object> { { "app", "Net" }, { "version", Program.Version }, { "look", Look.IsLight ? "light" : "dark" } });
            if (cmd == "status") return "ok " + StatusJson();
            if (cmd == "open")
            {
                if (arg == "") return OnUi(() => OpenMain(null)) ? "ok" : "error busy";
                if (PageIds.Contains(arg) || MorePages.Contains(arg)) return OnUi(() => OpenMain(arg)) ? "ok" : "error busy";
                return "error use open [" + string.Join("|", PageIds.Concat(MorePages)) + "]";
            }
            if (cmd == "diagnose")
            {
                bool started = E.StartDiagnosis();
                return Ok(new Dictionary<string, object> { { "started", started }, { "running", E.Diagnosing }, { "seconds", 20 } });
            }
            if (cmd == "menu") { List<object> items = null; return OnUi(() => items = MenuItems()) ? Ok(new Dictionary<string, object> { { "app", "Net" }, { "items", items } }) : "error busy"; }
            if (cmd == "invoke") { string err = null; var id = parts.Length > 1 ? parts[1] : ""; if (!OnUi(() => err = Invoke(id))) return "error busy"; return err == null ? "ok" : "error " + err; }
            if (cmd == "quit") { new System.Threading.Timer(_ => ui.BeginInvoke(new Action(Quit)), null, 300, Timeout.Infinite); return "ok"; }
            return "error unknown command";
        }
        public List<object> MenuItems()
        {
            Func<string, string, Dictionary<string, object>> it = (id, label) => new Dictionary<string, object> { { "id", id }, { "label", label } };
            var dg = it("diagnose", E.Diagnosing ? "Checking..." : "Diagnose now"); if (E.Diagnosing) dg["enabled"] = false;
            return new List<object> { it("open", "Open Hallow Net"), new Dictionary<string, object> { { "id", "-" } }, dg, it("ping", "Ping"), it("settings", "Settings") };
        }
        public string Invoke(string id)
        {
            switch (id)
            {
                case "open": OpenMain(null); return null;
                case "diagnose": if (!E.StartDiagnosis()) return "already checking"; OpenMain("diagnose"); return null;
                case "ping": OpenMain("ping"); return null;
                case "settings": OpenMain("settings"); return null;
            }
            return "unknown item";
        }

        // ---- status.json: numbers and states only - never an IP address, a Wi-Fi name or an app / game name
        public string StatusJson()
        {
            var d = new Dictionary<string, object> { { "app", "Net" }, { "version", Program.Version }, { "updated", Family.Time(DateTime.Now) }, { "running", !exiting } };
            foreach (var kv in E.StatusNumbers()) d[kv.Key] = kv.Value;
            d["trayHosted"] = hostedByHub; d["look"] = Look.IsLight ? "light" : "dark";
            d["lastCrash"] = Crash.Last().HasValue ? Family.Time(Crash.Last().Value) : null;
            return Family.Json(d);
        }
        public void WriteStatus() { if (SnapMode) return; var json = StatusJson(); new Thread(() => Family.WriteStatus(json)) { IsBackground = true }.Start(); }

        // ================================================================ updates
        GhRelease pending;
        public string UpdateText;
        public void CheckForUpdate(bool manual)
        {
            if (Paths.TestMode || SnapMode) return;
            if (manual) UpdateText = "Checking GitHub for a newer Hallow Net...";
            new Thread(() =>
            {
                var r = Updater.Latest();
                ui.BeginInvoke(new Action(() =>
                {
                    S.LastUpdateCheck = DateTime.Now.ToString("s"); S.Save();
                    if (r == null) { if (manual) UpdateText = "Couldn't reach GitHub - try again later."; }
                    else if (!Updater.IsNewer(r)) { if (manual) UpdateText = "You have the newest version (v" + Program.Version + ")."; }
                    else { pending = r; UpdateText = "Hallow Net v" + Updater.Show(r.Version) + " is available."; if (!manual) Balloon("Hallow Net", UpdateText + " Open Settings to update."); }
                    if (Main != null) Main.Refresh();
                }));
            }) { IsBackground = true }.Start();
        }
        public bool HasUpdate { get { return pending != null; } }
        public const string UpdateQuestion = "It downloads from GitHub, checks the file, and reopens by itself. Your settings and history are kept.";
        public void InstallUpdate(Window owner)
        {
            if (pending == null) return;
            if (!Dialog.Ask(owner, "Install Hallow Net v" + Updater.Show(pending.Version) + " now?", UpdateQuestion, "Update now", "Not now")) return;
            var r = pending; UpdateText = "Updating...";
            E.Helper.Stop(); E.History.Flush(); E.History.Save(Paths.HistoryFile); E.GameBook.End(DateTime.UtcNow); E.GameBook.Save(Paths.GamesFile); E.AppHistory.Flush(); SaveAppsIfAny(E.AppHistory); SaveOutagesIfAny(E.Outages);
            new Thread(() => { var err = Updater.Install(r); ui.BeginInvoke(new Action(() => { UpdateText = err ?? "Installing - Hallow Net reopens by itself."; if (Main != null) Main.Refresh(); })); }) { IsBackground = true }.Start();
        }

        public void Quit()
        {
            if (exiting) return; exiting = true;
            if (tickTimer != null) tickTimer.Dispose();
            try { WriteStatusSync(false); } catch { }
            Family.Stopping = true;
            E.Dispose();   // stops the ping threads and tells the helper to stop
            try { E.History.Flush(); E.History.Save(Paths.HistoryFile); E.Alerts.Save(TimelineFile); E.GameBook.End(DateTime.UtcNow); E.GameBook.Save(Paths.GamesFile); E.AppHistory.Flush(); SaveAppsIfAny(E.AppHistory); SaveOutagesIfAny(E.Outages); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) try { w.Close(); } catch { }
            Application.Current.Shutdown();
        }
        void WriteStatusSync(bool running) { var d = StatusJson(); Family.WriteStatus(d); }
        // tests: stop the background bits without touching the WPF application
        public void StopForTests() { exiting = true; if (tickTimer != null) tickTimer.Dispose(); Family.Stopping = true; E.Dispose(); }
    }
}
