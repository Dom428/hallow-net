// Hallow Net - the window: Overview (speeds, the adapter facing the internet, Wi-Fi / Ethernet details, Hallow VPN and Hallow
// Torrents), Apps (who's online, per-app speeds with the helper, an app's remote ends), Ping (router, DNS, public target, the game's
// server: p50 / p95 / jitter / loss / spikes), Diagnose (the 20-second check), Timeline (alerts), History (24 hours, and 1.2's ping
// history per game), Settings (1.2: upload limits per app) and 1.2's connection report.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HallowNet
{
    public partial class MainWindow : Window   // 1.6: the outage log's page is in OutagesPage.cs
    {
        readonly Controller c; Engine E { get { return c.E; } }
        public string Page = "overview";
        static readonly string[] PageNames = { "Overview", "Apps", "Ping", "Diagnose", "Timeline", "History", "Settings" };
        static readonly string[] PageIcons = { "gauge-high", "layer-group", "heart-pulse", "stethoscope", "bell", "chart-column", "gear" };   // 1.7: the bar on the left
        ContentControl body; StackPanel nav; ScrollViewer scroll;
        bool closingForReal; int ticks; string helperSeen;
        public string AppDetail;            // the app whose remote ends are shown (key), null = the list
        public string AppSort = AppSorts.Connections;
        public string HistoryView = "day";  // 1.2: "day" (the last 24 hours) or "games" (ping history per game); 1.3: "apps" (per-app history)
        public string HistoryGame;          // 1.2: the game whose sessions are shown (key), null = every game
        public string ReportText;           // 1.2: the report as shown (made when the page opens; Refresh makes it again)
        readonly Dictionary<string, string> rdns = new Dictionary<string, string>();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public Func<DateTime> Now;
        public double ContentWidth = 860;

        public MainWindow(Controller controller)
        {
            c = controller; Now = () => c.E.Now();
            Title = "Hallow Net"; Width = 1100; Height = 800; MinWidth = 900; MinHeight = 560; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Ui.Prepare(this);
            Content = Build();
            Closing += (s, e) => { if (!closingForReal && !Snap.On) { e.Cancel = true; Hide(); } };
        }
        public void Rebuild() { Background = Ui.Res("Bg"); Foreground = Ui.Res("Text"); Content = Build(); Refresh(); }
        public void CloseForReal() { closingForReal = true; Close(); }
        public void Go(string page)
        {
            if (page == "games") { page = "history"; HistoryView = "games"; HistoryGame = null; }   // 1.2: History > Per game
            if (page == "app-history") { page = "history"; HistoryView = "apps"; }                      // 1.3: History > Per app
            if (page == "outages") { page = "history"; HistoryView = "outages"; }                      // 1.6: History > Outages
            if (Controller.PageIds.Contains(page) || page == "report") { if (page != Page) AppDetail = null; Page = page; if (page == "report") ReportText = null; }
            Refresh();
        }
        // once a second while visible: the live pages redraw; Settings only when the helper's state changed (and nobody is typing)
        public void Tick()
        {
            ticks++;
            try { UpdateStatus(); } catch { }
            if (Page == "settings") { if (helperSeen != E.Helper.State) Refresh(); return; }
            if (Page == "apps" && ticks % 2 == 1) return;
            if (Page == "report") return;   // 1.2: the report stays as you read it (Refresh makes it again)
            if (Page == "history" && ticks % 30 != 0) return;
            Refresh();
        }

        // 1.7 (Graphite): the pages are icons in a bar on the left (Rail.cs) with More and Settings at its bottom; the page's title stays
        // put in one row with Diagnose now on the right, the page scrolls under it, and a slim status bar is at the bottom
        FrameworkElement Build()
        {
            var root = new DockPanel { LastChildFill = true };
            var rail = new Rail(Program.AppIcon(), "Hallow Net " + Program.Version); DockPanel.SetDock(rail, Dock.Left); root.Children.Add(rail);
            nav = rail.Pages;
            for (int i = 0; i < Controller.PageIds.Length; i++)
            {
                var id = Controller.PageIds[i]; if (id == "settings") continue;   // Settings is at the bottom of the bar
                var b = new RailButton(PageNames[i], PageIcons[i], PageNames[i]) { Tag = id };
                b.Click += (s, e) => Go(id);
                nav.Children.Add(b);
            }
            var more = new RailButton("More", "ellipsis", "More");
            more.Click += (s, e) => { more.IsChecked = false; var m = MoreMenu(); m.PlacementTarget = more; m.Placement = PlacementMode.Right; m.IsOpen = true; };
            rail.End.Children.Add(more);
            gear = new RailButton("Settings", "gear", "Settings");
            gear.Click += (s, e) => Go(Page == "settings" ? "overview" : "settings");
            rail.End.Children.Add(gear);
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // the page's title and its own quiet action (Refresh puts them here), and the main action
            bar = new DockPanel { LastChildFill = true, MaxWidth = 1100 };
            diagnose = new Button { Content = "Diagnose now", Style = Ui.St("Btn"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(12, 0, 0, 4), VerticalAlignment = VerticalAlignment.Bottom, ToolTip = "Is it my Wi-Fi, my internet or the game? (20 seconds)" };
            diagnose.Click += (s, e) => { E.StartDiagnosis(); Go("diagnose"); };
            DockPanel.SetDock(diagnose, Dock.Right); bar.Children.Add(diagnose);
            head = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom }; bar.Children.Add(head);
            var top = new Border { Padding = new Thickness(24, 18, 24, 0), Child = bar }; g.Children.Add(top);
            body = new ContentControl();
            scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            scroll.ScrollChanged += (s, e) => { var r = 24 + Math.Max(0, scroll.ActualWidth - scroll.ViewportWidth); if (top.Padding.Right != r) top.Padding = new Thickness(24, 18, r, 0); };   // in line with the page beside a scroll bar
            Grid.SetRow(scroll, 1); g.Children.Add(scroll);
            // the slim status bar: a running check's progress, the helper, and the live numbers
            var sb = new Border { Padding = new Thickness(24, 0, 24, 0), Height = 34 };
            var sd = new DockPanel { LastChildFill = true };
            statusRight = new TextBlock { FontSize = 11.5, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(statusRight, Dock.Right); sd.Children.Add(statusRight);
            statusLeft = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };   // the text trims when the window is narrow
            sd.Children.Add(statusLeft);
            sb.Child = sd; Grid.SetRow(sb, 2); g.Children.Add(sb);
            root.Children.Add(g);
            return root;
        }
        DockPanel bar; StackPanel head; Button diagnose;
        ToggleButton gear; TextBlock statusRight; DockPanel statusLeft;

        MenuItem MI(string text, string icon, Action act)
        {
            var mi = new MenuItem { Header = text, Icon = icon == null ? null : Icons.Make(icon, 13, Ui.Res("Text")) };
            if (act != null) mi.Click += (s, e) => act();
            return mi;
        }
        // the bar's "More": the rarer things (each is also on its page)
        ContextMenu MoreMenu()
        {
            var m = new ContextMenu();
            var dg = MI(E.Diagnosing ? "Checking..." : "Diagnose now", "stethoscope", () => { E.StartDiagnosis(); Go("diagnose"); }); dg.IsEnabled = !E.Diagnosing; m.Items.Add(dg);
            m.Items.Add(new Separator());
            m.Items.Add(MI("Ping history per game", "gamepad", () => Go("games")));
            m.Items.Add(MI("Per-app history", "chart-column", () => Go("app-history")));
            m.Items.Add(MI("Outage log", "ban", () => Go("outages")));
            m.Items.Add(MI("Share a connection report", "copy", () => Go("report")));
            m.Items.Add(new Separator());
            m.Items.Add(MI("Open the history folder", "folder-open", () => c.OpenFolder(Paths.LocalDir)));
            m.Items.Add(MI("Crash reports", "folder-open", () => c.OpenFolder(Crash.Dir)));
            m.Items.Add(MI("Check for updates", "arrows-rotate", () => { c.CheckForUpdate(true); Go("settings"); }));
            m.Items.Add(new Separator());
            m.Items.Add(MI("Settings", "gear", () => Go("settings")));
            return m;
        }

        // the bottom bar, once a second
        void UpdateStatus()
        {
            if (statusLeft == null) return;
            statusLeft.Children.Clear();
            var d = E.Diag;
            if (E.Diagnosing && d != null)
            {
                var track = new Border { Width = 90, Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Res("PanelHi"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                track.Child = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Accent.FillBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(3, 0.9 * d.Progress) };
                DockPanel.SetDock(track, Dock.Left); statusLeft.Children.Add(track);
                statusLeft.Children.Add(StatusText("Checking your connection - " + d.Progress + "%"));
            }
            else if (E.LoadChecking && E.Load != null)
            {
                var ld = E.Load;
                var track = new Border { Width = 90, Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Res("PanelHi"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                track.Child = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Accent.FillBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(3, 0.9 * ld.Progress) };
                DockPanel.SetDock(track, Dock.Left); statusLeft.Children.Add(track);
                statusLeft.Children.Add(StatusText((ld.Upload ? "Checking upload under load - " : "Checking under load - ") + ld.Progress + "%"));
            }
            else
            {
                var parts = new List<string>();
                var v = E.LastVerdict; if (v != null) parts.Add("Last check " + (v.When.Year > 2000 ? v.When.ToString("HH:mm", Inv) : "") + ": " + v.Title);
                if (E.Helper.State == HelperStates.On) parts.Add("Per-app bandwidth on");
                if (E.Gaming) parts.Add((E.GameName ?? "A full-screen app") + " running - alerts wait");
                statusLeft.Children.Add(StatusText(string.Join("   ·   ", parts)));
            }
            var m = E.Main; var ms = m == null ? null : m.Stats(60, Now());
            statusRight.Text = "Down " + Engine.Speed(E.Rates.ActiveDownKBps) + "   ·   Up " + Engine.Speed(E.Rates.ActiveUpKBps) + (ms != null && ms.Replied ? "   ·   Ping " + Classifier.Ms(ms.P50) : "");
        }
        TextBlock StatusText(string text) { return new TextBlock { Text = text, FontSize = 11.5, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; }

        public void Refresh()
        {
            if (body == null) return;
            try { UpdateStatus(); } catch { }
            if (IsVisible && Keyboard.FocusedElement is TextBox) return;
            foreach (var b in nav.Children.OfType<ToggleButton>()) b.IsChecked = (string)b.Tag == Page;
            if (gear != null) gear.IsChecked = Page == "settings";
            helperSeen = E.Helper.State;
            var sp = new StackPanel { Margin = new Thickness(24, 0, 24, 28), MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Stretch };
            try
            {
                switch (Page)
                {
                    case "apps": AppsPage(sp); break;
                    case "ping": PingPage(sp); break;
                    case "diagnose": DiagnosePage(sp); break;
                    case "timeline": TimelinePage(sp); break;
                    case "history": HistoryPage(sp); break;
                    case "settings": SettingsPage(sp); break;
                    case "report": ReportPage(sp); break;
                    default: OverviewPage(sp); break;
                }
            }
            catch (Exception e) { sp.Children.Add(Ui.Small("Couldn't draw this page: " + e.Message)); }
            // 1.7: the title (with the way back over it on a detail page) moves into the row that doesn't scroll
            head.Children.Clear();
            int at = -1; for (int i = 0; i < sp.Children.Count && i < 2; i++) if (Equals(((FrameworkElement)sp.Children[i]).Tag, "title")) at = i;
            for (; at >= 0; at--) { var x = sp.Children[0]; sp.Children.RemoveAt(0); head.Children.Add(x); }
            diagnose.Style = Ui.St(Page == "overview" || Page == "apps" || Page == "ping" || Page == "timeline" ? "Accent" : "Btn");   // the other pages have a main action of their own
            bar.MaxWidth = sp.MaxWidth;   // the narrower pages (Settings, the report) keep the title in line
            body.Content = sp;
        }

        // ---------------- little builders
        static TextBlock H1(string text, string sub, StackPanel into) { return H1(text, sub, into, null); }
        // v1.1: the page title (22 px), its muted line, and an optional quiet action on the right
        static TextBlock H1(string text, string sub, StackPanel into, FrameworkElement action)
        {
            var d = new DockPanel { Tag = "title", Margin = new Thickness(0, 0, 0, 3) };
            if (action != null) { action.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(action, Dock.Right); d.Children.Add(action); }
            d.Children.Add(new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            into.Children.Add(d);
            var s = Ui.Small(sub ?? ""); s.Margin = new Thickness(0, 0, 0, 18); s.FontSize = 12; s.MaxWidth = 820; s.HorizontalAlignment = HorizontalAlignment.Left; into.Children.Add(s); return s;
        }
        static Border Note(string text, string icon, bool warn)
        {
            var b = new Border { Background = Ui.Res("PanelHi"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 8, 0, 0) };
            var d = new DockPanel();
            var ic = Icons.Make(icon, 13, warn ? Pal.B("#FFB060") : Ui.Res("Muted")); ic.Margin = new Thickness(0, 1, 10, 0); ic.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
            d.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Foreground = warn ? Pal.B("#FFB060") : Ui.Res("Muted") });
            b.Child = d; return b;
        }
        static FrameworkElement Bullet(string icon, string text, Brush color)
        {
            var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var ic = Icons.Make(icon, 10, color); ic.Margin = new Thickness(0, 3, 8, 0); ic.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
            d.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
            return d;
        }
        static FrameworkElement Row(string label, string value, string icon)
        {
            var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3), LastChildFill = true };
            if (icon != null) { var ic = Icons.Make(icon, 13, Ui.Res("Muted")); ic.Margin = new Thickness(0, 2, 9, 0); ic.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic); }
            var l = new TextBlock { Text = label, Width = 150, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Top }; DockPanel.SetDock(l, Dock.Left); d.Children.Add(l);
            d.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap });
            return d;
        }
        static FrameworkElement Stat(string label, string value, Brush color)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 28, 0), MinWidth = 70 };
            sp.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Muted") });
            sp.Children.Add(new TextBlock { Text = value, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = color ?? Ui.Res("Text"), Margin = new Thickness(0, 2, 0, 0) });
            return sp;
        }
        // v1.1: a dashboard tile - label, a big number, a muted line and (optionally) a sparkline. Panel surface, no border.
        static Border Tile(string label, string value, string unit, string sub, Brush valueColor, Graph spark)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Muted") });
            var v = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            v.Children.Add(new TextBlock { Text = value, FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = valueColor ?? Ui.Res("Text") });
            if (!string.IsNullOrEmpty(unit)) v.Children.Add(new TextBlock { Text = " " + unit, FontSize = 13, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5) });
            sp.Children.Add(v);
            sp.Children.Add(new TextBlock { Text = sub ?? "", FontSize = 11.5, Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
            if (spark != null) { spark.Margin = new Thickness(0, 10, 0, 0); sp.Children.Add(spark); }
            return new Border { Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 14, 18, 14), Child = sp };
        }
        // equal columns with an 12 px gap (the tiles row)
        static Grid Columns(params UIElement[] items)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            for (int i = 0; i < items.Length; i++)
            {
                if (i > 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(items[i], i * 2); g.Children.Add(items[i]);
            }
            return g;
        }
        static Graph Spark(double[] values, Brush stroke, double minMax)
        {
            return new Graph { Spark = true, Height = 34, Points = values.Length, MinMax = minMax, Series = { new GraphSeries { Values = values, Stroke = stroke, Fill = true, Thickness = 1.4 } } };
        }
        // the loss tile's strip: a thin bar for each lost ping in the last 2 minutes, on a quiet baseline
        static Graph LossStrip(double[] lost) { var g = Spark(lost, Bad, 1); g.Bars = true; g.Lines.Add(new GraphLine { Value = 0.02, Brush = Ui.Res("PanelHi") }); return g; }
        static Brush DownBrush { get { return Pal.B("#6EB6FF"); } }
        static Brush UpBrush { get { return Pal.B("#F2A65A"); } }
        // v1.1: ping is a data colour (lilac), not the accent - the accent is kept for the main action, the open tab and progress
        static Brush PingBrush { get { return Pal.B("#B08CFF"); } }
        static Brush Good { get { return Pal.B("#6ED28C"); } }
        static Brush Warn { get { return Pal.B("#FFB060"); } }
        static Brush Bad { get { return Pal.B("#E05A64"); } }
        static string Mbps(long bps) { if (bps <= 0) return "-"; return bps >= 1000000000 ? (bps / 1e9).ToString(bps % 1000000000 == 0 ? "0" : "0.#", Inv) + " Gbps" : Math.Round(bps / 1e6).ToString(Inv) + " Mbps"; }
        static Graph SpeedGraph(Ring down, Ring up, double height)
        {
            return new Graph { Height = height, Points = 300, MinMax = 50, Format = v => v >= 1024 ? (v / 1024).ToString("0.#", Inv) + " MB/s" : Math.Round(v).ToString(Inv) + " KB/s", LeftLabel = "5 min ago", RightLabel = "now",
                Series = { new GraphSeries { Values = down.ToArray(), Stroke = DownBrush, Fill = true, Name = "down" }, new GraphSeries { Values = up.ToArray(), Stroke = UpBrush, Name = "up" } } };
        }
        static FrameworkElement Legend(params Tuple<string, Brush>[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var it in items)
            {
                sp.Children.Add(new Border { Width = 14, Height = 3, Background = it.Item2, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = it.Item1, FontSize = 11.5, Foreground = Ui.Res("Muted"), Margin = new Thickness(0, 0, 16, 0) });
            }
            return sp;
        }

        // ================================================================ Overview
        void OverviewPage(StackPanel sp)
        {
            H1("Overview", "What your connection is doing right now. Measured on this PC; nothing is sent anywhere.", sp);
            var act = E.Active; var ph = E.Physical;
            // the four tiles: download, upload, ping, loss
            var m = E.Main; var ms = m == null ? null : m.Stats(60, Now());
            var dn = E.Rates.ActiveDown.ToArray(); var upv = E.Rates.ActiveUp.ToArray();
            var where = act == null ? "no connection" : act.KindWord + " · now";
            var tDown = Tile("Download", SpeedNum(E.Rates.ActiveDownKBps), SpeedUnit(E.Rates.ActiveDownKBps), where, null, Spark(Tail(dn, 120), DownBrush, 50));
            var tUp = Tile("Upload", SpeedNum(E.Rates.ActiveUpKBps), SpeedUnit(E.Rates.ActiveUpKBps), where, null, Spark(Tail(upv, 120), UpBrush, 20));
            Border tPing, tLoss;
            if (ms != null && ms.Replied)
            {
                var pv = m.Samples(120, Now()); var vals = new double[120]; for (int i = 0; i < 120; i++) vals[i] = double.NaN;
                var lost = new double[120];
                foreach (var x in pv) { int i = 119 - (int)Math.Round((Now() - x.T).TotalSeconds); if (i >= 0 && i < 120) { vals[i] = x.Ms; lost[i] = double.IsNaN(x.Ms) ? 1 : 0; } }
                tPing = Tile("Ping", Math.Round(ms.P50).ToString(Inv), "ms", ShortLabel(m) + " · jitter " + Classifier.Ms(ms.Jitter), ms.P95 >= 100 ? Warn : null, Spark(vals, PingBrush, 20));
                tLoss = Tile("Packet loss", Classifier.Pct(ms.LossPct), null, "last minute · " + ms.Spikes + (ms.Spikes == 1 ? " spike" : " spikes"), ms.LossPct >= 2 ? Bad : ms.LossPct > 0 ? Warn : null, LossStrip(lost));
            }
            else
            {
                tPing = Tile("Ping", "-", null, m == null ? "nothing to ping" : "no replies yet", null, null);
                tLoss = Tile("Packet loss", "-", null, "last minute", null, null);
            }
            sp.Children.Add(Columns(tDown, tUp, tPing, tLoss));

            var live = new StackPanel();
            var lh = new DockPanel();
            var lg = Legend(Tuple.Create("Download", DownBrush), Tuple.Create("Upload", UpBrush)); lg.Margin = new Thickness(0, 0, 0, 0); lg.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(lg, Dock.Right); lh.Children.Add(lg);
            lh.Children.Add(Ui.Label(act == null ? "NO CONNECTION" : "LIVE - " + act.KindWord.ToUpperInvariant() + (act.Shown != act.KindWord ? " (" + act.Shown + ")" : "") + " - LAST 5 MINUTES"));
            live.Children.Add(lh);
            live.Children.Add(SpeedGraph(E.Rates.ActiveDown, E.Rates.ActiveUp, 170));
            sp.Children.Add(Ui.Card(live));

            var con = new StackPanel(); con.Children.Add(Ui.Label("CONNECTION"));
            if (act == null) con.Children.Add(Row("Facing the internet", "nothing - no adapter has a route to the internet", "ban"));
            else con.Children.Add(Row("Facing the internet", (act.Shown != act.KindWord ? act.Shown + " - " : "") + act.KindWord + (act.SpeedBps > 0 && act.Kind != Kinds.Vpn ? ", " + Mbps(act.SpeedBps) + " link" : ""), act.Kind == Kinds.WiFi ? "wifi" : act.Kind == Kinds.Vpn ? "shield-halved" : "network-wired"));
            if (act != null && act.Kind == Kinds.Vpn && ph != null && ph != act) con.Children.Add(Row("Underneath", ph.Name + " (" + ph.KindWord + ")", ph.Kind == Kinds.WiFi ? "wifi" : "network-wired"));
            var w = E.Wifi;
            if (ph != null && ph.Kind == Kinds.WiFi)
            {
                if (w == null || (!w.Connected && w.Hidden == null)) con.Children.Add(Row("Wi-Fi", "connected (details not available yet)", "wifi"));
                else if (w.Hidden != null) { con.Children.Add(Row("Wi-Fi", "connected - link " + Mbps(ph.SpeedBps), "wifi")); con.Children.Add(Note(w.Hidden, "lock", false)); }
                else
                {
                    var parts = new List<string>();
                    parts.Add((c.S.ShowNetworkName && !string.IsNullOrEmpty(w.Ssid) ? w.Ssid : "Wi-Fi") + " - signal " + w.SignalPct + "%" + (w.Rssi < 0 ? " (" + w.Rssi + " dBm)" : ""));
                    if (w.Band != null) parts.Add(w.Band); if (w.Channel > 0) parts.Add("channel " + w.Channel);
                    if (w.RxMbps > 0) parts.Add(Math.Round(w.RxMbps).ToString(Inv) + " Mbps down / " + Math.Round(w.TxMbps).ToString(Inv) + " up (link)");
                    con.Children.Add(Row("Wi-Fi", string.Join(" · ", parts), "wifi"));
                    if (w.Phy != null) con.Children.Add(Row("Standard", w.Phy, "tower-broadcast"));
                }
            }
            foreach (var eth in E.AdapterList.Where(a => a.Kind == Kinds.Ethernet && a.Up))
                con.Children.Add(Row("Ethernet", eth.Name + " - " + Mbps(eth.SpeedBps) + " link", "network-wired"));
            var v = E.Vpn;
            con.Children.Add(Row("Hallow VPN", !v.Running ? "not running" : v.Connected ? "connected" + (v.Tunnel != null ? " - " + v.Tunnel : "") + (v.Server != null ? " - " + v.Server : "") : v.Connecting ? "connecting..." : "not connected", "shield-halved"));
            var t = E.Torrents;
            con.Children.Add(Row("Hallow Torrents", !t.Running ? "not running" : Engine.Speed(t.DownKBps) + " down, " + Engine.Speed(t.UpKBps) + " up" + (t.Active > 0 ? " (" + t.Active + " active)" : ""), "download"));
            if (E.Gaming) con.Children.Add(Row("Gaming", E.GameName != null ? E.GameName + " is running - alerts wait until it ends" : "a full-screen app is in front - alerts wait", "gamepad"));
            sp.Children.Add(Ui.Card(con));

            var all = new StackPanel(); all.Children.Add(Ui.Label("EVERY ADAPTER"));
            var list = E.Rates.List().Where(r => r.Info != null && (r.Info.Up || r.TotalDownBytes > 0)).OrderByDescending(r => r.Info.Id == (act == null ? null : act.Id)).ThenByDescending(r => r.Info.Up).ThenBy(r => r.Info.Name).ToList();
            if (list.Count == 0) all.Children.Add(Ui.Small("No adapters with traffic counters yet."));
            foreach (var r in list)
            {
                var g = new Grid { Margin = new Thickness(0, 4, 0, 6) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                var info = new StackPanel();
                info.Children.Add(Icons.WithText(r.Info.Kind == Kinds.WiFi ? "wifi" : r.Info.Kind == Kinds.Vpn ? "shield-halved" : "network-wired", r.Info.Shown + (act != null && r.Info.Id == act.Id ? "  (internet)" : ""), 13, Ui.Res("Muted")));
                info.Children.Add(Ui.Small(!r.Info.Up ? "not connected" : Engine.Speed(Last(r.Down)) + " down · " + Engine.Speed(Last(r.Up)) + " up"));
                info.Children.Add(Ui.Small("This session: " + Engine.Bytes(r.TotalDownBytes) + " down, " + Engine.Bytes(r.TotalUpBytes) + " up"));
                g.Children.Add(info);
                var gr = SpeedGraph(r.Down, r.Up, 54); gr.LeftLabel = null; Grid.SetColumn(gr, 1); g.Children.Add(gr);
                all.Children.Add(g);
            }
            sp.Children.Add(Ui.Card(all));
        }
        static double[] Tail(double[] a, int n) { if (a.Length <= n) return a; var r = new double[n]; Array.Copy(a, a.Length - n, r, 0, n); return r; }
        static double Last(Ring r) { var v = r.Last; return double.IsNaN(v) ? 0 : v; }
        static string SpeedNum(double kbps) { return kbps >= 1024 ? (kbps / 1024).ToString(kbps >= 10240 ? "0" : "0.0", Inv) : Math.Round(kbps).ToString(Inv); }
        static string SpeedUnit(double kbps) { return kbps >= 1024 ? "MB/s" : "KB/s"; }
        static string ShortLabel(PingSeries s) { return s.Key == TargetKeys.Game ? "game server" : s.Key == TargetKeys.Public ? s.Target.ToString() : s.Key == TargetKeys.Router ? "router" : "DNS"; }

        // ================================================================ Apps
        void AppsPage(StackPanel sp)
        {
            var rows = E.AppsNow ?? new List<AppRow>();
            var helperOn = E.Helper.State == HelperStates.On;
            if (AppDetail != null) { var r = rows.FirstOrDefault(x => x.Key == AppDetail); if (r != null) { AppDetailPage(sp, r, helperOn); return; } AppDetail = null; }
            H1("Apps", "Which apps have network connections right now" + (helperOn ? ", and how much each one sends and receives." : "."), sp);
            if (!helperOn)
                sp.Children.Add(Note(E.EStatsOn ? "TCP bytes come from Windows' extended TCP statistics (switched on by something else on this PC). For live speeds of every app, including UDP games and voice, switch on per-app bandwidth in Settings."
                    : "Showing connections per app. Windows only tells apps without admin rights WHO is connected, not how much they send - for live speeds per app, switch on per-app bandwidth in Settings (it asks Windows for permission each time).", "circle-info", false));
            var sorts = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
            sorts.Children.Add(new TextBlock { Text = "Sort by", Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            foreach (var s in new[] { Tuple.Create(AppSorts.Connections, "Connections"), Tuple.Create(AppSorts.Down, "Download"), Tuple.Create(AppSorts.Up, "Upload"), Tuple.Create(AppSorts.Total, "This session"), Tuple.Create(AppSorts.Name, "Name") })
            {
                var id = s.Item1;
                var b = new SwitchToggle { Content = s.Item2, Style = Ui.St("Pill"), IsChecked = AppSort == id, Margin = new Thickness(0, 0, 4, 0) };
                b.Click += (o, e) => { AppSort = id; Refresh(); };
                sorts.Children.Add(b);
            }
            sp.Children.Add(sorts);
            var list = new StackPanel();
            var head = AppGrid(); AddCell(head, 1, "App", true); AddCell(head, 2, "Connections", true); AddCell(head, 3, "Down", true); AddCell(head, 4, "Up", true); AddCell(head, 5, "This session", true);
            head.Margin = new Thickness(10, 0, 10, 6); list.Children.Add(head);
            foreach (var r in AppBook.Sort(rows, AppSort))
            {
                var g = AppGrid();
                var icon = AppIcon(r); g.Children.Add(icon);
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var nl = new StackPanel { Orientation = Orientation.Horizontal };
                nl.Children.Add(new TextBlock { Text = r.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 230 });
                if (r.IsGame) nl.Children.Add(Chip("game"));
                if (r.Pids.Count > 1) nl.Children.Add(new TextBlock { Text = "  " + r.Pids.Count + " processes", FontSize = 11, Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center });
                name.Children.Add(nl);
                Grid.SetColumn(name, 1); g.Children.Add(name);
                AddCell(g, 2, r.Tcp + " TCP · " + r.Udp + " UDP · " + r.RemoteHosts.Count + (r.RemoteHosts.Count == 1 ? " host" : " hosts"), false);
                AddCell(g, 3, r.HaveBytes && helperOn ? Engine.Speed(r.DownBps / 1024) : "-", false);
                AddCell(g, 4, r.HaveBytes && helperOn ? Engine.Speed(r.UpBps / 1024) : "-", false);
                AddCell(g, 5, r.HaveBytes ? Engine.Bytes(r.TotalDown) + " / " + Engine.Bytes(r.TotalUp) : "-", false);
                var b = new Button { Content = g, Style = Ui.St("Row"), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 2), ToolTip = "Show " + r.Name + "'s connections" };
                var key = r.Key; b.Click += (o, e) => { AppDetail = key; Refresh(); };
                list.Children.Add(b);
            }
            if (rows.Count == 0) list.Children.Add(Ui.Small("No app has a connection right now."));
            sp.Children.Add(Ui.Card(list));
            sp.Children.Add(Ui.Small("Connections are read from Windows' TCP and UDP tables every 2 seconds while this page is open. \"This session\" = since per-app bandwidth was switched on" + (E.EStatsOn && !helperOn ? " (or, from TCP statistics, since each connection opened)" : "") + "."));
        }
        static Grid AppGrid()
        {
            var g = new Grid();
            foreach (var w in new[] { 34.0, 0, 200, 90, 90, 150 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });   // v1.1: the name takes the room left
            return g;
        }
        static void AddCell(Grid g, int col, string text, bool head)
        {
            var t = new TextBlock { Text = head ? text.ToUpperInvariant() : text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = head ? Ui.Res("Muted") : Ui.Res("Text"), FontSize = head ? 10.5 : 12.5, FontWeight = head ? FontWeights.SemiBold : FontWeights.Normal };
            Grid.SetColumn(t, col); g.Children.Add(t);
        }
        static FrameworkElement Chip(string text)
        {
            return new Border { Background = Ui.Res("PanelHi"), CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Muted") } };
        }
        static readonly Dictionary<string, ImageSource> iconCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        FrameworkElement AppIcon(AppRow r)
        {
            ImageSource src = null;
            if (!c.SnapMode && !Paths.TestMode && r.Path != null && File.Exists(r.Path))
            {
                if (!iconCache.TryGetValue(r.Path, out src))
                {
                    try
                    {
                        using (var ic = System.Drawing.Icon.ExtractAssociatedIcon(r.Path))
                        { src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); src.Freeze(); }
                    }
                    catch { src = null; }
                    iconCache[r.Path] = src;
                }
            }
            if (src != null) return new Image { Source = src, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            return Letter(r.Key, r.Name);
        }
        // a letter tile (made-up apps, system processes, games, or no icon)
        static FrameworkElement Letter(string key, string name)
        {
            var hues = new[] { "#6EB6FF", "#F2A65A", "#B08CFF", "#4FD1C5", "#6ED28C", "#E05A64" };
            int h = 0; foreach (var ch in key ?? "") h = (h * 31 + ch) & 0x7FFFFFFF;
            var col = hues[h % hues.Length];
            return new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), Background = Pal.Tint(70, col), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1).ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Pal.B(col), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        }

        void AppDetailPage(StackPanel sp, AppRow r, bool helperOn)
        {
            var back = Ui.Ghost("All apps", "Back to the list", () => { AppDetail = null; Refresh(); }); back.HorizontalAlignment = HorizontalAlignment.Left; back.Margin = new Thickness(-10, -6, 0, 8);
            sp.Children.Add(back);
            H1(r.Name, (r.IsGame ? "The game that's running. " : "") + r.Pids.Count + (r.Pids.Count == 1 ? " process" : " processes") + " · " + r.Tcp + " TCP connections · " + r.Udp + " UDP ports" + (r.Path != null ? " · " + r.Path : ""), sp);
            if (helperOn && r.HaveBytes)
            {
                var st = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
                st.Children.Add(Stat("Download now", Engine.Speed(r.DownBps / 1024), DownBrush)); st.Children.Add(Stat("Upload now", Engine.Speed(r.UpBps / 1024), UpBrush));
                st.Children.Add(Stat("This session", Engine.Bytes(r.TotalDown) + " down / " + Engine.Bytes(r.TotalUp) + " up", null));
                sp.Children.Add(st);
            }
            var card = new StackPanel(); card.Children.Add(Ui.Label("REMOTE ENDS"));
            var tools = new WrapPanel { Margin = new Thickness(-10, -4, 0, 8) };
            var lookup = Ui.Ghost("Look up names", "Asks your DNS server for each address's name (reverse DNS) - only when you click", () => LookUpNames(r)); tools.Children.Add(lookup);
            if (c.S.CustomTarget != null) { var stop = Ui.Ghost("Stop pinging it", "Go back to finding the game's server automatically", () => { c.S.CustomTarget = null; c.S.Save(); E.UpdateTargets(); Refresh(); }); stop.Margin = new Thickness(4, 0, 0, 0); tools.Children.Add(stop); }
            // 1.2: an upload limit (a Windows QoS policy - explained, and Windows asks, before anything changes)
            string why; var exe = QosLimits.ExeFor(r.Path, r.Key, out why); var lim = c.LimitOf(exe); var appName = r.Name;
            var lb = Ui.Ghost(c.LimitBusy ? "Waiting for Windows..." : lim != null ? "Upload limit: " + Engine.Speed(lim.KBps) : "Limit uploads...", why ?? (lim != null ? "Change or remove the limit" : "Cap how fast this app sends, with a Windows QoS policy - explained first, and Windows asks for permission"), () => AskLimit(appName, exe));
            lb.IsEnabled = exe != null && !c.LimitBusy; lb.Margin = new Thickness(4, 0, 0, 0); ToolTipService.SetShowOnDisabled(lb, true); tools.Children.Add(lb);
            card.Children.Add(tools);
            if (c.LimitProblem != null) { var lp = Note(c.LimitProblem, "triangle-exclamation", true); lp.Margin = new Thickness(0, 0, 0, 10); card.Children.Add(lp); }
            var eps = r.Endpoints.Where(e => e.Remote != null && !Addr.IsLoopback(e.Remote)).OrderByDescending(e => e.DownBps + e.UpBps).ThenBy(e => e.Udp).ThenBy(e => e.Remote.ToString(), StringComparer.Ordinal).ToList();
            var ms = E.UdpGuess.Match;
            if (r.IsGame && !helperOn && ms != null) { var mn = Note("Match socket: the game opened UDP port " + ms.LocalPort + " at " + ms.Since.ToString("HH:mm", Inv) + ", after it started - that's usually the match. Windows doesn't say where it sends without the helper; " + (E.GameTarget != null && E.GameTarget.How == "match" ? "the connection that opened with it (" + E.GameTarget.Ip + ") is pinged as the likely match server." : "no connection opened with it, so there's no address to ping."), "gamepad", false); mn.Margin = new Thickness(0, 0, 0, 10); card.Children.Add(mn); }
            if (eps.Count == 0) card.Children.Add(Ui.Small(r.Udp > 0 && !helperOn ? "Only UDP ports - Windows' UDP table doesn't say who they talk to. With per-app bandwidth on, the helper sees UDP remote ends too." : "No remote ends right now."));
            foreach (var e in eps.Take(60))
            {
                var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                foreach (var wd in new[] { 46.0, 250, 110, 150, 120 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(wd) });
                AddCell(g, 0, e.Udp ? "UDP" : "TCP", true);
                string name; lock (rdns) rdns.TryGetValue(e.Remote.ToString(), out name);
                var who = new StackPanel(); who.Children.Add(new TextBlock { Text = (e.Remote.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "[" + e.Remote + "]" : e.Remote.ToString()) + ":" + e.RemotePort, FontFamily = new FontFamily("Consolas"), FontSize = 12 });
                if (name != null) who.Children.Add(new TextBlock { Text = name, FontSize = 11, Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(who, 1); g.Children.Add(who);
                AddCell(g, 2, e.State ?? "", false);
                AddCell(g, 3, e.DownBps + e.UpBps > 0 ? Engine.Speed(e.DownBps / 1024) + " / " + Engine.Speed(e.UpBps / 1024) : "", false);
                var ip = e.Remote.ToString();
                var pb = Ui.Ghost("Ping this", "Ping this address continuously as \"your pick\" on the Ping page (instead of the automatic game server)", () => { c.S.CustomTarget = ip; c.S.Save(); E.UpdateTargets(); Go("ping"); });
                pb.Padding = new Thickness(8, 4, 8, 4); pb.HorizontalAlignment = HorizontalAlignment.Left; pb.IsEnabled = Addr.IsPublic(e.Remote) || Addr.IsPrivate(e.Remote);
                Grid.SetColumn(pb, 4); g.Children.Add(pb);
                card.Children.Add(g);
            }
            sp.Children.Add(Ui.Card(card));
            sp.Children.Add(Ui.Small("Addresses are shown as numbers. \"Look up names\" asks your DNS server once for each (that's the only time Hallow Net looks anything up)."));
        }
        void LookUpNames(AppRow r)
        {
            if (c.SnapMode || Paths.TestMode) return;
            var ips = r.Endpoints.Where(e => e.Remote != null && Addr.IsPublic(e.Remote)).Select(e => e.Remote).Distinct().Take(40).ToList();
            new Thread(() =>
            {
                foreach (var ip in ips)
                {
                    string n; try { n = Dns.GetHostEntry(ip).HostName; } catch { n = "(no name)"; }
                    lock (rdns) rdns[ip.ToString()] = n;
                }
                Dispatcher.BeginInvoke(new Action(Refresh));
            }) { IsBackground = true }.Start();
        }
        // snaps: names "looked up" from a made-up table
        public void SetNames(Dictionary<string, string> names) { lock (rdns) foreach (var kv in names) rdns[kv.Key] = kv.Value; }

        // ================================================================ Ping
        void PingPage(StackPanel sp)
        {
            H1("Ping", "Pings once a second (ICMP echo, like Windows' ping). p50 = typical, p95 = 95% of replies are faster, jitter = how much replies jump, loss = no reply within 1 s.", sp);
            var order = new[] { TargetKeys.Game, TargetKeys.Public, TargetKeys.Router, TargetKeys.Dns };
            var list = E.Pings.List().OrderBy(s => Array.IndexOf(order, s.Key)).ToList();
            if (E.Pings.Get(TargetKeys.Game) == null)
            {
                string why = !c.S.PingGame ? "Pinging the game's server is switched off in Settings." : E.GameKey == null ? "No game running. When one runs, Hallow Net finds the server it talks to and pings it here." :
                    "A game is running, but no server could be found: " + (E.Helper.State == HelperStates.On ? "it has no connection to a public address right now." : MatchWords() + "Windows' UDP table doesn't show remote addresses, and the game has no TCP connection to the internet that could be its server. Switch on per-app bandwidth (the helper sees UDP), or pick an address in Apps > the game > Ping this.");
                var wn = Note(why, "gamepad", false); wn.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(wn);
            }
            if (E.PublicIsAutoV6) { var v6 = Note("The public target is " + PublicPick.V6 + " (IPv6) instead of 1.1.1.1: " + E.V6Choice.Why.Substring(0, 1).ToLowerInvariant() + E.V6Choice.Why.Substring(1) + ". Switch this off in Settings > Ping targets.", "globe", false); v6.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(v6); }
            foreach (var s in list) sp.Children.Add(PingCard(s, 300));
            if (list.Count == 0) sp.Children.Add(Ui.Small("Nothing to ping - no connection."));
        }
        // 1.3: "It's in a match (UDP port 61240 since 21:38). " - when the game opened a match socket after it started (no helper)
        string MatchWords()
        {
            var m = E.UdpGuess.Match;
            return m == null ? "" : "it's in a match (it opened UDP port " + m.LocalPort + " at " + m.Since.ToString("HH:mm", Inv) + "), but ";
        }
        FrameworkElement PingCard(PingSeries s, int seconds)
        {
            var now = Now(); var st = s.Stats(60, now); var samples = s.Samples(seconds, now);
            var card = new StackPanel();
            var head = new DockPanel();
            var lab = new StackPanel { Orientation = Orientation.Horizontal };
            var lt = Icons.WithText(s.Key == TargetKeys.Game ? "gamepad" : s.Key == TargetKeys.Public ? "globe" : s.Key == TargetKeys.Router ? "house" : "server", s.Label, 14, Ui.Res("Muted"));
            foreach (var tb in ((Panel)lt).Children.OfType<TextBlock>()) { tb.FontSize = 14; tb.FontWeight = FontWeights.SemiBold; tb.Foreground = Ui.Res("Text"); }
            lab.Children.Add(lt);
            lab.Children.Add(new TextBlock { Text = "   " + s.Target, Foreground = Ui.Res("Muted"), FontFamily = new FontFamily("Consolas"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(lab); card.Children.Add(head);
            if (s.Key == TargetKeys.Game && s.How != null) { var hw = Ui.Small(new GameTarget { How = s.How }.Describe()); hw.Margin = new Thickness(0, 2, 0, 0); card.Children.Add(hw); }
            if (s.NoReply)
            {
                card.Children.Add(Note("This address doesn't answer ping. Many game servers ignore ping on purpose, so this says nothing about your connection - the router and public target above still do.", "circle-info", false));
                return Ui.Card(card);
            }
            var stats = new WrapPanel { Margin = new Thickness(0, 12, 0, 10) };
            stats.Children.Add(Stat("p50", Classifier.Ms(st.P50), null));
            stats.Children.Add(Stat("p95", Classifier.Ms(st.P95), st.P95 >= 100 ? Warn : null));
            stats.Children.Add(Stat("jitter", Classifier.Ms(st.Jitter), st.Jitter >= 15 ? Warn : null));
            stats.Children.Add(Stat("loss", Classifier.Pct(st.LossPct), st.LossPct >= 2 ? Bad : st.LossPct > 0 ? Warn : Good));
            stats.Children.Add(Stat("spikes (1 min)", st.Spikes.ToString(Inv), st.Spikes > 0 ? Warn : null));
            card.Children.Add(stats);
            // the graph: one point per second; losses as gaps with a marker
            var vals = new double[seconds]; var marks = new bool[seconds];
            for (int i = 0; i < seconds; i++) vals[i] = double.NaN;
            foreach (var x in samples) { int i = seconds - 1 - (int)Math.Round((now - x.T).TotalSeconds); if (i < 0 || i >= seconds) continue; vals[i] = x.Ms; if (x.Spike) marks[i] = true; }
            var g = new Graph { Height = 130, Points = seconds, MinMax = 20, Format = v => Math.Round(v).ToString(Inv) + " ms", LeftLabel = (seconds / 60) + " min ago", RightLabel = "now",
                Series = { new GraphSeries { Values = vals, Stroke = PingBrush, Fill = true, Marks = marks } },
                Lines = { new GraphLine { Value = st.P50, Label = "p50", Brush = Ui.Res("Muted") }, new GraphLine { Value = st.P95, Label = "p95", Brush = Warn } } };
            card.Children.Add(g);
            var lost = samples.Count(x => double.IsNaN(x.Ms));
            card.Children.Add(Legend(Tuple.Create("Reply time", PingBrush), Tuple.Create("Spike / 3 lost in a row", Bad)));
            if (lost > 0) card.Children.Add(Ui.Small(lost + " of the last " + samples.Count + " pings got no reply (the gaps)."));
            return Ui.Card(card);
        }

        // ================================================================ Diagnose
        void DiagnosePage(StackPanel sp)
        {
            H1("Is it my Wi-Fi, my internet or the game?", "One click, 20 seconds: your router, your ISP's first router, the public target and the game's server are pinged side by side, and Hallow Net says where the trouble starts.", sp);
            var d = E.Diag; var running = E.Diagnosing;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
            var b = new Button { Content = running ? "Checking..." : E.LastVerdict == null ? "Run the check" : "Run it again", Style = Ui.St("Accent"), Padding = new Thickness(18, 9, 18, 9), IsEnabled = !running && !E.LoadChecking };
            b.Click += (s, e) => { E.StartDiagnosis(); Refresh(); };
            row.Children.Add(b);
            if (running && d != null)
            {
                var prog = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
                var track = new Border { Width = 260, Height = 6, CornerRadius = new CornerRadius(3), Background = Ui.Res("PanelHi"), HorizontalAlignment = HorizontalAlignment.Left };
                track.Child = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Accent.FillBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(4, 2.6 * d.Progress) };
                prog.Children.Add(track);
                var st = Ui.Small(d.Step + " - " + d.Progress + "%"); st.Margin = new Thickness(0, 5, 0, 0); prog.Children.Add(st);
                row.Children.Add(prog);
            }
            else row.Children.Add(new TextBlock { Text = "20 seconds · nothing leaves this PC but the pings", Foreground = Ui.Res("Muted"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) });
            sp.Children.Add(row);
            if (!c.S.PublicOn) { var n = Note("The public target is switched off in Settings, so the check can't find your ISP's router or test the internet - only your router and the game's server.", "circle-info", true); n.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(n); }
            var v = E.LastVerdict;
            if (v != null && !running)
            {
                sp.Children.Add(VerdictCard(v, d));
                var share = Ui.Ghost("Share a connection report", "A plain-text summary with no addresses or names - for a support chat or a forum", () => Go("report")); share.HorizontalAlignment = HorizontalAlignment.Left; share.Margin = new Thickness(-10, -4, 0, 0);
                sp.Children.Add(share);
            }
            LoadSection(sp);
        }

        // 1.4: check under load (bufferbloat) - the user's own download, never one Hallow Net starts
        // 1.5: and the user's own upload (the send counter), its grade beside the download's, and the grade over the weeks (load.csv)
        void LoadSection(StackPanel sp)
        {
            var card = new StackPanel();
            card.Children.Add(Ui.Label("UNDER LOAD (BUFFERBLOAT)"));
            card.Children.Add(new TextBlock { Text = "Does ping rise when something downloads or uploads?", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap });
            var how = Ui.Small("Start a big download yourself - a Steam update or a game install - and click Check download, or a big upload - a cloud backup or a video upload - and click Check upload. Hallow Net uses the last quiet 20 seconds from before it (or measures 20 seconds first: keep it paused until it says go), then pings your router and the public target for 30 seconds while it runs. No speed-test server, and Hallow Net never downloads or uploads anything itself.");
            how.MaxWidth = 780; how.HorizontalAlignment = HorizontalAlignment.Left; how.Margin = new Thickness(0, 0, 0, 12); card.Children.Add(how);
            var ld = E.Load; var running = E.LoadChecking;
            bool upRunning = running && ld != null && ld.Upload, downRunning = running && !upRunning;
            // the two grades side by side: download | upload
            var grades = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            grades.Children.Add(GradeTile("DOWNLOAD", E.LastLoad, downRunning));
            grades.Children.Add(GradeTile("UPLOAD", E.LastUpload, upRunning));
            card.Children.Add(grades);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var b = new Button { Content = downRunning ? "Checking..." : "Check download", Style = Ui.St("Btn"), Padding = new Thickness(14, 7, 14, 7), IsEnabled = !running && !E.Diagnosing, ToolTip = "While your own download runs (a Steam update, a game install)" };
            b.Click += (s, e) => { E.StartLoadCheck(); Refresh(); };
            row.Children.Add(b);
            var bu = new Button { Content = upRunning ? "Checking..." : "Check upload", Style = Ui.St("Btn"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0), IsEnabled = !running && !E.Diagnosing, ToolTip = "While your own upload runs (a cloud backup, a video upload)" };
            bu.Click += (s, e) => { E.StartUploadCheck(); Refresh(); };
            row.Children.Add(bu);
            if (running && ld != null)
            {
                var prog = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
                var track = new Border { Width = 260, Height = 6, CornerRadius = new CornerRadius(3), Background = Ui.Res("PanelHi"), HorizontalAlignment = HorizontalAlignment.Left };
                track.Child = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Accent.FillBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(4, 2.6 * ld.Progress) };
                prog.Children.Add(track);
                var st = Ui.Small(ld.Step + " - " + ld.Progress + "%"); st.Margin = new Thickness(0, 5, 0, 0); st.MaxWidth = 420; prog.Children.Add(st);
                row.Children.Add(prog);
            }
            else row.Children.Add(new TextBlock { Text = "about 30 seconds (50 if it has to measure idle first)", Foreground = Ui.Res("Muted"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 300 });
            card.Children.Add(row);
            // the result: the latest finished check of the two
            var r = LatestLoad();
            if (r != null && !running) card.Children.Add(LoadResultView(r));
            var earlier = E.LoadList(); if (r != null && earlier.Count > 0 && earlier[earlier.Count - 1] == r) earlier.RemoveAt(earlier.Count - 1);
            if (earlier.Count > 0)
            {
                var past = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
                past.Children.Add(Ui.Label("EARLIER CHECKS UNDER LOAD"));
                earlier.Reverse();
                foreach (var x in earlier) past.Children.Add(Bullet("chevron-right", (x.When.Year > 2000 ? x.When.ToString("HH:mm", Inv) + "   " : "") + (x.Upload ? "Upload: " : "Download: ") + LoadClassifier.Short(x), Ui.Res("Muted")));
                card.Children.Add(past);
            }
            card.Children.Add(LoadWeeksView());
            var cardEl = Ui.Card(card); cardEl.Margin = new Thickness(0, 18, 0, 0);
            sp.Children.Add(cardEl);
        }
        // the latest finished check (download or upload); ties go to the one that just ran
        LoadResult LatestLoad()
        {
            LoadResult d = E.LastLoad, u = E.LastUpload;
            if (d == null) return u; if (u == null) return d;
            if (u.When != d.When) return u.When > d.When ? u : d;
            var ld = E.Load; return ld != null && ld.Result == u ? u : d;
        }
        static Brush GradeColor(string g) { return g == "A" || g == "B" ? Good : g == "C" || g == "D" ? Warn : g == "F" ? Bad : Ui.Res("Muted"); }
        static Border GradeBadge(string grade, double size)
        {
            Brush col = GradeColor(grade); var sc = col as SolidColorBrush;
            var badge = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 4), VerticalAlignment = VerticalAlignment.Center,
                Background = sc == null ? Ui.Res("PanelHi") : new SolidColorBrush(Color.FromArgb(40, sc.Color.R, sc.Color.G, sc.Color.B)) };
            if (grade != null) badge.Child = new TextBlock { Text = grade, FontSize = size / 2, FontWeight = FontWeights.Bold, Foreground = col, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            else { var ic = Icons.Make("circle-question", size / 2, col); ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; badge.Child = ic; }
            return badge;
        }
        // 1.5: "DOWNLOAD  [C]  +47 ms (the internet line) · 21:40" - one per direction, side by side
        FrameworkElement GradeTile(string label, LoadResult r, bool running)
        {
            var t = new Border { Background = Ui.Res("PanelHi"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 16, 10), Margin = new Thickness(0, 0, 10, 8), MinWidth = 250 };
            var d = new DockPanel();
            var badge = GradeBadge(r == null ? null : r.Grade, 34); badge.Margin = new Thickness(0, 0, 12, 0);
            if (r == null) badge.Child = new TextBlock { Text = "-", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Ui.Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(badge, Dock.Left); d.Children.Add(badge);
            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var lb = Ui.Label(label); lb.Margin = new Thickness(0, 0, 0, 2); txt.Children.Add(lb);
            string line = running ? "Checking now..." : r == null ? "Not checked yet" : r.Grade == null ? (r.NoLoad ? (r.Upload ? "No upload was running" : "No download was running") : "No grade") : (r.MostLost ? "Most pings lost" : "+" + Classifier.Ms(r.RiseMs)) + (r.Where == LoadWhere.Home ? " (at home)" : r.Where == LoadWhere.Line ? " (the internet line)" : "");
            txt.Children.Add(new TextBlock { Text = line, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (r != null && !running && r.When.Year > 2000) txt.Children.Add(new TextBlock { Text = (r.When.Date == Now().Date ? "today " : r.When.ToString("d MMM ", Inv)) + r.When.ToString("HH:mm", Inv), FontSize = 11, Foreground = Ui.Res("Muted") });
            d.Children.Add(txt); t.Child = d;
            return t;
        }
        // 1.5: the grade over the weeks - load.csv's checks, the typical check of each week (and its worst), download and upload
        FrameworkElement LoadWeeksView()
        {
            var box = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
            box.Children.Add(Ui.Label("OVER THE WEEKS"));
            var weeks = E.LoadBook.Weeks(8);
            if (weeks.Count == 0)
            {
                box.Children.Add(Ui.Small("Every check is kept (the last 500), so the grade can be followed over the weeks - nothing yet."));
                return box;
            }
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Action<int, int, UIElement> put = (rw, col, el) => { Grid.SetRow(el, rw); Grid.SetColumn(el, col); g.Children.Add(el); };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Func<string, TextBlock> head = s => { var h = Ui.Label(s); h.Margin = new Thickness(0, 0, 0, 6); return h; };
            put(0, 0, head("WEEK OF")); put(0, 1, head("DOWNLOAD")); put(0, 2, head("UPLOAD"));
            int i = 1;
            foreach (var w in weeks)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var wk = new TextBlock { Text = w.Start == LoadBook.WeekStart(Now()) ? "This week" : w.Start.ToString("d MMM", Inv), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
                put(i, 0, wk); put(i, 1, WeekCell(w.Down, false)); put(i, 2, WeekCell(w.Up, true));
                i++;
            }
            box.Children.Add(g);
            var n = Ui.Small("Typical = the middle check of that week. Kept in %LOCALAPPDATA%\\HallowNet\\load.csv (the last 500 checks) - on this PC only, never sent anywhere.");
            n.Margin = new Thickness(0, 8, 0, 0); box.Children.Add(n);
            return box;
        }
        FrameworkElement WeekCell(LoadWeekSide s, bool upload)
        {
            var d = new DockPanel { Margin = new Thickness(0, 4, 12, 4) };
            if (s.Checks == 0)
            {
                d.Children.Add(new TextBlock { Text = s.NoLoad > 0 ? "no " + (upload ? "upload" : "download") + " was running" : "-", Foreground = Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
                return d;
            }
            var badge = GradeBadge(s.Typical, 24); badge.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(badge, Dock.Left); d.Children.Add(badge);
            var words = (s.TypicalLost ? "most pings lost" : "+" + Classifier.Ms(s.TypicalRiseMs)) + " typical" + (s.Worst != s.Typical ? " · worst " + s.Worst : "") + " · " + s.Checks + (s.Checks == 1 ? " check" : " checks");
            d.Children.Add(new TextBlock { Text = words, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            return d;
        }
        FrameworkElement LoadResultView(LoadResult r)
        {
            var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            box.Children.Add(Ui.Label("RESULT · " + (r.Upload ? "UPLOAD" : "DOWNLOAD") + (r.When.Year > 2000 ? " · " + r.When.ToString("HH:mm", Inv) : "")));
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var badge = GradeBadge(r.Grade, 40); badge.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(badge, Dock.Left); head.Children.Add(badge);
            head.Children.Add(new TextBlock { Text = r.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            box.Children.Add(head);
            box.Children.Add(new TextBlock { Text = r.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19, Margin = new Thickness(0, 0, 0, 6), MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Left });
            if (!r.NoLoad && r.IdlePublic != null && r.IdlePublic.Answers && r.LoadedPublic != null)
            {
                var nums = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                Action<string, string> tile = (label, value) =>
                {
                    var t = new StackPanel { Margin = new Thickness(0, 0, 28, 6) };
                    t.Children.Add(Ui.Label(label));
                    t.Children.Add(new TextBlock { Text = value, FontSize = 18, FontWeight = FontWeights.SemiBold });
                    nums.Children.Add(t);
                };
                tile("IDLE MEDIAN", Classifier.Ms(r.IdlePublic.S.P50));
                tile("LOADED MEDIAN", r.LoadedPublic.Answers ? Classifier.Ms(r.LoadedPublic.S.P50) : "no answer");
                tile("RISE", r.MostLost ? "most lost" : "+" + Classifier.Ms(r.RiseMs));
                tile("GRADE", r.Grade ?? "-");
                tile(r.Upload ? "UPLOAD" : "DOWNLOAD", Engine.Speed(r.AvgDownKBps));
                box.Children.Add(nums);
            }
            var path = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            path.Children.Add(Ui.Label("IDLE AND UNDER LOAD"));
            foreach (var l in r.Lines) path.Children.Add(Bullet("chevron-right", l, Ui.Res("Muted")));
            box.Children.Add(path);
            var scale = Ui.Small("Grades by how much the median ping to the public target rises: A under 5 ms, B under 30, C under 60, D under 200, F 200 or more (or most pings lost).");
            scale.Margin = new Thickness(0, 8, 0, 0); box.Children.Add(scale);
            return box;
        }
        public FrameworkElement VerdictCard(Verdict v, DiagnosisRun d)
        {
            var card = new StackPanel();
            string icon; Brush col;
            switch (v.Kind)
            {
                case VerdictKinds.Good: icon = "circle-check"; col = Good; break;
                case VerdictKinds.Vpn: icon = "shield-halved"; col = Accent.Brush; break;
                case VerdictKinds.WiFi: icon = "wifi"; col = Warn; break;
                case VerdictKinds.Home: icon = "house"; col = Warn; break;
                case VerdictKinds.Isp: icon = "tower-broadcast"; col = Warn; break;
                case VerdictKinds.Internet: icon = "globe"; col = Warn; break;
                case VerdictKinds.Game: icon = "gamepad"; col = Warn; break;
                case VerdictKinds.Offline: icon = "ban"; col = Bad; break;
                default: icon = "circle-question"; col = Ui.Res("Muted"); break;
            }
            card.Children.Add(Ui.Label("RESULT" + (v.When.Year > 2000 ? " · " + v.When.ToString("HH:mm", Inv) : "")));
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var sc = col as SolidColorBrush; var badge = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = sc == null ? Ui.Res("PanelHi") : new SolidColorBrush(Color.FromArgb(40, sc.Color.R, sc.Color.G, sc.Color.B)) };
            var ic = Icons.Make(icon, 20, col); ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; badge.Child = ic;
            DockPanel.SetDock(badge, Dock.Left); head.Children.Add(badge);
            head.Children.Add(new TextBlock { Text = v.Title, FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            card.Children.Add(head);
            card.Children.Add(new TextBlock { Text = v.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19, Margin = new Thickness(0, 0, 0, 6), MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Left });
            if (v.VpnNote != null) card.Children.Add(Note(v.VpnNote, "shield-halved", false));
            var path = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            path.Children.Add(Ui.Label("ALONG THE WAY"));
            foreach (var l in v.Lines) path.Children.Add(Bullet("chevron-right", l, Ui.Res("Muted")));
            card.Children.Add(path);
            if (d != null && d.Hops.Count > 0)
            {
                var hops = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
                hops.Children.Add(Ui.Label("ROUTE TO THE PUBLIC TARGET (TTL PROBES)"));
                foreach (var h in d.Hops) hops.Children.Add(new TextBlock { Text = "hop " + h.Item1 + "   " + (h.Item2 == null ? "* (no answer)" : h.Item2 + "   " + Classifier.Ms(h.Item3)), FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = Ui.Res("Muted") });
                card.Children.Add(hops);
            }
            return Ui.Card(card);
        }

        // ================================================================ Timeline
        void TimelinePage(StackPanel sp)
        {
            var clear = Ui.Ghost("Clear", "Empty the timeline", () => { E.Alerts.Clear(); Refresh(); });
            H1("Timeline", "Spikes, packet loss, big downloads, network changes and checks from the last 24 hours. While you play, alerts land here instead of popping up; you get one summary when the game ends.", sp, clear);
            var ev = E.Alerts.List(); ev.Reverse();
            var card = new StackPanel();
            if (ev.Count == 0) card.Children.Add(Ui.Small("Nothing yet - that's good news."));
            DateTime? day = null;
            foreach (var e in ev.Take(300))
            {
                if (day != e.T.Date) { day = e.T.Date; var dl = Ui.Label(e.T.Date == Now().Date ? "TODAY" : e.T.ToString("dddd d MMMM", Inv).ToUpperInvariant()); dl.Margin = new Thickness(0, card.Children.Count == 0 ? 0 : 10, 0, 6); card.Children.Add(dl); }
                var d = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                var t = new TextBlock { Text = e.T.ToString("HH:mm:ss", Inv), Width = 70, Foreground = Ui.Res("Muted"), FontFamily = new FontFamily("Consolas"), FontSize = 12, VerticalAlignment = VerticalAlignment.Top }; DockPanel.SetDock(t, Dock.Left); d.Children.Add(t);
                var col = e.Kind == EventKinds.Loss || e.Kind == EventKinds.Offline ? Bad : e.Kind == EventKinds.Spike || e.Kind == EventKinds.Download ? Warn : Ui.Res("Muted");
                var ic = Icons.Make(e.Icon, 13, col); ic.Margin = new Thickness(0, 1, 10, 0); ic.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
                if (e.DuringGame) { var tg = Chip("during game"); DockPanel.SetDock(tg, Dock.Right); tg.VerticalAlignment = VerticalAlignment.Top; d.Children.Add(tg); }
                d.Children.Add(new TextBlock { Text = e.Text, TextWrapping = TextWrapping.Wrap });
                card.Children.Add(d);
            }
            sp.Children.Add(Ui.Card(card));
            sp.Children.Add(Ui.Small("Kept in %LOCALAPPDATA%\\HallowNet\\timeline.csv for 24 hours - on this PC only."));
        }

        // ================================================================ History
        void HistoryPage(StackPanel sp)
        {
            if (HistoryView == "games") { GamesPage(sp); return; }
            if (HistoryView == "apps") { AppHistoryPage(sp); return; }
            if (HistoryView == "outages") { OutagesPage(sp); return; }
            var folder = Ui.Ghost("Open the history folder", "%LOCALAPPDATA%\\HallowNet - history.csv and timeline.csv", () => c.OpenFolder(Paths.LocalDir));
            H1("History", "The last 24 hours, one point a minute: ping (95th percentile) and packet loss to the main target, and the average download / upload. Shaded = a game was running.", sp, folder);
            sp.Children.Add(HistoryTabs());
            var mins = E.History.List();
            long nowM = HistoryBook.MinuteOf(Now().ToUniversalTime());
            int n = HistoryBook.KeepMinutes;
            var p95 = new double[n]; var loss = new double[n]; var dn = new double[n]; var up = new double[n]; var gaming = new bool[n];
            for (int i = 0; i < n; i++) { p95[i] = loss[i] = dn[i] = up[i] = double.NaN; }
            foreach (var m in mins) { int i = n - 1 - (int)(nowM - m.Minute); if (i < 0 || i >= n) continue; p95[i] = m.PingP95; loss[i] = m.LossPct; dn[i] = m.DownKBps; up[i] = m.UpKBps; gaming[i] = m.Gaming; }
            var bands = new List<Tuple<int, int>>(); int st = -1;
            for (int i = 0; i <= n; i++) { bool on = i < n && gaming[i]; if (on && st < 0) st = i; if (!on && st >= 0) { bands.Add(Tuple.Create(st, i)); st = -1; } }
            var s1 = new StackPanel(); s1.Children.Add(Ui.Label("PING - 95% OF REPLIES WITHIN"));
            var valid = mins.Where(x => !double.IsNaN(x.PingP95)).ToList();
            if (valid.Count > 0)
            {
                var worst = valid.OrderByDescending(x => x.PingP95).First();
                var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                row.Children.Add(Stat("typical (median minute)", Classifier.Ms(PingStats.Percentile(valid.Select(x => x.PingP95).OrderBy(x => x).ToList(), 50)), null));
                row.Children.Add(Stat("worst minute", Classifier.Ms(worst.PingP95) + " at " + worst.Local.ToString("HH:mm", Inv), Warn));
                var lossy = mins.Count(x => !double.IsNaN(x.LossPct) && x.LossPct >= 2);
                row.Children.Add(Stat("minutes with loss >= 2%", lossy.ToString(Inv), lossy > 0 ? Warn : Good));
                s1.Children.Add(row);
            }
            s1.Children.Add(new Graph { Height = 140, Points = n, MinMax = 20, Format = v => Math.Round(v).ToString(Inv) + " ms", LeftLabel = "24 h ago", RightLabel = "now", Bands = bands, Series = { new GraphSeries { Values = p95, Stroke = PingBrush, Fill = true, Thickness = 1.2 } } });
            sp.Children.Add(Ui.Card(s1));
            var s2 = new StackPanel(); s2.Children.Add(Ui.Label("PACKET LOSS"));
            s2.Children.Add(new Graph { Height = 80, Points = n, MinMax = 5, Format = v => Math.Round(v).ToString(Inv) + "%", LeftLabel = "24 h ago", RightLabel = "now", Bars = true, Bands = bands, Series = { new GraphSeries { Values = loss, Stroke = Bad } } });
            sp.Children.Add(Ui.Card(s2));
            var s3 = new StackPanel(); s3.Children.Add(Ui.Label("DOWNLOAD / UPLOAD (AVERAGE PER MINUTE)"));
            s3.Children.Add(new Graph { Height = 120, Points = n, MinMax = 50, Format = v => v >= 1024 ? (v / 1024).ToString("0.#", Inv) + " MB/s" : Math.Round(v).ToString(Inv) + " KB/s", LeftLabel = "24 h ago", RightLabel = "now", Bands = bands,
                Series = { new GraphSeries { Values = dn, Stroke = DownBrush, Fill = true, Thickness = 1.2 }, new GraphSeries { Values = up, Stroke = UpBrush, Thickness = 1.2 } } });
            s3.Children.Add(Legend(Tuple.Create("Download", DownBrush), Tuple.Create("Upload", UpBrush), Tuple.Create("Game running", (Brush)Pal.Tint(110, "#8F959F"))));
            sp.Children.Add(Ui.Card(s3));
            
            sp.Children.Add(Ui.Small("Stored on this PC only (%LOCALAPPDATA%\\HallowNet\\history.csv): numbers per minute, no addresses, no names. Never sent anywhere."));
        }

        // 1.2: History's views - the last 24 hours, and ping per game; 1.3: per app
        FrameworkElement HistoryTabs()
        {
            var w = new WrapPanel { Margin = new Thickness(0, -6, 0, 14) };
            foreach (var v in new[] { Tuple.Create("day", "Last 24 hours"), Tuple.Create("games", "Per game"), Tuple.Create("apps", "Per app"), Tuple.Create("outages", "Outages") })
            {
                var id = v.Item1;
                var b = new SwitchToggle { Content = v.Item2, Style = Ui.St("Pill"), IsChecked = HistoryView == id, Margin = new Thickness(0, 0, 4, 0) };
                b.Click += (o, e) => { HistoryView = id; HistoryGame = null; Refresh(); };
                w.Children.Add(b);
            }
            return w;
        }
        static string Day(DateTime local) { return local.ToString("ddd d MMM", Inv); }
        static string Ms0(double v) { return double.IsNaN(v) ? "-" : Math.Round(v).ToString(Inv); }

        // ================================================================ 1.2: ping history per game
        void GamesPage(StackPanel sp)
        {
            var book = E.GameBook;
            if (HistoryGame != null) { var ses = book.Of(HistoryGame); if (ses.Count > 0) { GameDetailPage(sp, ses); return; } HistoryGame = null; }
            var sums = book.Summaries();
            Button action;
            if (book.CanUndo) action = Ui.Ghost("Undo clear", "Bring back the sessions you just cleared", () => { book.Undo(); c.SaveGames(); Refresh(); });
            else { action = Ui.Ghost("Clear...", "Remove every game's ping history from this PC (asks first)", () => ClearGames()); action.IsEnabled = sums.Count > 0; }
            H1("History", "Ping to each game's server, one session every time you play: averages, the worst sessions and the worst times of day.", sp, action);
            sp.Children.Add(HistoryTabs());
            var cur = book.Current;
            if (cur != null) { var n = Note("Recording " + cur.Name + " now (" + GameHistoryBook.Duration(Math.Max(1, cur.Length.TotalMinutes)) + " so far) - the session is added here when the game ends.", "gamepad", false); n.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(n); }
            if (!c.S.KeepGameHistory) { var n = Note("Ping history per game is switched off in Settings > Privacy - nothing new is recorded.", "circle-info", false); n.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(n); }
            var list = new StackPanel();
            var head = GameGrid(); AddCell(head, 1, "Game", true); AddCell(head, 2, "Average", true); AddCell(head, 3, "p95", true); AddCell(head, 4, "Loss", true); AddCell(head, 5, "Worst session", true);
            head.Margin = new Thickness(10, 0, 10, 6); list.Children.Add(head);
            foreach (var g in sums)
            {
                var row = GameGrid();
                row.Children.Add(Letter(g.Key, g.Name));
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                name.Children.Add(new TextBlock { Text = g.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                name.Children.Add(new TextBlock { Text = g.Sessions + (g.Sessions == 1 ? " session" : " sessions") + " · " + GameHistoryBook.Duration(g.PlayMinutes) + " · last " + Day(g.LastPlayed.ToLocalTime()), FontSize = 11, Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(name, 1); row.Children.Add(name);
                AddCell(row, 2, Classifier.Ms(g.AvgMs), false); AddCell(row, 3, Classifier.Ms(g.P95), false);
                AddCell(row, 4, Classifier.Pct(g.LossPct), false);
                AddCell(row, 5, g.Worst == null ? "-" : Classifier.Ms(g.Worst.P95) + " · " + Day(g.Worst.LocalStart), false);
                var b = new Button { Content = row, Style = Ui.St("Row"), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 2), ToolTip = "Show " + g.Name + "'s sessions and worst times" };
                var key = g.Key; b.Click += (o, e) => { HistoryGame = key; Refresh(); };
                list.Children.Add(b);
            }
            if (sums.Count == 0) list.Children.Add(Ui.Small(c.S.KeepGameHistory ? "No games yet. Play something with Hallow Net running and the ping to its server shows up here when the game ends." : "No games recorded."));
            sp.Children.Add(Ui.Card(list));
            sp.Children.Add(Ui.Small("Stored on this PC only (%LOCALAPPDATA%\\HallowNet\\games.csv): game names and ping numbers - no addresses. Never sent anywhere. Average = all replies; p95 = the typical session's 95th percentile."));
        }
        static Grid GameGrid()
        {
            var g = new Grid();
            foreach (var w in new[] { 34.0, 0, 90, 80, 70, 150 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            return g;
        }
        void ClearGames()
        {
            var n = E.GameBook.List().Count;
            if (!Dialog.Ask(this, "Clear the ping history for every game?", n + (n == 1 ? " session is" : " sessions are") + " removed from this PC. You can undo it until Hallow Net closes.", "Clear", "Keep them")) return;
            E.GameBook.Clear(); c.SaveGames(); Refresh();
        }

        void GameDetailPage(StackPanel sp, List<GameSession> ses)
        {
            var back = Ui.Ghost("All games", "Back to every game", () => { HistoryGame = null; Refresh(); }); back.HorizontalAlignment = HorizontalAlignment.Left; back.Margin = new Thickness(-10, -6, 0, 8);
            sp.Children.Add(back);
            var sum = E.GameBook.Summaries().First(x => x.Key == HistoryGame);
            int pub = ses.Count(x => x.Target == SessionTargets.Public);
            H1(sum.Name, sum.Sessions + (sum.Sessions == 1 ? " session" : " sessions") + " since " + ses[0].LocalStart.ToString("d MMMM", Inv) + ", " + GameHistoryBook.Duration(sum.PlayMinutes) + " played. " +
                (pub == ses.Count ? "Its server didn't answer ping, so these are pings to the public target while it ran." : pub > 0 ? "Pings to the game's server; sessions marked \"public target\" pinged the public target instead (no server answered)." : "Pings to the game's server while it ran."), sp);
            var w = sum.Worst;
            sp.Children.Add(Columns(
                Tile("Average ping", Ms0(sum.AvgMs), "ms", "every reply, all sessions", null, null),
                Tile("Typical p95", Ms0(sum.P95), "ms", "the middle session", sum.P95 >= 100 ? Warn : null, null),
                Tile("Packet loss", Classifier.Pct(sum.LossPct), null, sum.Lost + " of " + sum.Sent + " pings", sum.LossPct >= 2 ? Bad : sum.LossPct > 0 ? Warn : null, null),
                Tile("Worst session", w == null ? "-" : Ms0(w.P95), w == null ? null : "ms", w == null ? "" : "p95 · " + Day(w.LocalStart) + " " + w.LocalStart.ToString("HH:mm", Inv), w != null && w.P95 >= 100 ? Warn : null, null)));
            // p95 per session (the latest 30)
            var last = ses.Skip(Math.Max(0, ses.Count - 30)).ToList();
            var s1 = new StackPanel(); s1.Children.Add(Ui.Label("P95 PER SESSION" + (ses.Count > 30 ? " - THE LATEST 30" : "")));
            s1.Children.Add(new Graph { Height = 120, Points = Math.Max(last.Count, 8), MinMax = 20, Format = v => Math.Round(v).ToString(Inv) + " ms", LeftLabel = Day(last[0].LocalStart), RightLabel = "latest", Bars = true, Slots = true,
                Series = { new GraphSeries { Values = Pad(last.Select(x => x.P95).ToArray(), Math.Max(last.Count, 8)), Stroke = PingBrush } },
                Lines = { new GraphLine { Value = sum.P95, Label = "typical", Brush = Ui.Res("Muted") } } });
            sp.Children.Add(Ui.Card(s1));
            // worst times: the hours of the day, and the worst minutes
            var s2 = new StackPanel(); s2.Children.Add(Ui.Label("WORST TIMES"));
            var byHour = GameHistoryBook.ByHour(ses, d => d.ToLocalTime()); double wavg;
            var worstHrs = GameHistoryBook.WorstHours(byHour, out wavg);
            if (worstHrs != null)
            {
                var neg = byHour.Select(v => double.IsNaN(v) ? double.NaN : -v).ToArray(); double bavg; var bestHrs = GameHistoryBook.WorstHours(neg, out bavg);
                var tw = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                tw.Children.Add(Stat("worst time of day", worstHrs + " · " + Classifier.Ms(wavg), Warn));
                if (bestHrs != null && bestHrs != worstHrs) tw.Children.Add(Stat("best", bestHrs + " · " + Classifier.Ms(-bavg), Good));
                s2.Children.Add(tw);
                s2.Children.Add(new Graph { Height = 120, Points = 24, MinMax = 20, Format = v => Math.Round(v).ToString(Inv) + " ms", LeftLabel = "00:00", RightLabel = "23:00", Bars = true, Slots = true, Series = { new GraphSeries { Values = byHour, Stroke = PingBrush } } });
                s2.Children.Add(Ui.Small("Average p95 for each hour of the day you played (hours with less than 3 minutes of play are left out)."));
            }
            var wm = GameHistoryBook.WorstMinutes(ses, 5);
            if (wm.Count > 0)
            {
                var wl = Ui.Label("THE WORST MINUTES"); wl.Margin = new Thickness(0, 14, 0, 6); s2.Children.Add(wl);
                foreach (var m in wm)
                {
                    var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var t = new TextBlock { Text = Day(m.At.ToLocalTime()) + "  " + m.At.ToLocalTime().ToString("HH:mm", Inv), Width = 130, Foreground = Ui.Res("Muted"), FontFamily = new FontFamily("Consolas"), FontSize = 12 }; DockPanel.SetDock(t, Dock.Left); d.Children.Add(t);
                    var v = new TextBlock { Text = Classifier.Ms(m.P95), Width = 80, FontWeight = FontWeights.SemiBold, Foreground = m.P95 >= 100 ? Warn : Ui.Res("Text") }; DockPanel.SetDock(v, Dock.Left); d.Children.Add(v);
                    d.Children.Add(new TextBlock { Text = "p95 that minute, in a " + GameHistoryBook.Duration(m.Session.Length.TotalMinutes) + " session", Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });
                    s2.Children.Add(d);
                }
            }
            if (worstHrs == null && wm.Count == 0) s2.Children.Add(Ui.Small("Not enough play yet."));
            sp.Children.Add(Ui.Card(s2));
            // every session, newest first
            var s3 = new StackPanel(); s3.Children.Add(Ui.Label("SESSIONS"));
            var head = SessionGrid(); AddCell(head, 0, "Started", true); AddCell(head, 1, "Length", true); AddCell(head, 2, "Average", true); AddCell(head, 3, "p95", true); AddCell(head, 4, "Loss", true); AddCell(head, 5, "Worst reply", true);
            head.Margin = new Thickness(0, 0, 0, 6); s3.Children.Add(head);
            foreach (var x in ses.AsEnumerable().Reverse().Take(50))
            {
                var g = SessionGrid(); g.Margin = new Thickness(0, 4, 0, 4);
                AddCell(g, 0, Day(x.LocalStart) + " " + x.LocalStart.ToString("HH:mm", Inv), false); AddCell(g, 1, GameHistoryBook.Duration(x.Length.TotalMinutes), false);
                AddCell(g, 2, Classifier.Ms(x.AvgMs), false); AddCell(g, 3, Classifier.Ms(x.P95), false); AddCell(g, 4, Classifier.Pct(x.LossPct), false);
                var wr = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                wr.Children.Add(new TextBlock { Text = double.IsNaN(x.WorstMs) ? "-" : Classifier.Ms(x.WorstMs) + " at " + x.WorstAt.ToLocalTime().ToString("HH:mm", Inv), VerticalAlignment = VerticalAlignment.Center });
                if (x.Target == SessionTargets.Public) wr.Children.Add(Chip("public target"));
                Grid.SetColumn(wr, 5); g.Children.Add(wr);
                s3.Children.Add(g);
            }
            sp.Children.Add(Ui.Card(s3));
        }
        static Grid SessionGrid()
        {
            var g = new Grid();
            foreach (var w in new[] { 140.0, 100, 90, 80, 70, 0 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            return g;
        }
        static double[] Pad(double[] v, int n) { if (v.Length >= n) return v; var r = new double[n]; for (int i = 0; i < n; i++) r[i] = i < v.Length ? v[i] : double.NaN; return r; }

        // ================================================================ 1.3: per-app history (opt-in)
        static readonly string[] AppHues = { "#6EB6FF", "#F2A65A", "#B08CFF", "#4FD1C5", "#6ED28C" };
        void AppHistoryPage(StackPanel sp)
        {
            var book = E.AppHistory; var totals = book.Totals(); bool on = c.S.KeepAppHistory;
            Button action;
            if (book.CanUndo) action = Ui.Ghost("Undo delete", "Bring back the per-app history you just deleted", () => { book.Undo(); c.SaveApps(); Refresh(); });
            else { action = Ui.Ghost("Delete history...", "Remove the per-app history from this PC (asks first)", () => DeleteAppHistory()); action.IsEnabled = totals.Count > 0; }
            H1("History", "Which apps used your connection the most over the last 24 hours, minute by minute - the busiest 5 apps of every minute, from the per-app helper's numbers.", sp, action);
            sp.Children.Add(HistoryTabs());
            if (!on && totals.Count == 0)
            {
                // off (the default): what it would keep, and the one action that switches it on
                var off = new StackPanel(); off.Children.Add(Ui.Label("PER-APP HISTORY IS OFF"));
                off.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Text = "Switch it on to keep, for every minute, how much the busiest 5 apps downloaded and uploaded - so you can see later what was using your connection while you played. It's off until you switch it on because it stores app names." });
                foreach (var line in new[] {
                    "Kept for 24 hours in apps.csv on this PC - app names and byte counts, no addresses. Never sent anywhere, never shown to other Hallow apps.",
                    "Recorded only while per-app bandwidth (the helper) is on - Windows doesn't give bytes per app otherwise.",
                    "Delete history removes it at any time (asks first); switching it off stops recording." })
                    off.Children.Add(Bullet("lock", line, Ui.Res("Muted")));
                var go = new Button { Content = "Keep a per-app history", Style = Ui.St("Accent"), Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                go.Click += (s, e) => { c.S.KeepAppHistory = true; c.S.Save(); Refresh(); };
                off.Children.Add(go);
                sp.Children.Add(Ui.Card(off));
                return;
            }
            if (!on) { var n = Note("Per-app history is switched off in Settings > Privacy - nothing new is recorded. What's below stays until it's 24 hours old or you delete it.", "circle-info", false); n.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(n); }
            else if (E.Helper.State != HelperStates.On) { var n = Note("Per-app bandwidth (the helper) is off, so nothing new is recorded right now - switch it on in Settings.", "circle-info", false); n.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(n); }
            if (totals.Count == 0)
            {
                sp.Children.Add(Ui.Card(Ui.Small("Nothing recorded yet. With the helper on, the busiest apps show up here a minute at a time.")));
                return;
            }
            // the chart: the 5 busiest apps of the day, average KB/s (down + up) per minute; gaps = not among the busiest 5 that minute
            long nowM = HistoryBook.MinuteOf(Now().ToUniversalTime()); int n24 = AppHistoryBook.KeepMinutes;
            var top = totals.Take(AppHues.Length).ToList();
            var s1 = new StackPanel(); s1.Children.Add(Ui.Label("DOWNLOAD + UPLOAD PER APP (AVERAGE PER MINUTE)"));
            var g = new Graph { Height = 150, Points = n24, MinMax = 50, Format = v => v >= 1024 ? (v / 1024).ToString("0.#", Inv) + " MB/s" : Math.Round(v).ToString(Inv) + " KB/s", LeftLabel = "24 h ago", RightLabel = "now" };
            for (int i = 0; i < top.Count; i++) g.Series.Add(new GraphSeries { Values = book.Series(top[i].Key, nowM, n24), Stroke = Pal.B(AppHues[i]), Thickness = 1.3, Name = top[i].Name });
            s1.Children.Add(g);
            s1.Children.Add(Wrap((Panel)Legend(top.Select((t, i) => Tuple.Create(t.Name, (Brush)Pal.B(AppHues[i]))).ToArray())));
            sp.Children.Add(Ui.Card(s1));
            // the list: every app that was among the busiest, busiest first
            var list = new StackPanel(); list.Children.Add(Ui.Label("THE LAST 24 HOURS"));
            var head = AppHistGrid(); AddCell(head, 1, "App", true); AddCell(head, 2, "Downloaded", true); AddCell(head, 3, "Uploaded", true); AddCell(head, 4, "Busiest minute", true);
            head.Margin = new Thickness(0, 0, 0, 6); list.Children.Add(head);
            foreach (var t in totals.Take(40))
            {
                var row = AppHistGrid(); row.Margin = new Thickness(0, 5, 0, 5);
                row.Children.Add(Letter(t.Key, t.Name));
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                name.Children.Add(new TextBlock { Text = t.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                name.Children.Add(new TextBlock { Text = "among the busiest for " + GameHistoryBook.Duration(t.Minutes), FontSize = 11, Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(name, 1); row.Children.Add(name);
                AddCell(row, 2, Engine.Bytes(t.In), false); AddCell(row, 3, Engine.Bytes(t.Out), false);
                AddCell(row, 4, t.Busiest == null ? "-" : Engine.Speed(t.Busiest.Total / 60.0 / 1024) + " at " + t.Busiest.Local.ToString("HH:mm", Inv), false);
                list.Children.Add(row);
            }
            sp.Children.Add(Ui.Card(list));
            sp.Children.Add(Ui.Small("Stored on this PC only (%LOCALAPPDATA%\\HallowNet\\apps.csv): app names and bytes per minute for the busiest 5 apps, kept 24 hours - no addresses. Never sent anywhere or shared with other Hallow apps. Totals count only the minutes an app was among the busiest 5."));
        }
        // the legend's items in a WrapPanel, so five app names fit a narrow window
        static FrameworkElement Wrap(Panel legend)
        {
            var w = new WrapPanel { Margin = legend.Margin };
            var kids = legend.Children.Cast<UIElement>().ToList(); legend.Children.Clear();
            for (int i = 0; i + 1 < kids.Count; i += 2) { var pair = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) }; pair.Children.Add(kids[i]); pair.Children.Add(kids[i + 1]); w.Children.Add(pair); }
            return w;
        }
        static Grid AppHistGrid()
        {
            var g = new Grid();
            foreach (var w in new[] { 34.0, 0, 110, 110, 160 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            return g;
        }
        void DeleteAppHistory()
        {
            var mins = E.AppHistory.MinuteCount; var apps = E.AppHistory.Totals().Count;
            if (!Dialog.Ask(this, "Delete the per-app history?", "The busiest apps of " + mins + (mins == 1 ? " minute" : " minutes") + " (" + apps + (apps == 1 ? " app" : " apps") + ") are removed from this PC. You can undo it until Hallow Net closes - after that it's gone for good.", "Delete", "Keep it")) return;
            E.AppHistory.Clear(); c.SaveApps(); Refresh();
        }

        // ================================================================ 1.2: upload limits
        void AskLimit(string name, string exe)
        {
            if (exe == null || c.LimitBusy) return;
            var cur = c.LimitOf(exe);
            var k = LimitDialog.Ask(this, name, exe, cur == null ? 0 : cur.KBps);
            if (k < 0 || (k == 0 && cur == null)) return;
            c.SetLimit(exe, name, k, err => { if (err == null) c.Flash(k > 0 ? "upload" : "check", k > 0 ? name + " can now upload at most " + Engine.Speed(k) + "." : "The upload limit for " + name + " is gone.", 3); });
            Refresh();
        }

        // ================================================================ 1.2: share a connection report
        void ReportPage(StackPanel sp)
        {
            sp.MaxWidth = 900;
            if (ReportText == null) ReportText = c.Report();
            var again = Ui.Ghost("Refresh", "Make the report again with the latest numbers", () => { ReportText = null; Refresh(); });
            H1("Share a connection report", "A plain-text summary to paste into a support chat, a Discord channel or a forum post. It has no IP addresses, no Wi-Fi network names and no user or PC names - read it below before you share it.", sp, again);
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
            var save = new Button { Content = "Save as a text file...", Style = Ui.St("Accent"), Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 0, 8, 0) };
            save.Click += (s, e) => { var p = c.SaveReport(this, ReportText); if (p != null) c.Flash("check", "Report saved as " + System.IO.Path.GetFileName(p) + ".", 3); };
            row.Children.Add(save);
            row.Children.Add(Ui.Ghost("Copy to clipboard", "Copy the text so you can paste it", () => { if (c.CopyReport(ReportText)) c.Flash("copy", "Report copied - paste it wherever you need it.", 3); }));
            row.Children.Add(new TextBlock { Text = "Nothing is sent anywhere - you choose where it goes.", Foreground = Ui.Res("Muted"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
            sp.Children.Add(row);
            var card = new StackPanel(); card.Children.Add(Ui.Label("THE REPORT"));
            card.Children.Add(new TextBlock { Text = ReportText.TrimEnd(), FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 17 });
            sp.Children.Add(Ui.Card(card));
        }

        // ================================================================ Settings
        void SettingsPage(StackPanel sp)
        {
            sp.MaxWidth = 880;   // v1.1: one calm column
            H1("Settings", "Everything here stays on this PC.", sp);
            // ---- the helper
            var hp = new StackPanel(); hp.Children.Add(Ui.Label("PER-APP BANDWIDTH (OPTIONAL HELPER)"));
            hp.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Text =
                "Hallow Net runs without admin rights. That's enough to see which apps are online, every adapter's speed and all the pings - but Windows only tells administrators how many bytes each app sends. " +
                "Switch this on and Hallow Net starts a small helper (a second copy of itself) through Windows' normal permission prompt. The helper reads Windows' kernel network events, adds up bytes per app, and passes just those numbers to Hallow Net over a private pipe only your account can open." });
            foreach (var line in new[] {
                "Windows asks every time the helper starts. Nothing elevates silently - no service, no driver, no scheduled task.",
                "It runs only while Hallow Net runs (and at most 6 hours), and stops its trace when it exits.",
                "It reads traffic counts only - never the contents of anything you send or receive.",
                "With it, the Apps page shows live speeds per app, UDP game servers are found, and \"big download while you're gaming\" names the app." })
                hp.Children.Add(Bullet("check", line, Ui.Res("Muted")));
            var modes = new WrapPanel { Margin = new Thickness(-2, 12, 0, 6) };
            foreach (var m in new[] { Tuple.Create(HelperModes.Off, "Off"), Tuple.Create(HelperModes.Session, "When I turn it on"), Tuple.Create(HelperModes.AtStart, "Ask each time Hallow Net starts") })
            {
                var id = m.Item1;
                var b = new SwitchToggle { Content = m.Item2, Style = Ui.St("Pill"), IsChecked = c.S.Helper == id, Margin = new Thickness(0, 0, 4, 6) };
                b.Click += (o, e) => { c.S.Helper = id; c.S.Save(); if (id == HelperModes.Off) c.TurnOffHelper(); Refresh(); };
                modes.Children.Add(b);
            }
            hp.Children.Add(modes);
            var state = E.Helper.State;
            var sl = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            string word = state == HelperStates.On ? "Running" + (E.Helper.Since.HasValue ? " since " + E.Helper.Since.Value.ToString("HH:mm", Inv) : "") : state == HelperStates.Asking ? "Waiting for your answer at the Windows prompt..." : state == HelperStates.Waiting ? "Starting..." : state == HelperStates.Declined ? "Off - you said no at the prompt" : state == HelperStates.Failed ? "Stopped" : "Off";
            sl.Children.Add(Icons.WithText(state == HelperStates.On ? "circle-check" : state == HelperStates.Failed || state == HelperStates.Declined ? "circle-xmark" : "circle-info", "Helper: " + word, 13, state == HelperStates.On ? Good : Ui.Res("Muted")));
            hp.Children.Add(sl);
            if (c.S.Helper != HelperModes.Off)
            {
                var bt = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                if (state == HelperStates.On || state == HelperStates.Waiting || state == HelperStates.Asking) bt.Children.Add(Ui.Btn("Turn off", "Stop the helper now", () => c.TurnOffHelper()));
                else bt.Children.Add(Ui.Btn("Turn on", "Starts the helper - Windows asks for permission", () => c.TurnOnHelper()));
                hp.Children.Add(bt);
            }
            if (E.Helper.Problem != null) hp.Children.Add(Note(E.Helper.Problem, "triangle-exclamation", true));
            if (TraceRights.CanTraceWithoutPrompt) hp.Children.Add(Note("Your Windows account is in the Performance Log Users group, which Windows allows to start network traces without the admin prompt. Hallow Net only notes this for now: the helper still starts through Windows' prompt.", "circle-info", false));
            if (c.S.Helper == HelperModes.AtStart) hp.Children.Add(Ui.Small("At start, Hallow Net waits until no game or full-screen app is running before Windows asks - the prompt would pull you out of a game."));
            sp.Children.Add(Ui.Card(hp));

            // ---- ping targets
            var pt = new StackPanel(); pt.Children.Add(Ui.Label("PING TARGETS"));
            pt.Children.Add(Ui.Small("Your router is always pinged (it's on your own network)."));
            pt.Children.Add(Ui.Switch("Ping your DNS server", c.S.PingDns, on => { c.S.PingDns = on; c.S.Save(); E.UpdateTargets(); }));
            pt.Children.Add(Ui.Switch("Ping a public target on the internet", c.S.PublicOn, on => { c.S.PublicOn = on; c.S.Save(); E.UpdateTargets(); Refresh(); }));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 2, 0, 6) };
            var box = new TextBox { Text = c.S.PublicTarget, Width = 170, Style = Ui.St("Field"), IsEnabled = c.S.PublicOn, ToolTip = "An IP address (IPv4 or IPv6). No names - nothing is looked up." };
            var saveT = Ui.Btn("Save", "Use this address", () => { IPAddress ip; if (IPAddress.TryParse(box.Text.Trim(), out ip)) { c.S.PublicTarget = ip.ToString(); c.S.Save(); E.UpdateTargets(); Keyboard.ClearFocus(); Refresh(); } else box.Text = c.S.PublicTarget; });
            saveT.Margin = new Thickness(8, 0, 0, 0);
            var def = Ui.Ghost("Use 1.1.1.1", "A fast public DNS server (the default)", () => { c.S.PublicTarget = "1.1.1.1"; c.S.Save(); E.UpdateTargets(); Keyboard.ClearFocus(); Refresh(); }); def.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(box); row.Children.Add(saveT); row.Children.Add(def); pt.Children.Add(row);
            // 1.5: the IPv6 public target on networks that only have IPv6 (or only carrier-grade NAT IPv4)
            var v6s = Ui.Switch("Use " + PublicPick.V6 + " (IPv6) when this network only has IPv6", c.S.PublicAutoV6, on => { c.S.PublicAutoV6 = on; c.S.Save(); E.UpdateTargets(); Refresh(); });
            v6s.Margin = new Thickness(26, 2, 0, 2); v6s.IsEnabled = c.S.PublicOn; pt.Children.Add(v6s);
            var v6n = Ui.Small(E.PublicIsAutoV6 ? "In use now: " + E.V6Choice.Why.Substring(0, 1).ToLowerInvariant() + E.V6Choice.Why.Substring(1) + "." : "Only while the target is 1.1.1.1 and the network has no IPv4 of its own to the internet (none, or only a shared carrier-grade NAT address). An address you type is never changed.");
            v6n.Margin = new Thickness(52, 0, 0, 6); pt.Children.Add(v6n);
            pt.Children.Add(Ui.Switch("Ping the game's server while a game runs", c.S.PingGame, on => { c.S.PingGame = on; c.S.Save(); E.UpdateTargets(); }));
            pt.Children.Add(Ui.Small("How the game's server is found: with the helper on, the address the game sends the most UDP traffic to (that's the match). Without it, the game's TCP connections: the one that opened together with the game's match socket (a new UDP port) first, else any - which can be a login or matchmaking server - or an address you pick in Apps > the game > Ping this."));
            if (c.S.CustomTarget != null) { var ct = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) }; ct.Children.Add(new TextBlock { Text = "Your pick: " + c.S.CustomTarget + "  ", VerticalAlignment = VerticalAlignment.Center }); ct.Children.Add(Ui.Ghost("Stop pinging it", "Go back to finding the game's server automatically", () => { c.S.CustomTarget = null; c.S.Save(); E.UpdateTargets(); Refresh(); })); pt.Children.Add(ct); }
            sp.Children.Add(Ui.Card(pt));

            // ---- alerts
            var al = new StackPanel(); al.Children.Add(Ui.Label("ALERTS"));
            var am = new WrapPanel { Margin = new Thickness(-2, 0, 0, 6) };
            foreach (var m in new[] { Tuple.Create(AlertModes.All, "Toasts (never over a game)"), Tuple.Create(AlertModes.AfterGames, "Only a summary after games"), Tuple.Create(AlertModes.None, "No alerts at all") })
            {
                var id = m.Item1;
                var b = new SwitchToggle { Content = m.Item2, Style = Ui.St("Pill"), IsChecked = c.S.Alerts == id, Margin = new Thickness(0, 0, 4, 6) };
                b.Click += (o, e) => { c.S.Alerts = id; c.S.Save(); Refresh(); };
                am.Children.Add(b);
            }
            al.Children.Add(am);
            al.Children.Add(Ui.Small("While a game or any full-screen app runs, nothing pops up: spikes, loss and big downloads go on the Timeline and you get one summary when it ends. \"No alerts at all\" still keeps the Timeline."));
            var th = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            th.Children.Add(new TextBlock { Text = "A spike is a reply at least ", VerticalAlignment = VerticalAlignment.Center });
            var spike = new ComboBox { Style = Ui.St("Combo"), Width = 90 }; foreach (var v in new[] { 40, 60, 80, 120, 200 }) spike.Items.Add(v + " ms"); spike.SelectedItem = c.S.SpikeMs + " ms"; if (spike.SelectedItem == null) spike.SelectedIndex = 2;
            spike.SelectionChanged += (o, e) => { c.S.SpikeMs = int.Parse(((string)spike.SelectedItem).Split(' ')[0], Inv); c.S.Save(); E.Pings.SpikeMs = c.S.SpikeMs; };
            th.Children.Add(spike); th.Children.Add(new TextBlock { Text = "  above the usual (and at least double).", VerticalAlignment = VerticalAlignment.Center });
            al.Children.Add(th);
            var bd = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            bd.Children.Add(new TextBlock { Text = "A big download is ", VerticalAlignment = VerticalAlignment.Center });
            var big = new ComboBox { Style = Ui.St("Combo"), Width = 100 }; foreach (var v in new[] { 512, 1024, 2048, 5120, 10240 }) big.Items.Add(Engine.Speed(v)); big.SelectedItem = Engine.Speed(c.S.BigDownloadKBps); if (big.SelectedItem == null) big.SelectedIndex = 2;
            big.SelectionChanged += (o, e) => { var vals = new[] { 512, 1024, 2048, 5120, 10240 }; c.S.BigDownloadKBps = vals[Math.Max(0, big.SelectedIndex)]; c.S.Save(); };
            bd.Children.Add(big); bd.Children.Add(new TextBlock { Text = "  for 5 seconds while you're gaming.", VerticalAlignment = VerticalAlignment.Center });
            al.Children.Add(bd);
            sp.Children.Add(Ui.Card(al));

            // ---- 1.2: upload limits per app (Windows QoS policies - only when you ask, and Windows asks too)
            var ql = new StackPanel(); ql.Children.Add(Ui.Label("UPLOAD LIMITS PER APP"));
            ql.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Text =
                "Windows can cap how fast one app uploads - handy for a cloud backup or a stream upload while you play. It's a Windows QoS policy, which needs administrator rights, so Hallow Net only adds one when you ask (Apps > an app > Limit uploads) and Windows asks for permission each time." });
            foreach (var line in new[] {
                "Uploads only - Windows can't slow an app's downloads without a driver, and Hallow Net doesn't install one.",
                "Each limit ends by itself when Windows restarts; Remove takes it away now. Nothing else on your PC is changed." })
                ql.Children.Add(Bullet("check", line, Ui.Res("Muted")));
            var lims = c.S.Limits.ToList();
            var lp = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            if (lims.Count == 0) lp.Children.Add(Ui.Small("No limits set."));
            foreach (var l in lims)
            {
                var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var ex = l.Exe; var nm = l.Name ?? l.Exe;
                var rm = Ui.Ghost("Remove", "Take this limit away now (Windows asks for permission)", () => c.SetLimit(ex, nm, 0, null)); rm.IsEnabled = !c.LimitBusy; DockPanel.SetDock(rm, Dock.Right); d.Children.Add(rm);
                DateTime at; var since = DateTime.TryParse(l.SetAt, Inv, DateTimeStyles.None, out at) ? " · since " + at.ToString("HH:mm", Inv) : "";
                var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                tx.Children.Add(Icons.WithText("upload", nm + " - at most " + Engine.Speed(l.KBps) + " up", 13, Ui.Res("Muted")));
                tx.Children.Add(Ui.Small(ex + since));
                d.Children.Add(tx);
                lp.Children.Add(d);
            }
            if (lims.Count > 1) { var ra = Ui.Ghost("Remove all", "Take every limit away now (Windows asks once)", () => c.RemoveAllLimits(null)); ra.HorizontalAlignment = HorizontalAlignment.Left; ra.Margin = new Thickness(-10, 4, 0, 0); ra.IsEnabled = !c.LimitBusy; lp.Children.Add(ra); }
            if (c.LimitBusy) lp.Children.Add(Ui.Small("Waiting for Windows..."));
            ql.Children.Add(lp);
            if (c.LimitProblem != null) ql.Children.Add(Note(c.LimitProblem, "triangle-exclamation", true));
            sp.Children.Add(Ui.Card(ql));

            // ---- privacy
            var pv = new StackPanel(); pv.Children.Add(Ui.Label("PRIVACY"));
            pv.Children.Add(Ui.Switch("Show the Wi-Fi network's name", c.S.ShowNetworkName, on => { c.S.ShowNetworkName = on; c.S.Save(); }));
            pv.Children.Add(Ui.Small("Off: the Overview says \"Wi-Fi\" (handy for screenshots and streams). The name is never saved or shared either way."));
            pv.Children.Add(Ui.Switch("Keep a ping history per game", c.S.KeepGameHistory, on => { c.S.KeepGameHistory = on; c.S.Save(); }));
            pv.Children.Add(Ui.Small("History > Per game: the ping to each game's server, session by session (games.csv on this PC - game names and numbers, no addresses)."));
            pv.Children.Add(Ui.Switch("Keep a per-app history (stores app names)", c.S.KeepAppHistory, on => { c.S.KeepAppHistory = on; c.S.Save(); }));
            pv.Children.Add(Ui.Small("History > Per app: the busiest 5 apps of every minute while the helper is on, kept 24 hours (apps.csv on this PC - app names and bytes, no addresses). Off unless you switch it on; delete it any time on that page."));
            pv.Children.Add(Ui.Switch("Keep an outage log", c.S.KeepOutages, on => { c.S.KeepOutages = on; c.S.Save(); }));
            pv.Children.Add(Ui.Small("History > Outages: every internet drop and how much was watched, for the last 90 days (outages.csv on this PC - times and numbers, no addresses, no names)."));
            foreach (var line in new[] {
                "Everything Hallow Net measures stays on this PC. The history (%LOCALAPPDATA%\\HallowNet) is numbers per minute - no addresses, no names; the per-game history adds game names, and the per-app history (if you switch it on) app names.",
                "Other Hallow apps only see numbers (ping, loss, speeds, whether the helper is on) - never an address, a network name or an app name.",
                "The only packets Hallow Net sends itself are pings: to your router, your DNS server, the public target (" + (c.S.PublicOn && E.PublicIp != null ? E.PublicIp.ToString() : "off") + ") and the game's server; while the public target is silent (and once after connecting), also " + PublicPick.V4 + " or " + PublicPick.V6 + " to be sure it's an outage (behind a VPN: the VPN's own server instead) - plus a name lookup when you click \"Look up names\", and the daily update check on GitHub." })
                pv.Children.Add(Bullet("lock", line, Ui.Res("Muted")));
            sp.Children.Add(Ui.Card(pv));

            // ---- look
            var lk = new StackPanel(); lk.Children.Add(Ui.Label("LOOK"));
            var lw = new WrapPanel { Margin = new Thickness(-2, 0, 0, 6) };
            foreach (var m in new[] { Tuple.Create(Look.Follow, "Follow Hallow"), Tuple.Create(Look.Dark, "Dark"), Tuple.Create(Look.Light, "Light") })
            {
                var id = m.Item1;
                var b = new SwitchToggle { Content = m.Item2, Style = Ui.St("Pill"), IsChecked = c.S.Look == id, Margin = new Thickness(0, 0, 4, 0) };
                b.Click += (o, e) => { c.S.Look = id; c.S.Save(); c.ApplyLook(true); };
                lw.Children.Add(b);
            }
            lk.Children.Add(lw);
            lk.Children.Add(Ui.Switch("Use the Hallow accent colour (from Hallow Toolkit)", c.S.UseHallowAccent, on => { c.S.UseHallowAccent = on; c.S.Save(); c.ApplyLook(true); }));
            lk.Children.Add(Ui.Switch("Show in Hallow Hub's one Hallow icon (when Hub runs)", c.S.UseHallowIcon, on => { c.S.UseHallowIcon = on; c.S.Save(); }));
            sp.Children.Add(Ui.Card(lk));

            // ---- about
            var ab = new StackPanel(); ab.Children.Add(Ui.Label("ABOUT"));
            ab.Children.Add(new TextBlock { Text = "Hallow Net " + Program.Version, FontWeight = FontWeights.SemiBold, FontSize = 14 });
            ab.Children.Add(Ui.Small(c.UpdateText ?? "Checks GitHub for updates once a day and asks before installing."));
            var ub = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (c.HasUpdate) { var u = Ui.Btn("Update now", "Download, check and install the new version", () => c.InstallUpdate(this)); u.Style = Ui.St("Accent"); u.Margin = new Thickness(0, 0, 8, 0); ub.Children.Add(u); }
            var cu = Ui.Btn("Check for updates", null, () => c.CheckForUpdate(true)); cu.Margin = new Thickness(0, 0, 8, 0); ub.Children.Add(cu);
            ub.Children.Add(Ui.Ghost("Crash reports", "Saved on this PC only", () => c.OpenFolder(Crash.Dir)));
            ab.Children.Add(ub);
            // 1.1.1: the one place that names what Hallow Net works with - everyday screens use Hallow's own words
            ab.Children.Add(new TextBlock { Text = "What powers it", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 2) });
            foreach (var line in AboutLines) ab.Children.Add(Ui.Small("• " + line));
            ab.Children.Add(Ui.Small("Icons: Font Awesome Free (CC BY 4.0)."));
            sp.Children.Add(Ui.Card(ab));
        }
        public static readonly string[] AboutLines = {
            "Measurements: Windows' own network counters, ping (ICMP) and, with the helper on, Windows' event tracing (ETW) for per-app traffic",
            "Public ping target: 1.1.1.1 by default - Cloudflare's public DNS resolver (change it or switch it off above)",
            "Hallow VPN: NordVPN's network; the fast tunnel is NordLynx (WireGuard), the compatible tunnel IKEv2 - read from Hallow VPN's status file only",
            "VPN detection: adapters named after WireGuard, OpenVPN, NordLynx, Tailscale, ZeroTier and similar count as a VPN",
            "Upload limits: Windows' QoS policies (New-NetQosPolicy, ActiveStore) - only the ones you add, through Windows' permission prompt",
            "Updates: GitHub releases" };
    }
}
